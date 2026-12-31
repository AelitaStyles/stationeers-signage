// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using Signage.Pictures;
using Stationeers.PrefabKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.UI;

/// <summary>
/// Manages cached picker thumbnails, off-thread local image reading, and format badges
/// for <see cref="PicturePickerUI"/>.
/// </summary>
internal static class PicturePickerThumbnails {
	internal const float TileWidth = 174f;
	internal const float TileHeight = 122f;
	internal const float TileAspect = TileWidth / TileHeight;

	/// <summary>Pre-read local thumbnail payload transferred from a thread-pool worker to the Unity main thread.</summary>
	internal struct LocalThumbnailPayload {
		public byte[] EncodedBytes;
		public int Width;
		public int Height;
		public byte[] RawRgba;
	}

	private static readonly Dictionary<string, Texture2D> Cache = new();

	/// <summary>Destroys all cached picker thumbnail textures.</summary>
	public static void ReleaseAll() => PrefabCacheCleanup.DestroyAndClear(Cache);

	/// <summary>Returns the cached thumbnail for <paramref name="cacheKey"/> or the shared placeholder texture.</summary>
	public static Texture2D GetCachedOrPlaceholder(string cacheKey) =>
		Cache.TryGetValue(cacheKey, out Texture2D cached) && cached != null
			? cached
			: PictureCache.GetPlaceholderTexture();

	/// <summary>Applies a cover-cropped thumbnail texture to a tile <see cref="RawImage"/>.</summary>
	public static void ApplyToTile(RawImage img, Texture2D thumb) {
		if (img == null || thumb == null) return;
		img.texture = thumb;
		TileBuilder.ApplyCoverUvRect(img, thumb, TileAspect);
	}

	/// <summary>Decodes and caches a resized 256 px thumbnail from raw RGBA32 bottom-up bytes.</summary>
	public static Texture2D GetOrCreateRaw(string key, int width, int height, byte[] rgba32BottomUp) {
		if (Cache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
		if (rgba32BottomUp == null || width <= 0 || height <= 0) return null;

		Texture2D full = new(width, height, TextureFormat.RGBA32, mipChain: false);
		full.LoadRawTextureData(rgba32BottomUp);
		full.Apply(updateMipmaps: false, makeNoLongerReadable: false);
		return FinalizeAndCache(key, full);
	}

	/// <summary>Decodes and caches a resized 256 px thumbnail from encoded PNG/JPEG bytes.</summary>
	public static Texture2D GetOrDecode(string key, byte[] bytes) {
		if (Cache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
		if (bytes == null || bytes.Length == 0) return null;

		Texture2D full = new(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(full, bytes, false)) {
			Object.Destroy(full);
			return null;
		}
		return FinalizeAndCache(key, full);
	}

	/// <summary>
	/// Reads and pre-decodes a local image file on a thread pool thread, extracting the first frame
	/// for GIF/WebP files or returning raw bytes for PNG/JPEG files.
	/// </summary>
	public static LocalThumbnailPayload ReadLocalOnThreadPool(FileInfo file) =>
		PictureLocalThumbnailReader.ReadOnThreadPool(file);

	/// <summary>Attaches a compact GIF or WEBP corner badge to a local file tile when applicable.</summary>
	public static void AttachFormatBadgeIfNeeded(Transform tileTransform, string extension) =>
		PictureFormatBadge.AttachIfNeeded(tileTransform, extension);

	private static Texture2D FinalizeAndCache(string key, Texture2D full) {
		Texture2D thumb = PrefabTextureHelper.ResizeIfLarger(full, 256, destroySource: true);
		thumb.wrapMode = TextureWrapMode.Clamp;
		thumb.filterMode = FilterMode.Bilinear;
		thumb.hideFlags = HideFlags.HideAndDontSave;
		thumb.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		Cache[key] = thumb;
		return thumb;
	}
}

/// <summary>Thread-pool reader for local image thumbnails.</summary>
internal static class PictureLocalThumbnailReader {
	/// <summary>Reads and validates a local image file on a worker thread, pre-decoding frame 0 for GIF/WebP files.</summary>
	internal static PicturePickerThumbnails.LocalThumbnailPayload ReadOnThreadPool(FileInfo file) {
		try {
			if (file == null || !file.Exists || file.Length > PictureSanitiser.MaxRawSourceBytes) {
				return default;
			}
			byte[] data = File.ReadAllBytes(file.FullName);
			if (!PictureSanitiser.TryReadHeaderDimensions(data, out DetectedImageFormat fmt, out int w, out int h)
				|| w > PictureSanitiser.MaxRawSourceDimension
				|| h > PictureSanitiser.MaxRawSourceDimension) {
				return default;
			}
			return DecodeLocalPayload(data, fmt);
		} catch (Exception) {
			return default;
		}
	}

	private static PicturePickerThumbnails.LocalThumbnailPayload DecodeLocalPayload(byte[] data, DetectedImageFormat fmt) {
		if (fmt == DetectedImageFormat.Gif) {
			return GifDecoder.TryDecodeFirstFrame(data, PictureSanitiser.MaxGifDimension, out int gw, out int gh, out byte[] rgba)
				? new PicturePickerThumbnails.LocalThumbnailPayload { Width = gw, Height = gh, RawRgba = rgba }
				: default;
		}
		if (fmt == DetectedImageFormat.WebP) {
			return WebPDecoder.TryDecodeFirstFrame(data, PictureSanitiser.MaxRawSourceDimension, out int ww, out int wh, out byte[] rgba)
				? new PicturePickerThumbnails.LocalThumbnailPayload { Width = ww, Height = wh, RawRgba = rgba }
				: default;
		}
		return new PicturePickerThumbnails.LocalThumbnailPayload { EncodedBytes = data };
	}
}

/// <summary>Creates GIF/WEBP format badges on local file tiles.</summary>
internal static class PictureFormatBadge {
	/// <summary>Adds a compact GIF or WEBP corner badge to <paramref name="tileTransform"/> when the extension matches.</summary>
	internal static void AttachIfNeeded(Transform tileTransform, string extension) {
		if (string.Equals(extension, ".gif", StringComparison.OrdinalIgnoreCase)) {
			Attach(tileTransform, "GIF");
		} else if (string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase)) {
			Attach(tileTransform, "WEBP");
		}
	}

	private static void Attach(Transform tileTransform, string text) {
		if (tileTransform == null) return;
		GameObject badgeGo = UiPrimitives.CreateChild(tileTransform, "FormatBadge", typeof(RectTransform), typeof(Image));
		RectTransform rt = badgeGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(1f, 1f);
		rt.anchorMax = new Vector2(1f, 1f);
		rt.pivot = new Vector2(1f, 1f);
		rt.anchoredPosition = new Vector2(-6f, -6f);
		rt.sizeDelta = new Vector2(text.Length > 3 ? 42f : 34f, 18f);

		Image bg = badgeGo.GetComponent<Image>();
		bg.color = new Color(0.06f, 0.08f, 0.11f, 0.86f);
		bg.raycastTarget = false;

		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(badgeGo.transform, text, 10f, UiTheme.AccentOrange, FontStyles.Bold);
		lbl.alignment = TextAlignmentOptions.Center;
		lbl.raycastTarget = false;
		UiPrimitives.StretchFull(lbl.rectTransform);
	}
}
