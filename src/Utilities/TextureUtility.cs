// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Stationeers.PrefabKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Utilities;

/// <summary>
/// Texture, colour, shader, and renderer helpers delegating shared operations to
/// <see cref="Stationeers.PrefabKit"/> plus Signage-specific flag UV rotation.
/// </summary>
public static class TextureUtility {
	/// <summary>Shader property ID for Standard <c>_EmissionColor</c>.</summary>
	public static readonly int EmissionColorId = PrefabTextureHelper.EmissionColorId;
	/// <summary>Shader property ID for Standard <c>_EmissionMap</c>.</summary>
	public static readonly int EmissionMapId = PrefabTextureHelper.EmissionMapId;

	/// <inheritdoc cref="PrefabTextureHelper.CopyToReadable(Texture)"/>
	public static Texture2D CopyToReadable(Texture source) =>
		PrefabTextureHelper.CopyToReadable(source);

	/// <inheritdoc cref="PrefabTextureHelper.ResizeIfLarger(Texture2D, int, bool, bool)"/>
	public static Texture2D ResizeIfLarger(Texture2D source, int maxDimension, bool destroySource = false, bool mipChain = false) =>
		PrefabTextureHelper.ResizeIfLarger(source, maxDimension, destroySource, mipChain);

	/// <inheritdoc cref="PrefabTextureHelper.BlitToReadable(Texture, int, int, bool, bool, RenderTextureReadWrite)"/>
	public static Texture2D BlitToReadable(
		Texture source,
		int width,
		int height,
		bool mipChain = false,
		bool makeNoLongerReadable = false,
		RenderTextureReadWrite readWrite = RenderTextureReadWrite.sRGB
	) => PrefabTextureHelper.BlitToReadable(source, width, height, mipChain, makeNoLongerReadable, readWrite);

	/// <inheritdoc cref="PrefabTextureHelper.ApplyCoverTiling(Material, Texture, float)"/>
	public static void ApplyCoverTiling(Material material, Texture texture, float targetAspect) =>
		PrefabTextureHelper.ApplyCoverTiling(material, texture, targetAspect);

	/// <inheritdoc cref="PrefabTextureHelper.GetLuminance(Color)"/>
	public static float GetLuminance(Color color) =>
		PrefabTextureHelper.GetLuminance(color);

	/// <inheritdoc cref="PrefabTextureHelper.GetCustomColorIndex(Thing)"/>
	public static int GetCustomColorIndex(Thing thing) =>
		PrefabTextureHelper.GetCustomColorIndex(thing);

	/// <inheritdoc cref="PrefabTextureHelper.SetEmission(Material, Color, Texture, bool)"/>
	public static void SetEmission(Material material, Color color, Texture emissionMap = null, bool emissiveIsBlack = true) =>
		PrefabTextureHelper.SetEmission(material, color, emissionMap, emissiveIsBlack);

	/// <inheritdoc cref="PrefabTextureHelper.ClearEmission(Material)"/>
	public static void ClearEmission(Material material) =>
		PrefabTextureHelper.ClearEmission(material);

	/// <inheritdoc cref="PrefabRegistryHelper.EnsureRendererPropertyDictionaries(Thing)"/>
	public static void EnsureRendererPropertyDictionaries(Thing thing) =>
		PrefabRegistryHelper.EnsureRendererPropertyDictionaries(thing);

	/// <summary>
	/// Centre-crops a texture into a square, rotates it 90 degrees clockwise, and returns a new non-readable Texture2D.
	/// Used to compensate for 1x1 flag meshes whose UVs are rotated 90 degrees counter-clockwise.
	/// </summary>
	public static Texture2D CreateRotatedSquareCover(Texture2D source, int size = 512) {
		Texture2D readable = CopyToReadable(source);
		if (readable == null) return null;
		try {
			int srcW = readable.width;
			int srcH = readable.height;
			Color32[] srcPx = readable.GetPixels32();
			Color32[] square = new Color32[size * size];

			int cropSide = Mathf.Min(srcW, srcH);
			int x0 = (srcW - cropSide) / 2;
			int y0 = (srcH - cropSide) / 2;
			for (int y = 0; y < size; y++) {
				int sy = y0 + (y * cropSide) / size;
				int dstRow = y * size;
				int srcRow = sy * srcW;
				for (int x = 0; x < size; x++) {
					int sx = x0 + (x * cropSide) / size;
					square[dstRow + x] = srcPx[srcRow + sx];
				}
			}

			Color32[] rotated = PixelDrawing.RotateSquare90CW(square, size);
			Texture2D dst = new(size, size, TextureFormat.RGBA32, mipChain: true) {
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Trilinear,
				anisoLevel = 4
			};
			dst.SetPixels32(rotated);
			dst.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			return dst;
		} finally {
			Object.Destroy(readable);
		}
	}
}
