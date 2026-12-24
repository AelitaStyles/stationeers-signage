// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts;
using UnityEngine;

namespace Signage.Icons;

/// <summary>
/// Texture decoding, picker thumbnail caching, and arrow lookup for <see cref="IconRegistry"/>.
/// </summary>
public static partial class IconRegistry {
	/// <summary>
	/// Lazily decodes and caches the full-resolution readable icon texture for the given icon key.
	/// </summary>
	public static Texture2D GetIconTexture(string key) {
		if (GameManager.IsBatchMode || string.IsNullOrEmpty(key)) return null;
		Initialize();
		if (BuiltinIconTextures.TryGetValue(key, out Texture2D cachedBuiltin)) {
			return cachedBuiltin;
		}
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			Texture2D builtinTex = builtinEntry.IsProceduralCircle
				? IconTextureLoader.CreateCircleIconTexture(128)
				: IconTextureLoader.LoadEmbeddedResource(_assembly, builtinEntry.ResourceName, makeNoLongerReadable: false);
			BuiltinIconTextures[key] = builtinTex;
			return builtinTex;
		}
		if (CustomIconTextures.TryGetValue(key, out Texture2D cached)) {
			return cached;
		}
		if (!CustomIcons.TryGetValue(key, out CustomIconEntry entry) || entry.PngBytes == null) {
			return null;
		}
		Texture2D tex = IconTextureLoader.LoadTextureFromBytes(entry.PngBytes, makeNoLongerReadable: false);
		CustomIconTextures[key] = tex;
		return tex;
	}

	/// <summary>
	/// Lazily creates a 64x64 non-readable GPU thumbnail for the given icon key.
	/// </summary>
	public static Texture2D GetPickerThumbnail(string key) {
		if (GameManager.IsBatchMode || string.IsNullOrEmpty(key)) return null;
		Initialize();
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			return GetOrCreateBuiltinThumbnail(key, builtinEntry);
		}
		return GetOrCreateCustomThumbnail(key);
	}

	private static Texture2D GetOrCreateBuiltinThumbnail(string key, BuiltinIconEntry entry) {
		if (BuiltinPickerThumbnails.TryGetValue(key, out Texture2D cached)) {
			return cached;
		}

		Texture2D thumb;
		if (entry.IsProceduralCircle) {
			thumb = IconTextureLoader.CreateCircleIconTexture(64, makeNoLongerReadable: true);
		} else if (BuiltinIconTextures.TryGetValue(key, out Texture2D full) && full != null) {
			thumb = IconTextureLoader.DownsampleToGpuOnly(full, 64);
		} else {
			thumb = LoadAndDownsample(() => IconTextureLoader.LoadEmbeddedResource(_assembly, entry.ResourceName, makeNoLongerReadable: false));
		}

		BuiltinPickerThumbnails[key] = thumb;
		return thumb;
	}

	private static Texture2D GetOrCreateCustomThumbnail(string key) {
		if (CustomPickerThumbnails.TryGetValue(key, out Texture2D cached)) {
			return cached;
		}
		if (!CustomIcons.TryGetValue(key, out CustomIconEntry entry) || entry.PngBytes == null) {
			return null;
		}

		Texture2D thumb = CustomIconTextures.TryGetValue(key, out Texture2D full) && full != null
			? IconTextureLoader.DownsampleToGpuOnly(full, 64)
			: LoadAndDownsample(() => IconTextureLoader.LoadTextureFromBytes(entry.PngBytes, makeNoLongerReadable: false));

		CustomPickerThumbnails[key] = thumb;
		return thumb;
	}

	private static Texture2D LoadAndDownsample(Func<Texture2D> loader) {
		Texture2D temp = loader();
		if (temp == null) return null;
		Texture2D thumb = IconTextureLoader.DownsampleToGpuOnly(temp, 64);
		UnityEngine.Object.Destroy(temp);
		return thumb;
	}

	/// <summary>
	/// Lazily decodes and caches the requested arrow texture.
	/// </summary>
	public static Texture2D GetArrowTexture(ArrowDirection dir) {
		if (GameManager.IsBatchMode || dir == ArrowDirection.None) return null;
		Initialize();
		if (ArrowTextures.TryGetValue(dir, out Texture2D cached)) {
			return cached;
		}

		Texture2D tex = ArrowResourceNames.TryGetValue(dir, out string res)
			? IconTextureLoader.LoadEmbeddedResource(_assembly, res, makeNoLongerReadable: false)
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

	private static string FindResource(string[] resources, string suffix) {
		if (resources == null) return null;
		for (int i = 0; i < resources.Length; i++) {
			if (resources[i].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
				return resources[i];
			}
		}
		return null;
	}
}
