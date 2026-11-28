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
