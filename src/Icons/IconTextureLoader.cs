// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Reflection;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Icons;

/// <summary>
/// Decodes embedded/custom icon PNGs, builds procedural circle icons, and creates GPU-only picker thumbnails.
/// </summary>
internal static class IconTextureLoader {
	/// <summary>
	/// Encodes a potentially non-readable <see cref="Texture2D"/> to PNG bytes, blitting to a temporary readable copy if needed.
	/// </summary>
	internal static byte[] EncodeTextureToPng(Texture2D texture) {
		if (texture == null) return Array.Empty<byte>();

		Texture2D readable = texture;
		bool createdTemp = false;
		if (!texture.isReadable) {
			readable = PrefabTextureHelper.BlitToReadable(texture, texture.width, texture.height, mipChain: false, makeNoLongerReadable: false);
			if (readable == null) return Array.Empty<byte>();
			createdTemp = true;
		}

		try {
			return ImageConversion.EncodeToPNG(readable) ?? Array.Empty<byte>();
		} finally {
			if (createdTemp && readable != null) {
				UnityEngine.Object.Destroy(readable);
			}
		}
	}

	/// <summary>
	/// Generates a smooth anti-aliased white circle texture used for transit line badges.
	/// </summary>
	internal static Texture2D CreateCircleIconTexture(int size, bool makeNoLongerReadable = false) {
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
		Texture2D tex = new(size, size, TextureFormat.RGBA32, mipChain: false) {
			name = "SignageIcon_Circle",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: makeNoLongerReadable);
		return tex;
	}

	/// <summary>
	/// Downsamples <paramref name="src"/> to a square non-readable GPU thumbnail of <paramref name="targetSize"/>.
	/// </summary>
	internal static Texture2D DownsampleToGpuOnly(Texture2D src, int targetSize) {
		Texture2D thumb = PrefabTextureHelper.BlitToReadable(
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
			thumb.hideFlags = HideFlags.HideAndDontSave;
		}
		return thumb;
	}

	/// <summary>
	/// Loads a PNG embedded resource from <paramref name="asm"/> into a clamped bilinear <see cref="Texture2D"/>.
	/// </summary>
	internal static Texture2D LoadEmbeddedResource(Assembly asm, string resourceName, bool makeNoLongerReadable) {
		byte[] data = EmbeddedAssetPack.ReadEmbeddedResource(asm, resourceName);
		return data == null ? null : LoadTextureFromBytes(data, makeNoLongerReadable);
	}

	/// <summary>
	/// Decodes raw PNG bytes into a clamped bilinear <see cref="Texture2D"/>.
	/// </summary>
	internal static Texture2D LoadTextureFromBytes(byte[] data, bool makeNoLongerReadable) {
		Texture2D tex = new(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(tex, data, markNonReadable: makeNoLongerReadable)) {
			UnityEngine.Object.Destroy(tex);
			return null;
		}
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		tex.hideFlags = HideFlags.HideAndDontSave;
		return tex;
	}
}
