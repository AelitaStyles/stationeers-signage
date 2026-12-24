// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Paint;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Shared GPU-instanced material and procedural pattern texture cache for Marking, Hazard, and Chevron tape.
/// </summary>
internal static class TapeMaterialCache {
	private static readonly Dictionary<(TapeStyle style, int colorIdx, int secondaryIdx, PhosphorColorId p1, PhosphorColorId p2, int variant), (Texture2D albedo, Texture2D emissionMask)> PatternCache = new();
	private static readonly MaterialVariantCache<(TapeStyle style, int colorIdx, int secondaryIdx, PhosphorColorId p1, PhosphorColorId p2, int variant)> SharedMaterialCache = new();
	private static Material _baseTapeMaterial;

	/// <summary>Destroys all cached shared tape materials and procedural pattern textures.</summary>
	internal static void ResetStaticCaches() {
		SharedMaterialCache.Clear();
		if (_baseTapeMaterial != null) {
			Object.Destroy(_baseTapeMaterial);
			_baseTapeMaterial = null;
		}
		PatternCache.Clear();
	}

	/// <summary>Returns a cached GPU-instanced material for the given tape style, colour, phosphor, and variant.</summary>
	internal static Material GetOrCreateSharedTapeMaterial(
		TapeStyle style,
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		int patternVariant = 0
	) {
		Material baseMat = GetOrCreateBaseTapeMaterial();
		if (baseMat == null) return null;

		int variant = style == TapeStyle.HazardStripe ? (patternVariant & 3) : 0;
		var key = (style, colorIdx, secondaryIdx, primaryPhosphor, secondaryPhosphor, variant);
		string variantName = $"SignageTapeShared_{style}_c{colorIdx}_s{secondaryIdx}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}_v{variant}";
		return SharedMaterialCache.GetOrCreate(baseMat, key, variantName, mat => {
			if (style == TapeStyle.Solid) {
				ConfigureSolidMaterial(mat, painted, primaryPhosphor);
			} else {
				ConfigurePatternMaterial(mat, style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, variant);
			}
		});
	}

	private static Material GetOrCreateBaseTapeMaterial() {
		if (PrefabRegistryHelper.IsHeadless) return null;
		if (_baseTapeMaterial != null) return _baseTapeMaterial;

		Shader standard = Shader.Find("Standard");
		Material mat = standard != null ? new Material(standard) : new Material(Shader.Find("Sprites/Default"));
		mat.name = "SignageTapeBase";
		mat.hideFlags = HideFlags.HideAndDontSave;
		mat.enableInstancing = true;
		if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
		if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.20f);
		_baseTapeMaterial = mat;
		return mat;
	}

	private static void ConfigureSolidMaterial(Material mat, Color? painted, PhosphorColorId primaryPhosphor) {
		mat.mainTexture = null;
		if (primaryPhosphor != PhosphorColorId.None) {
			mat.color = PhosphorPalette.GetDaylightColor(primaryPhosphor);
			PrefabTextureHelper.SetEmission(mat, PhosphorPalette.GetGlowColor(primaryPhosphor) * 0.28f);
		} else {
			mat.color = painted ?? TapeStrip.DefaultDaylight;
			PrefabTextureHelper.ClearEmission(mat);
		}
	}

	private static void ConfigurePatternMaterial(
		Material mat,
		TapeStyle style,
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		int variant
	) {
		bool isGlow = primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None;
		var (albedo, mask) = GetOrCreatePatternTextures(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, variant);
		mat.color = Color.white;
		mat.mainTexture = albedo;
		if (isGlow && mask != null) {
			PrefabTextureHelper.SetEmission(mat, Color.white * 0.28f, mask);
		} else {
			PrefabTextureHelper.ClearEmission(mat);
		}
	}

	/// <summary>Returns cached repeating albedo and optional phosphor emission-mask textures for a tape pattern.</summary>
	internal static (Texture2D albedo, Texture2D emissionMask) GetOrCreatePatternTextures(
		TapeStyle style,
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		int patternVariant = 0
	) {
		int variant = style == TapeStyle.HazardStripe ? (patternVariant & 3) : 0;
		var key = (style, colorIdx, secondaryIdx, primaryPhosphor, secondaryPhosphor, variant);
		if (PatternCache.TryGetValue(key, out var cached) && cached.albedo != null) {
			return cached;
		}

		bool isGlow = primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None;
		ResolvePatternColors(painted, secondary, primaryPhosphor, secondaryPhosphor,
			out Color baseColor, out Color stripeColor, out Color baseGlow, out Color stripeGlow);

		const int size = 128;
		BuildPatternPixels(style, variant, isGlow, baseColor, stripeColor, baseGlow, stripeGlow, size,
			out Color32[] albedoPixels, out Color32[] maskPixels);

		Texture2D albedoTex = SharedMaterialCache.TrackOwnedTexture(
			CreateRepeatingTexture($"SignageTape_{style}_c{colorIdx}_s{secondaryIdx}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}", size, albedoPixels)
		);
		Texture2D maskTex = maskPixels != null
			? SharedMaterialCache.TrackOwnedTexture(
				CreateRepeatingTexture($"SignageTapeMask_{style}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}", size, maskPixels)
			)
			: null;

		var result = (albedoTex, maskTex);
		PatternCache[key] = result;
		return result;
	}

	private static void ResolvePatternColors(
		Color? painted,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		out Color baseColor,
		out Color stripeColor,
		out Color baseGlow,
		out Color stripeGlow
	) {
		baseGlow = Color.black;
		stripeGlow = Color.black;

		if (primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None) {
			ResolvePhosphorPatternColors(painted, secondary, primaryPhosphor, secondaryPhosphor, out baseColor, out stripeColor, out baseGlow, out stripeGlow);
			return;
		}
		if (secondary.HasValue) {
			baseColor = painted ?? TapeStrip.DefaultDaylight;
			stripeColor = secondary.Value;
			return;
		}
		if (painted.HasValue) {
			bool isLight = PrefabTextureHelper.GetLuminance(painted.Value) > 0.52f;
			baseColor = isLight ? painted.Value : TapeStrip.DefaultDaylight;
			stripeColor = isLight ? TapeStrip.IsoInkBlack : painted.Value;
			return;
		}

		baseColor = TapeStrip.DefaultDaylight;
		stripeColor = TapeStrip.IsoInkBlack;
	}

	private static void ResolvePhosphorPatternColors(
		Color? painted,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		out Color baseColor,
		out Color stripeColor,
		out Color baseGlow,
		out Color stripeGlow
	) {
		baseGlow = primaryPhosphor != PhosphorColorId.None ? PhosphorPalette.GetGlowColor(primaryPhosphor) : Color.black;
		stripeGlow = secondaryPhosphor != PhosphorColorId.None ? PhosphorPalette.GetGlowColor(secondaryPhosphor) : Color.black;

		if (!secondary.HasValue && secondaryPhosphor == PhosphorColorId.None) {
			baseColor = PhosphorPalette.GetDaylightColor(primaryPhosphor);
			stripeColor = TapeStrip.IsoInkBlack;
			return;
		}

		baseColor = primaryPhosphor != PhosphorColorId.None
			? PhosphorPalette.GetDaylightColor(primaryPhosphor)
			: (painted ?? TapeStrip.DefaultDaylight);
		stripeColor = secondaryPhosphor != PhosphorColorId.None
			? PhosphorPalette.GetDaylightColor(secondaryPhosphor)
			: secondary.Value;
	}

	private static void BuildPatternPixels(
		TapeStyle style,
		int variant,
		bool isGlow,
		Color baseColor,
		Color stripeColor,
		Color baseGlow,
		Color stripeGlow,
		int size,
		out Color32[] albedoPixels,
		out Color32[] maskPixels
	) {
		albedoPixels = new Color32[size * size];
		maskPixels = isGlow ? new Color32[size * size] : null;
		Color32 cBase = Opaque(baseColor);
		Color32 cStripe = Opaque(stripeColor);
		Color32 cBaseGlow = Opaque(baseGlow);
		Color32 cStripeGlow = Opaque(stripeGlow);

		int half = size / 2;
		int phase = (variant & 1) != 0 ? half : 0;
		bool invertDiag = (variant & 2) != 0;

		for (int y = 0; y < size; y++) {
			int row = y * size;
			int dy = Mathf.Abs(y - half);
			for (int x = 0; x < size; x++) {
				bool isStripe = IsStripePixel(style, x, y, dy, size, half, phase, invertDiag);
				albedoPixels[row + x] = isStripe ? cStripe : cBase;
				if (maskPixels != null) {
					maskPixels[row + x] = isStripe ? cStripeGlow : cBaseGlow;
				}
			}
		}
	}

	private static bool IsStripePixel(TapeStyle style, int x, int y, int dy, int size, int half, int phase, bool invertDiag) {
		if (style == TapeStyle.Chevron) {
			return ((x - dy + size * 2) % size) < half;
		}
		int diag = invertDiag ? (x - y + size * 2) : (x + y);
		return ((diag + phase) % size) < half;
	}

	private static Color32 Opaque(Color c) {
		Color32 c32 = c;
		c32.a = 255;
		return c32;
	}

	private static Texture2D CreateRepeatingTexture(string name, int size, Color32[] pixels) {
		Texture2D tex = new(size, size, TextureFormat.RGBA32, mipChain: true) {
			name = name,
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return tex;
	}
}
