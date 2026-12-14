// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Reflection;
using Signage.Utilities;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Icons;

/// <summary>
/// Texture decoding, picker thumbnail caching, arrow generation, and procedural circle builders
/// for <see cref="IconRegistry"/>.
/// </summary>
public static partial class IconRegistry {
	/// <summary>
	/// Lazily decodes and caches the full-resolution readable icon texture for the given icon key.
	/// </summary>
	public static Texture2D GetIconTexture(string key) {
		if (string.IsNullOrEmpty(key)) return null;
		Initialize();
		if (BuiltinIconTextures.TryGetValue(key, out Texture2D cachedBuiltin)) {
			return cachedBuiltin;
		}
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			Texture2D builtinTex = builtinEntry.IsProceduralCircle
				? CreateCircleIconTexture(128)
				: LoadEmbeddedResource(_assembly, builtinEntry.ResourceName, makeNoLongerReadable: false);
			BuiltinIconTextures[key] = builtinTex;
			return builtinTex;
		}
		if (CustomIconTextures.TryGetValue(key, out Texture2D cached)) {
			return cached;
		}
		if (!CustomIcons.TryGetValue(key, out CustomIconEntry entry) || entry.PngBytes == null) {
			return null;
		}
		Texture2D tex = LoadTextureFromBytes(entry.PngBytes, makeNoLongerReadable: false);
		CustomIconTextures[key] = tex;
		return tex;
	}

	/// <summary>
	/// Lazily creates a 64x64 non-readable GPU thumbnail for the given icon key.
	/// </summary>
	public static Texture2D GetPickerThumbnail(string key) {
		if (string.IsNullOrEmpty(key)) return null;
		Initialize();
		if (BuiltinPickerThumbnails.TryGetValue(key, out Texture2D cachedBuiltinThumb)) {
			return cachedBuiltinThumb;
		}
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			Texture2D builtinThumb = null;
			if (builtinEntry.IsProceduralCircle) {
				builtinThumb = CreateCircleIconTexture(64, makeNoLongerReadable: true);
			} else if (BuiltinIconTextures.TryGetValue(key, out Texture2D fullBuiltin) && fullBuiltin != null) {
				builtinThumb = DownsampleToGpuOnly(fullBuiltin, 64);
			} else {
				Texture2D tempBuiltin = LoadEmbeddedResource(_assembly, builtinEntry.ResourceName, makeNoLongerReadable: false);
				if (tempBuiltin != null) {
					builtinThumb = DownsampleToGpuOnly(tempBuiltin, 64);
					UnityEngine.Object.Destroy(tempBuiltin);
				}
			}
			BuiltinPickerThumbnails[key] = builtinThumb;
			return builtinThumb;
		}
		if (CustomPickerThumbnails.TryGetValue(key, out Texture2D cached)) {
			return cached;
		}
		if (!CustomIcons.TryGetValue(key, out CustomIconEntry entry) || entry.PngBytes == null) {
			return null;
		}
		Texture2D thumb = null;
		if (CustomIconTextures.TryGetValue(key, out Texture2D full) && full != null) {
			thumb = DownsampleToGpuOnly(full, 64);
		} else {
			Texture2D temp = LoadTextureFromBytes(entry.PngBytes, makeNoLongerReadable: false);
			if (temp != null) {
				thumb = DownsampleToGpuOnly(temp, 64);
				UnityEngine.Object.Destroy(temp);
			}
		}
		CustomPickerThumbnails[key] = thumb;
		return thumb;
	}

	/// <summary>
	/// Lazily decodes and caches the requested arrow texture.
	/// </summary>
	public static Texture2D GetArrowTexture(ArrowDirection dir) {
		if (dir == ArrowDirection.None) return null;
		Initialize();
		if (ArrowTextures.TryGetValue(dir, out Texture2D cached)) {
			return cached;
		}

		Texture2D tex = ArrowResourceNames.TryGetValue(dir, out string res)
			? LoadEmbeddedResource(_assembly, res, makeNoLongerReadable: false)
			: null;
		ArrowTextures[dir] = tex;
		return tex;
	}

	/// <summary>
	/// Mirrors a directional arrow horizontally for the reverse side of a projecting flag sign.
	/// </summary>
	public static ArrowDirection MirrorHorizontal(ArrowDirection dir) => dir switch {
		ArrowDirection.Left => ArrowDirection.Right,
		ArrowDirection.Right => ArrowDirection.Left,
		ArrowDirection.UpLeft => ArrowDirection.UpRight,
		ArrowDirection.UpRight => ArrowDirection.UpLeft,
		ArrowDirection.DownLeft => ArrowDirection.DownRight,
		ArrowDirection.DownRight => ArrowDirection.DownLeft,
		_ => dir
	};

	private static Texture2D CreateCircleIconTexture(int size, bool makeNoLongerReadable = false) {
		Color32[] pixels = new Color32[size * size];
		float center = size * 0.5f;
		float radius = size * 0.42f;
		for (int y = 0; y < size; y++) {
			float dy = (y + 0.5f) - center;
			int row = y * size;
			for (int x = 0; x < size; x++) {
				float dx = (x + 0.5f) - center;
				float dist = Mathf.Sqrt(dx * dx + dy * dy);
				float cov = Mathf.Clamp01(radius + 0.75f - dist);
				byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255);
				pixels[row + x] = new Color32(255, 255, 255, a);
			}
		}
		Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false) {
			name = "SignageIcon_Circle",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: makeNoLongerReadable);
		return tex;
	}

	private static Texture2D DownsampleToGpuOnly(Texture2D src, int targetSize) {
		Texture2D thumb = TextureUtility.BlitToReadable(
			src,
			targetSize,
			targetSize,
			mipChain: false,
			makeNoLongerReadable: true,
			readWrite: RenderTextureReadWrite.Default
		);
		if (thumb != null) {
			thumb.wrapMode = TextureWrapMode.Clamp;
			thumb.filterMode = FilterMode.Bilinear;
		}
		return thumb;
	}

	private static string FindResource(string[] resources, string suffix) {
		if (resources == null) return null;
		foreach (string res in resources) {
			if (res.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
				return res;
			}
		}
		return null;
	}

	private static Texture2D LoadEmbeddedResource(Assembly asm, string resourceName, bool makeNoLongerReadable) {
		byte[] data = EmbeddedBundleLoader.ReadEmbeddedResource(asm, resourceName);
		return data == null ? null : LoadTextureFromBytes(data, makeNoLongerReadable);
	}

	private static Texture2D LoadTextureFromBytes(byte[] data, bool makeNoLongerReadable) {
		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(tex, data, markNonReadable: makeNoLongerReadable)) {
			UnityEngine.Object.Destroy(tex);
			return null;
		}
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		return tex;
	}
}
