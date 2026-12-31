// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;

namespace Signage.Doors;

/// <summary>
/// Offscreen supersampled alpha-mask downsampling helpers for signage and decal overlays.
/// </summary>
public static class PrefabAlphaMaskHelper {
	/// <summary>
	/// 2x2 box-filters a supersampled offscreen alpha mask into a mipmapped white-alpha <see cref="Texture2D"/>.
	/// Caller owns and must destroy the returned texture.
	/// </summary>
	public static Texture2D Downsample2x(Texture2D source, int dstW, int dstH, string name = "AlphaMask") {
		if (source == null || dstW <= 0 || dstH <= 0) {
			return null;
		}
		Color32[] src = source.GetPixels32();
		int srcW = source.width;
		Color32[] dst = new Color32[dstW * dstH];

		for (int y = 0; y < dstH; y++) {
			int sy0 = y * 2 * srcW;
			int sy1 = (y * 2 + 1) * srcW;
			int row = y * dstW;
			for (int x = 0; x < dstW; x++) {
				int sx = x * 2;
				int a = (src[sy0 + sx].a + src[sy0 + sx + 1].a + src[sy1 + sx].a + src[sy1 + sx + 1].a + 2) >> 2;
				dst[row + x] = new Color32(255, 255, 255, (byte)a);
			}
		}

		Texture2D tex = new(dstW, dstH, TextureFormat.RGBA32, mipChain: true) {
			name = name,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels32(dst);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return tex;
	}
}
