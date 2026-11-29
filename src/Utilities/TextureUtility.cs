// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace Signage.Utilities;

/// <summary>
/// Shared texture, colour, shader, and renderer helpers used across signs, pictures, tape, and prefabs.
/// </summary>
public static class TextureUtility {
	public static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
	public static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");

	/// <summary>
	/// Copies any GPU texture (including non-readable textures) into a new readable RGBA32 Texture2D.
	/// Caller owns the returned texture and must destroy it when finished.
	/// </summary>
	public static Texture2D CopyToReadable(Texture source) {
		if (source == null || source.width <= 0 || source.height <= 0) {
			return null;
		}
		return BlitToReadable(source, source.width, source.height, mipChain: false);
	}

	/// <summary>
	/// Downscales a texture so its largest dimension does not exceed maxDimension while preserving aspect ratio.
	/// Returns the original texture instance if it already fits within maxDimension.
	/// </summary>
	public static Texture2D ResizeIfLarger(Texture2D source, int maxDimension, bool destroySource = false, bool mipChain = false) {
		if (source == null || maxDimension <= 0) {
			return source;
		}
		int maxSide = Mathf.Max(source.width, source.height);
		if (maxSide <= maxDimension) {
			return source;
		}

		float scale = (float)maxDimension / maxSide;
		int newW = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
		int newH = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
		Texture2D resized = BlitToReadable(source, newW, newH, mipChain);

		if (destroySource) {
			Object.Destroy(source);
		}
		return resized;
	}

	/// <summary>
	/// Blits any texture to an explicit pixel size on the GPU and reads back an RGBA32 Texture2D.
	/// Pass <paramref name="makeNoLongerReadable"/> = true to drop the CPU copy once uploaded to the GPU.
	/// </summary>
	public static Texture2D BlitToReadable(
		Texture source,
		int width,
		int height,
		bool mipChain = false,
		bool makeNoLongerReadable = false,
		RenderTextureReadWrite readWrite = RenderTextureReadWrite.sRGB
	) {
		if (source == null || width <= 0 || height <= 0) {
			return null;
		}

		RenderTexture prev = RenderTexture.active;
		RenderTexture rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, readWrite);
		try {
			Graphics.Blit(source, rt);
			RenderTexture.active = rt;
			Texture2D copy = new Texture2D(width, height, TextureFormat.RGBA32, mipChain);
			copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
			copy.Apply(updateMipmaps: mipChain, makeNoLongerReadable: makeNoLongerReadable);
			return copy;
		} finally {
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(rt);
		}
	}

	/// <summary>
	/// Applies centre-cropped "cover" UV tiling so a texture fills a surface of targetAspect without stretching.
	/// </summary>
	public static void ApplyCoverTiling(Material material, Texture texture, float targetAspect) {
		if (material == null) {
			return;
		}
		if (texture == null || texture.width <= 0 || texture.height <= 0 || targetAspect <= 0f) {
			material.mainTextureScale = Vector2.one;
			material.mainTextureOffset = Vector2.zero;
			return;
		}

		float texAspect = (float)texture.width / texture.height;
		if (texAspect > targetAspect) {
			float scaleX = targetAspect / texAspect;
			material.mainTextureScale = new Vector2(scaleX, 1f);
			material.mainTextureOffset = new Vector2((1f - scaleX) * 0.5f, 0f);
		} else {
			float scaleY = texAspect / targetAspect;
			material.mainTextureScale = new Vector2(1f, scaleY);
			material.mainTextureOffset = new Vector2(0f, (1f - scaleY) * 0.5f);
		}
	}

	/// <summary>
	/// Returns perceived Rec.601 luminance in [0..1] for auto-contrast ink selection.
	/// </summary>
	public static float GetLuminance(Color color) =>
		0.299f * color.r + 0.587f * color.g + 0.114f * color.b;

	/// <summary>
	/// Resolves the custom paint swatch index on a Thing, or -1 if unpainted.
	/// </summary>
	public static int GetCustomColorIndex(Thing thing) {
		if (thing == null) {
			return -1;
		}
		return thing.CustomColor != null && thing.CustomColor.IsSet ? thing.CustomColor.Index : -1;
	}

	/// <summary>
	/// Enables Standard-shader emission on <paramref name="material"/> with the given colour and optional mask.
	/// </summary>
	public static void SetEmission(Material material, Color color, Texture emissionMap = null, bool emissiveIsBlack = true) {
		if (material == null) return;
		material.EnableKeyword("_EMISSION");
		material.globalIlluminationFlags = emissiveIsBlack
			? MaterialGlobalIlluminationFlags.EmissiveIsBlack
			: MaterialGlobalIlluminationFlags.None;
		if (material.HasProperty(EmissionMapId)) {
			material.SetTexture(EmissionMapId, emissionMap);
		}
		if (material.HasProperty(EmissionColorId)) {
			material.SetColor(EmissionColorId, color);
		}
	}

	/// <summary>
	/// Disables Standard-shader emission and clears any bound emission colour and mask.
	/// </summary>
	public static void ClearEmission(Material material) {
		if (material == null) return;
		if (material.HasProperty(EmissionColorId)) {
			material.SetColor(EmissionColorId, Color.black);
		}
		if (material.HasProperty(EmissionMapId)) {
			material.SetTexture(EmissionMapId, null);
		}
		material.DisableKeyword("_EMISSION");
	}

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

	/// <summary>
	/// Ensures ThingRenderer property dictionaries exist on cloned prefabs so vanilla shader
	/// property updates never throw NullReferenceException.
	/// </summary>
	public static void EnsureRendererPropertyDictionaries(Thing thing) {
		if (thing?.Renderers == null) {
			return;
		}
		foreach (ThingRenderer tr in thing.Renderers) {
			if (tr == null) continue;
			tr._vectorProperties ??= new Dictionary<int, Vector4>();
			tr._floatProperties ??= new Dictionary<int, float>();
		}
	}
}
