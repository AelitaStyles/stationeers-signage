// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Pictures;

/// <summary>
/// Thread-pool blob reader and static/animated image decoder shared by <see cref="PictureStreamManager"/>
/// and picture preview controllers.
/// </summary>
internal static class PictureBlobDecoder {
	/// <summary>
	/// Reads a cached blob from disk and decodes animated GIF/WebP payloads off the main thread.
	/// </summary>
	internal static (byte[] bytes, DecodedGif decodedGif) ReadAndDecodeOnThreadPool(string sha256Hex) {
		if (!PictureCache.TryReadCachedBlob(sha256Hex, out byte[] data) || data == null || data.Length == 0) {
			return (null, null);
		}

		DetectedImageFormat fmt = PictureSanitizer.DetectFormat(data);
		if (fmt == DetectedImageFormat.Gif || fmt == DetectedImageFormat.WebP) {
			return (null, DecodeAnimation(data, fmt));
		}

		return (data, null);
	}

	/// <summary>
	/// Decodes an animated GIF or WebP byte buffer into frames; safe to call on a thread pool thread.
	/// </summary>
	internal static DecodedGif DecodeAnimation(byte[] data, DetectedImageFormat fmt) {
		if (fmt == DetectedImageFormat.Gif) {
			bool ok = GifDecoder.TryDecode(
				data,
				PictureSanitizer.MaxGifDimension,
				PictureSanitizer.MaxGifFrames,
				PictureSanitizer.MaxGifTotalPixels,
				out DecodedGif gif,
				out _
			);
			return ok ? gif : null;
		}

		if (fmt == DetectedImageFormat.WebP) {
			bool ok = WebPDecoder.TryDecodeAnimation(
				data,
				PictureSanitizer.MaxGifDimension,
				PictureSanitizer.MaxGifFrames,
				PictureSanitizer.MaxGifTotalPixels,
				out DecodedGif webp,
				out _
			);
			return ok ? webp : null;
		}

		return null;
	}

	/// <summary>
	/// Decodes a static PNG/JPEG byte buffer into a non-readable Unity <see cref="Texture2D"/> on the main thread.
	/// </summary>
	internal static Texture2D DecodeStaticTexture(byte[] bytes, string name) {
		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
			name = name,
			hideFlags = HideFlags.HideAndDontSave
		};
		if (!ImageConversion.LoadImage(tex, bytes, false)) {
			Object.Destroy(tex);
			return null;
		}
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		tex.Apply(false, true);
		return tex;
	}
}
