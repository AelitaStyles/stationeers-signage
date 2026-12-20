// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Signage.Config;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Image container format detected from raw file magic bytes.
/// </summary>
public enum DetectedImageFormat {
	Unknown = 0,
	Png = 1,
	Jpeg = 2,
	Gif = 3,
	WebP = 4
}

/// <summary>
/// Validates and sanitises custom artwork (both local files and client-imported URLs) before upload or caching.
/// Guards against non-image payloads, PNG/JPEG decompression bombs, metadata/polyglot smuggling, and SSRF.
/// </summary>
public static class PictureSanitizer {
	public const int MaxRawSourceDimension = 4096;
	public const long MaxRawSourcePixels = 16_777_216L; // 4096 * 4096
	public const int MaxRawSourceBytes = 4 * 1024 * 1024; // 4 MB
	public const int MaxProtocolUploadBytes = 960 * 1024; // Hard ceiling matching LaunchPadBooster's 1 MB message buffer
	public const int MaxProtocolTextureDimension = 2048;
	public const int MaxGifDimension = 1024;
	public const int MaxGifFrames = 120;
	public const long MaxGifTotalPixels = 12_582_912L; // ~48 MB worst-case decoded RGBA32 frames in RAM

	/// <summary>
	/// Clamps a raw serialised or network picture source value to a valid <see cref="PictureSourceKind"/>.
	/// </summary>
	public static PictureSourceKind SanitizeSourceKind(int raw) =>
		raw >= 0 && raw <= byte.MaxValue && Enum.IsDefined(typeof(PictureSourceKind), (byte)raw)
			? (PictureSourceKind)raw
			: PictureSourceKind.Builtin;

	/// <summary>
	/// Returns true when <paramref name="hash"/> is a 64-character lowercase hexadecimal SHA-256 digest.
	/// </summary>
	public static bool IsValidHash(string hash) {
		if (string.IsNullOrEmpty(hash) || hash.Length != 64) {
			return false;
		}
		for (int i = 0; i < 64; i++) {
			char c = hash[i];
			bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
			if (!hex) return false;
		}
		return true;
	}

	/// <summary>
	/// Computes the lowercase hexadecimal SHA-256 digest of <paramref name="data"/>.
	/// </summary>
	public static string ComputeSha256Hex(byte[] data) {
		using SHA256 sha = SHA256.Create();
		byte[] hash = sha.ComputeHash(data);
		char[] chars = new char[64];
		const string hex = "0123456789abcdef";
		for (int i = 0; i < 32; i++) {
			chars[i * 2] = hex[hash[i] >> 4];
			chars[i * 2 + 1] = hex[hash[i] & 0xF];
		}
		return new string(chars);
	}

	/// <summary>
	/// Sniffs PNG, JPEG, GIF, or WebP magic headers from the first bytes of <paramref name="data"/>.
	/// </summary>
	public static DetectedImageFormat DetectFormat(byte[] data) {
		if (data == null || data.Length < 12) return DetectedImageFormat.Unknown;
		if (HasPngSignature(data)) return DetectedImageFormat.Png;
		if (HasJpegSignature(data)) return DetectedImageFormat.Jpeg;
		if (GifDecoder.HasGifSignature(data)) return DetectedImageFormat.Gif;
		if (WebPContainer.HasWebPSignature(data)) return DetectedImageFormat.WebP;
		return DetectedImageFormat.Unknown;
	}

	private static bool HasPngSignature(byte[] data) =>
		data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
		&& data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A;

	private static bool HasJpegSignature(byte[] data) =>
		data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

	/// <summary>
	/// Parses PNG IHDR, JPEG SOF0/SOF2, GIF, or WebP dimensions BEFORE decoding to block decompression bombs.
	/// </summary>
	public static bool TryReadHeaderDimensions(byte[] data, out DetectedImageFormat format, out int width, out int height) {
		format = DetectFormat(data);
		width = 0;
		height = 0;

		return format switch {
			DetectedImageFormat.Png => TryReadPngDimensions(data, out width, out height),
			DetectedImageFormat.Jpeg => TryReadJpegDimensions(data, out width, out height),
			DetectedImageFormat.Gif => GifDecoder.TryReadHeader(data, out width, out height),
			DetectedImageFormat.WebP => WebPContainer.TryReadHeader(data, out width, out height, out _),
			_ => false
		};
	}

	private static bool TryReadPngDimensions(byte[] data, out int width, out int height) {
		width = 0;
		height = 0;
		// IHDR must be the first chunk at byte offset 8..32
		if (data.Length < 24) return false;
		if (data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R') {
			return false;
		}
		width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
		height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
		return width > 0 && height > 0;
	}

	private static bool TryReadJpegDimensions(byte[] data, out int width, out int height) {
		width = 0;
		height = 0;
		int i = 2;
		while (i + 9 < data.Length) {
			if (!TryAdvanceJpegMarker(data, ref i, out byte marker)) return false;
			if (IsStandaloneJpegMarker(marker)) continue;
			if (!TryReadJpegSegmentLength(data, i, out int segLen)) return false;

			if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3) {
				return TryReadJpegSofDimensions(data, i, segLen, out width, out height);
			}
			i += segLen;
		}
		return false;
	}

	private static bool TryReadJpegSegmentLength(byte[] data, int offset, out int segLen) {
		segLen = 0;
		if (offset + 2 > data.Length) return false;
		segLen = (data[offset] << 8) | data[offset + 1];
		return segLen >= 2 && offset + segLen <= data.Length;
	}

	private static bool TryReadJpegSofDimensions(byte[] data, int offset, int segLen, out int width, out int height) {
		width = 0;
		height = 0;
		if (segLen < 7) return false;
		height = (data[offset + 3] << 8) | data[offset + 4];
		width = (data[offset + 5] << 8) | data[offset + 6];
		return width > 0 && height > 0;
	}

	private static bool TryAdvanceJpegMarker(byte[] data, ref int i, out byte marker) {
		marker = 0;
		if (data[i] != 0xFF) return false;
		while (i < data.Length && data[i] == 0xFF) i++;
		if (i >= data.Length) return false;
		marker = data[i++];
		return true;
	}

	private static bool IsStandaloneJpegMarker(byte marker) =>
		marker is 0xD8 or 0xD9 or 0x01 || (marker >= 0xD0 && marker <= 0xD7);

	/// <summary>
	/// Fast header + hash validation (works in headless/batch mode without GPU decoding).
	/// Pass <paramref name="useProtocolCaps"/> = true when a client validates a server-relayed blob
	/// so stricter local client config does not reject images permitted by the server.
	/// </summary>
	public static bool ValidateUploadedBlob(byte[] bytes, string claimedHash, out string error, bool useProtocolCaps = false) {
		error = null;
		int maxBytes = useProtocolCaps ? MaxProtocolUploadBytes : SignageConfig.MaxUploadBytes.Value;
		if (!ValidateBlobEnvelope(bytes, claimedHash, maxBytes, out error)) return false;

		int maxDim = useProtocolCaps ? MaxProtocolTextureDimension : SignageConfig.MaxTextureDimension.Value;
		if (!ValidateBlobDimensionsAndContainer(bytes, maxDim, out error)) return false;

		if (!string.Equals(ComputeSha256Hex(bytes), claimedHash, StringComparison.Ordinal)) {
			error = "Hash mismatch.";
			return false;
		}
		return true;
	}

	private static bool ValidateBlobEnvelope(byte[] bytes, string claimedHash, int maxBytes, out string error) {
		error = null;
		if (bytes == null || bytes.Length == 0) {
			error = "Empty file.";
			return false;
		}
		if (bytes.Length > maxBytes) {
			error = $"Too large (max {maxBytes / 1024} KB).";
			return false;
		}
		if (!IsValidHash(claimedHash)) {
			error = "Invalid image hash.";
			return false;
		}
		return true;
	}

	private static bool ValidateBlobDimensionsAndContainer(byte[] bytes, int maxDim, out string error) {
		error = null;
		if (!TryReadHeaderDimensions(bytes, out DetectedImageFormat fmt, out int w, out int h)
			|| fmt == DetectedImageFormat.Unknown) {
			error = "PNG, JPEG, GIF, or WebP only.";
			return false;
		}
		if (w <= 0 || h <= 0 || w > maxDim || h > maxDim || (long)w * h > (long)maxDim * maxDim) {
			error = $"Too large ({w}x{h}, max {maxDim}px).";
			return false;
		}
		return ValidateAnimatedContainer(bytes, fmt, maxDim, out error);
	}

	private static bool ValidateAnimatedContainer(byte[] bytes, DetectedImageFormat fmt, int maxDim, out string error) {
		error = null;
		int maxAnimDim = Math.Min(maxDim, MaxGifDimension);
		if (fmt == DetectedImageFormat.Gif
			&& !GifDecoder.TrySanitizeAndValidate(bytes, maxAnimDim, MaxGifFrames, MaxGifTotalPixels, out _, out string gifErr)) {
			error = gifErr ?? "Invalid GIF.";
			return false;
		}
		if (fmt == DetectedImageFormat.WebP
			&& !WebPContainer.TrySanitizeAndValidate(bytes, maxAnimDim, MaxGifFrames, MaxGifTotalPixels, out _, out _, out string webpErr)) {
			error = webpErr ?? "Invalid WebP.";
			return false;
		}
		return true;
	}

	/// <summary>
	/// Client-side full decode, downscale, and re-encode to strip all metadata, polyglots, and oversized payloads.
	/// </summary>
	public static bool TrySanitizeForUpload(
		byte[] rawBytes,
		bool preferAlpha,
		out byte[] sanitizedBytes,
		out string sha256Hex,
		out string error,
		bool allowGif = false
	) {
		sanitizedBytes = null;
		sha256Hex = null;
		error = null;

		if (!ValidateRawSource(rawBytes, allowGif, out DetectedImageFormat fmt, out int srcW, out int srcH, out error)) {
			return false;
		}

		if (fmt == DetectedImageFormat.Gif) {
			return TrySanitizeGifForUpload(rawBytes, allowGif, out sanitizedBytes, out sha256Hex, out error);
		}
		if (fmt == DetectedImageFormat.WebP
			&& TryHandleAnimatedWebP(rawBytes, allowGif, out bool handled, out sanitizedBytes, out sha256Hex, out error)) {
			return handled;
		}
		if (error != null) return false;

		if (srcW > MaxRawSourceDimension || srcH > MaxRawSourceDimension || (long)srcW * srcH > MaxRawSourcePixels) {
			error = $"Image too large (max {MaxRawSourceDimension}px).";
			return false;
		}

		return TrySanitizeStaticImage(rawBytes, fmt, preferAlpha, out sanitizedBytes, out sha256Hex, out error);
	}

	private static bool ValidateRawSource(
		byte[] rawBytes,
		bool allowGif,
		out DetectedImageFormat fmt,
		out int srcW,
		out int srcH,
		out string error
	) {
		fmt = DetectedImageFormat.Unknown;
		srcW = 0;
		srcH = 0;
		error = null;

		if (rawBytes == null || rawBytes.Length == 0) {
			error = "Empty file.";
			return false;
		}
		if (rawBytes.Length > MaxRawSourceBytes) {
			error = $"File too large (max {MaxRawSourceBytes / (1024 * 1024)} MB).";
			return false;
		}
		if (!TryReadHeaderDimensions(rawBytes, out fmt, out srcW, out srcH)) {
			error = allowGif ? "PNG, JPEG, GIF, or WebP only." : "PNG, JPEG, or WebP only.";
			return false;
		}
		return true;
	}

	private static bool TrySanitizeGifForUpload(
		byte[] rawBytes,
		bool allowGif,
		out byte[] sanitizedBytes,
		out string sha256Hex,
		out string error
	) {
		sanitizedBytes = null;
		sha256Hex = null;
		error = null;

		if (!allowGif) {
			error = "Animated images are only supported on Picture Circuitboards.";
			return false;
		}

		int maxGifDim = Math.Min(SignageConfig.EffectiveMaxTextureDimension, MaxGifDimension);
		if (!GifDecoder.TrySanitizeAndValidate(rawBytes, maxGifDim, MaxGifFrames, MaxGifTotalPixels, out byte[] cleanGif, out string gifErr)) {
			error = gifErr ?? "Invalid GIF.";
			return false;
		}

		int maxGifBytes = SignageConfig.EffectiveMaxUploadBytes;
		if (cleanGif.Length > maxGifBytes) {
			error = $"GIF too large (max {maxGifBytes / 1024} KB).";
			return false;
		}

		sanitizedBytes = cleanGif;
		sha256Hex = ComputeSha256Hex(cleanGif);
		return true;
	}

	private static bool TryHandleAnimatedWebP(
		byte[] rawBytes,
		bool allowGif,
		out bool handled,
		out byte[] sanitizedBytes,
		out string sha256Hex,
		out string error
	) {
		handled = false;
		sanitizedBytes = null;
		sha256Hex = null;
		error = null;

		WebPContainer.TryReadHeader(rawBytes, out _, out _, out bool headerAnimated);
		if (!headerAnimated) return false;

		if (!allowGif) {
			error = "Animated WebP is only supported on Picture Circuitboards.";
			return false;
		}

		int maxAnimDim = Math.Min(SignageConfig.EffectiveMaxTextureDimension, MaxGifDimension);
		if (!WebPContainer.TrySanitizeAndValidate(rawBytes, maxAnimDim, MaxGifFrames, MaxGifTotalPixels, out byte[] cleanWebP, out bool isAnimated, out string webpErr)) {
			error = webpErr ?? "Invalid WebP.";
			return false;
		}
		if (!isAnimated) return false;

		int maxAnimBytes = SignageConfig.EffectiveMaxUploadBytes;
		if (cleanWebP.Length > maxAnimBytes) {
			error = $"WebP too large (max {maxAnimBytes / 1024} KB).";
			return false;
		}

		sanitizedBytes = cleanWebP;
		sha256Hex = ComputeSha256Hex(cleanWebP);
		handled = true;
		return true;
	}

	private static bool TrySanitizeStaticImage(
		byte[] rawBytes,
		DetectedImageFormat fmt,
		bool preferAlpha,
		out byte[] sanitizedBytes,
		out string sha256Hex,
		out string error
	) {
		sanitizedBytes = null;
		sha256Hex = null;
		error = null;

		if (!TryDecodeStaticTexture(rawBytes, fmt, out Texture2D decoded, out error)) {
			return false;
		}

		try {
			int maxDim = SignageConfig.EffectiveMaxTextureDimension;
			Texture2D working = TextureUtility.ResizeIfLarger(decoded, maxDim);
			try {
				bool hasTransparency = (fmt == DetectedImageFormat.Png || fmt == DetectedImageFormat.WebP)
					&& (preferAlpha || HasAnyTransparency(working));
				int maxBytes = SignageConfig.EffectiveMaxUploadBytes;
				byte[] encoded = EncodeStaticTexture(working, hasTransparency, maxBytes);

				if (encoded == null || encoded.Length == 0 || encoded.Length > maxBytes) {
					error = $"Could not fit under {maxBytes / 1024} KB.";
					return false;
				}

				sanitizedBytes = encoded;
				sha256Hex = ComputeSha256Hex(encoded);
				return true;
			} finally {
				if (working != decoded) {
					UnityEngine.Object.Destroy(working);
				}
			}
		} finally {
			UnityEngine.Object.Destroy(decoded);
		}
	}

	private static bool TryDecodeStaticTexture(byte[] rawBytes, DetectedImageFormat fmt, out Texture2D decoded, out string error) {
		decoded = null;
		error = null;

		if (fmt == DetectedImageFormat.WebP) {
			if (!WebPDecoder.TryDecodeFirstFrame(rawBytes, MaxRawSourceDimension, out int dw, out int dh, out byte[] rgba)) {
				error = WebPDecoder.IsAvailable ? "Invalid WebP image." : "WebP decoder unavailable on this platform.";
				return false;
			}
			decoded = new Texture2D(dw, dh, TextureFormat.RGBA32, false);
			decoded.LoadRawTextureData(rgba);
			decoded.Apply(false, false);
			return true;
		}

		decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(decoded, rawBytes, false)) {
			UnityEngine.Object.Destroy(decoded);
			decoded = null;
			error = "Invalid image.";
			return false;
		}
		return true;
	}

	private static byte[] EncodeStaticTexture(Texture2D working, bool hasTransparency, int maxBytes) {
		if (hasTransparency) {
			return EncodeWithinBudget(working, ImageConversion.EncodeToPNG(working), maxBytes, ImageConversion.EncodeToPNG);
		}

		int[] qualities = { 85, 75, 65, 50 };
		byte[] encoded = null;
		for (int i = 0; i < qualities.Length; i++) {
			encoded = ImageConversion.EncodeToJPG(working, qualities[i]);
			if (encoded != null && encoded.Length <= maxBytes) break;
		}
		return EncodeWithinBudget(working, encoded, maxBytes, tex => ImageConversion.EncodeToJPG(tex, 70));
	}

	/// <summary>
	/// Validates that an import URL uses http/https and does not point to loopback/private/link-local addresses.
	/// </summary>
	public static bool TryValidateImportUrl(string url, out Uri uri, out string error) {
		uri = null;
		error = null;

		if (string.IsNullOrWhiteSpace(url)) {
			error = "Enter a URL.";
			return false;
		}
		if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) {
			error = "Invalid URL.";
			return false;
		}
		if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) {
			error = "HTTP/HTTPS URLs only.";
			return false;
		}
		if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) {
			error = "Local URLs not allowed.";
			return false;
		}

		try {
			IPAddress[] addrs = Dns.GetHostAddresses(uri.Host);
			for (int i = 0; i < addrs.Length; i++) {
				if (IsPrivateOrReservedIp(addrs[i])) {
					error = "Private network addresses not allowed.";
					return false;
				}
			}
		} catch {
			// DNS resolution failures will be caught cleanly by UnityWebRequest
		}

		return true;
	}

	private static bool IsPrivateOrReservedIp(IPAddress ip) {
		if (IPAddress.IsLoopback(ip)) return true;
		if (ip.AddressFamily == AddressFamily.InterNetwork) return IsPrivateIpv4(ip.GetAddressBytes());
		if (ip.AddressFamily == AddressFamily.InterNetworkV6) return IsPrivateIpv6(ip);
		return false;
	}

	private static bool IsPrivateIpv4(byte[] b) {
		if (b[0] is 0 or 10 or 127) return true;
		if (b[0] == 169 && b[1] == 254) return true; // 169.254.0.0/16 link-local
		if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true; // 172.16.0.0/12
		return b[0] == 192 && b[1] == 168; // 192.168.0.0/16
	}

	private static bool IsPrivateIpv6(IPAddress ip) {
		if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
		byte[] b = ip.GetAddressBytes();
		return (b[0] & 0xFE) == 0xFC; // fc00::/7 ULA
	}

	private static bool HasAnyTransparency(Texture2D tex) {
		Color32[] pixels = tex.GetPixels32();
		for (int i = 0; i < pixels.Length; i++) {
			if (pixels[i].a < 250) return true;
		}
		return false;
	}

	private static byte[] EncodeWithinBudget(
		Texture2D working,
		byte[] encoded,
		int maxBytes,
		Func<Texture2D, byte[]> encoder
	) {
		int dim = Mathf.Max(working.width, working.height);
		while (encoded != null && encoded.Length > maxBytes && dim > 128) {
			dim = Mathf.Max(128, (int)(dim * 0.75f));
			Texture2D smaller = TextureUtility.ResizeIfLarger(working, dim);
			encoded = encoder(smaller);
			if (smaller != working) {
				UnityEngine.Object.Destroy(smaller);
			}
		}
		return encoded;
	}
}
