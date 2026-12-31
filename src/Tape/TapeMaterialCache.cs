// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Paint;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>Cached repeating textures and metallic finish mode for a patterned tape variant.</summary>
internal readonly struct TapePatternAssets {
	public readonly Texture2D Albedo;
	public readonly Texture2D EmissionMask;
	public readonly Texture2D MetallicMap;
	public readonly MetallicFinishMode MetallicMode;

	public TapePatternAssets(Texture2D albedo, Texture2D emissionMask, Texture2D metallicMap, MetallicFinishMode metallicMode) {
		Albedo = albedo;
		EmissionMask = emissionMask;
		MetallicMap = metallicMap;
		MetallicMode = metallicMode;
	}
}

/// <summary>
/// Shared GPU-instanced material and procedural pattern texture cache for Marking, Hazard, and Chevron tape.
/// </summary>
internal static class TapeMaterialCache {
	private static readonly Dictionary<(TapeStyle style, int colorIdx, int secondaryIdx, PhosphorColorId p1, PhosphorColorId p2, int variant), TapePatternAssets> PatternCache = new();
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
				ConfigureSolidMaterial(mat, colorIdx, painted, primaryPhosphor);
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

	private static void ConfigureSolidMaterial(Material mat, int colorIdx, Color? painted, PhosphorColorId primaryPhosphor) {
		mat.mainTexture = null;
		if (primaryPhosphor != PhosphorColorId.None) {
			mat.color = PhosphorPalette.GetDaylightColor(primaryPhosphor);
			PrefabTextureHelper.SetEmission(mat, PhosphorPalette.GetGlowColor(primaryPhosphor) * 0.28f);
			MetallicPaintHelper.ApplyMatteFinish(mat, MetallicPaintMath.TapeBaseSmoothness);
		} else {
			mat.color = painted ?? TapeStrip.DefaultDaylight;
			PrefabTextureHelper.ClearEmission(mat);
			if (MetallicPaintHelper.IsMetallicSwatch(colorIdx)) {
				MetallicPaintHelper.ApplyUniformMetallicFinish(mat);
			} else {
				MetallicPaintHelper.ApplyMatteFinish(mat, MetallicPaintMath.TapeBaseSmoothness);
			}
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
		TapePatternAssets assets = GetOrCreatePatternAssets(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, variant);
		mat.color = Color.white;
		mat.mainTexture = assets.Albedo;
		if (isGlow && assets.EmissionMask != null) {
			PrefabTextureHelper.SetEmission(mat, Color.white * 0.28f, assets.EmissionMask);
		} else {
			MetallicPaintHelper.ClearEmission(mat);
		}
		ApplyTapeMetallicFinish(mat, assets.MetallicMode, assets.MetallicMap, MetallicPaintMath.TapeBaseSmoothness);
	}

	/// <summary>Clears emission on a tape material while preserving metallic shader keywords.</summary>
	internal static void ClearEmission(Material mat) => MetallicPaintHelper.ClearEmission(mat);

	/// <summary>Applies matte, uniform metallic, or per-pixel metallic-gloss finish onto a tape material.</summary>
	internal static void ApplyTapeMetallicFinish(Material mat, MetallicFinishMode mode, Texture2D metallicMap, float baseSmoothness) {
		if (mode == MetallicFinishMode.Mapped && metallicMap != null) {
			MetallicPaintHelper.ApplyMappedMetallicFinish(mat, metallicMap, baseSmoothness);
		} else if (mode == MetallicFinishMode.UniformMetallic) {
			MetallicPaintHelper.ApplyUniformMetallicFinish(mat);
		} else {
			MetallicPaintHelper.ApplyMatteFinish(mat, baseSmoothness);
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
		TapePatternAssets assets = GetOrCreatePatternAssets(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, patternVariant);
		return (assets.Albedo, assets.EmissionMask);
	}

	/// <summary>Returns cached repeating albedo, optional phosphor emission mask, and metallic map for a tape pattern.</summary>
	internal static TapePatternAssets GetOrCreatePatternAssets(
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
		if (PatternCache.TryGetValue(key, out TapePatternAssets cached) && cached.Albedo != null) {
			return cached;
		}

		bool isGlow = primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None;
		ResolvePatternColors(painted, secondary, primaryPhosphor, secondaryPhosphor,
			out Color baseColor, out Color stripeColor, out Color baseGlow, out Color stripeGlow);
		ResolvePatternMetallics(colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor,
			out bool baseMetallic, out bool stripeMetallic);
		MetallicFinishMode metallicMode = MetallicPaintMath.ResolveTwoChannelFinishMode(baseMetallic, stripeMetallic);

		const int size = 128;
		BuildPatternPixels(style, variant, isGlow, metallicMode == MetallicFinishMode.Mapped, baseColor, stripeColor, baseGlow, stripeGlow, baseMetallic, stripeMetallic, size,
			out Color32[] albedoPixels, out Color32[] maskPixels, out Color32[] metallicPixels);

		Texture2D albedoTex = SharedMaterialCache.TrackOwnedTexture(
			CreateRepeatingTexture($"SignageTape_{style}_c{colorIdx}_s{secondaryIdx}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}", size, albedoPixels)
		);
		Texture2D maskTex = maskPixels != null
			? SharedMaterialCache.TrackOwnedTexture(
				CreateRepeatingTexture($"SignageTapeMask_{style}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}", size, maskPixels)
			)
			: null;
		Texture2D metallicTex = metallicPixels != null
			? SharedMaterialCache.TrackOwnedTexture(
				CreateRepeatingMetallicTexture($"SignageTapeMetal_{style}_c{colorIdx}_s{secondaryIdx}", size, metallicPixels)
			)
			: null;

		TapePatternAssets result = new(albedoTex, maskTex, metallicTex, metallicMode);
		PatternCache[key] = result;
		return result;
	}

	private static void ResolvePatternMetallics(
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		out bool baseMetallic,
		out bool stripeMetallic
	) {
		bool primaryIsMetal = MetallicPaintHelper.IsMetallicSwatch(colorIdx, primaryPhosphor);
		bool secondaryIsMetal = MetallicPaintHelper.IsMetallicSwatch(secondaryIdx, secondaryPhosphor);

		if (primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None) {
			if (!secondary.HasValue && secondaryPhosphor == PhosphorColorId.None) {
				baseMetallic = false;
				stripeMetallic = false;
				return;
			}
			baseMetallic = primaryIsMetal;
			stripeMetallic = secondaryIsMetal;
			return;
		}
		if (secondary.HasValue) {
			baseMetallic = primaryIsMetal;
			stripeMetallic = secondaryIsMetal;
			return;
		}
		if (painted.HasValue) {
			bool isLight = PrefabTextureHelper.GetLuminance(painted.Value) > 0.52f;
			baseMetallic = isLight && primaryIsMetal;
			stripeMetallic = !isLight && primaryIsMetal;
			return;
		}

		baseMetallic = false;
		stripeMetallic = false;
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

	private readonly struct PatternPalette {
		public readonly Color32 BaseColor;
		public readonly Color32 StripeColor;
		public readonly Color32 BaseGlow;
		public readonly Color32 StripeGlow;
		public readonly Color32 BaseMetal;
		public readonly Color32 StripeMetal;

		public PatternPalette(Color baseColor, Color stripeColor, Color baseGlow, Color stripeGlow, bool baseMetallic, bool stripeMetallic) {
			BaseColor = Opaque(baseColor);
			StripeColor = Opaque(stripeColor);
			BaseGlow = Opaque(baseGlow);
			StripeGlow = Opaque(stripeGlow);
			BaseMetal = MetallicPaintMath.EncodeMapPixel(baseMetallic, MetallicPaintMath.TapeBaseSmoothness);
			StripeMetal = MetallicPaintMath.EncodeMapPixel(stripeMetallic, MetallicPaintMath.TapeBaseSmoothness);
		}

		private static Color32 Opaque(Color c) {
			Color32 c32 = c;
			c32.a = 255;
			return c32;
		}
	}

	private static void BuildPatternPixels(
		TapeStyle style,
		int variant,
		bool isGlow,
		bool buildMetallicMap,
		Color baseColor,
		Color stripeColor,
		Color baseGlow,
		Color stripeGlow,
		bool baseMetallic,
		bool stripeMetallic,
		int size,
		out Color32[] albedoPixels,
		out Color32[] maskPixels,
		out Color32[] metallicPixels
	) {
		albedoPixels = new Color32[size * size];
		maskPixels = isGlow ? new Color32[size * size] : null;
		metallicPixels = buildMetallicMap ? new Color32[size * size] : null;
		PatternPalette palette = new(baseColor, stripeColor, baseGlow, stripeGlow, baseMetallic, stripeMetallic);

		int half = size / 2;
		int phase = (variant & 1) != 0 ? half : 0;
		bool invertDiag = (variant & 2) != 0;

		for (int y = 0; y < size; y++) {
			int row = y * size;
			int dy = Mathf.Abs(y - half);
			for (int x = 0; x < size; x++) {
				bool isStripe = IsStripePixel(style, x, y, dy, size, half, phase, invertDiag);
				WritePatternPixel(row + x, isStripe, palette, albedoPixels, maskPixels, metallicPixels);
			}
		}
	}

	private static void WritePatternPixel(
		int index,
		bool isStripe,
		in PatternPalette palette,
		Color32[] albedoPixels,
		Color32[] maskPixels,
		Color32[] metallicPixels
	) {
		albedoPixels[index] = isStripe ? palette.StripeColor : palette.BaseColor;
		if (maskPixels != null) {
			maskPixels[index] = isStripe ? palette.StripeGlow : palette.BaseGlow;
		}
		if (metallicPixels != null) {
			metallicPixels[index] = isStripe ? palette.StripeMetal : palette.BaseMetal;
		}
	}

	private static bool IsStripePixel(TapeStyle style, int x, int y, int dy, int size, int half, int phase, bool invertDiag) {
		if (style == TapeStyle.Chevron) {
			return ((x - dy + size * 2) % size) < half;
		}
		int diag = invertDiag ? (x - y + size * 2) : (x + y);
		return ((diag + phase) % size) < half;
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

	private static Texture2D CreateRepeatingMetallicTexture(string name, int size, Color32[] pixels) {
		Texture2D tex = MetallicPaintHelper.CreateLinearMetallicMap(
			size,
			size,
			name,
			mipChain: true,
			wrapMode: TextureWrapMode.Repeat,
			filterMode: FilterMode.Trilinear,
			anisoLevel: 4
		);
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return tex;
	}
}
