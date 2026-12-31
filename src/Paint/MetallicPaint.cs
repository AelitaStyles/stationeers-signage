// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Paint;

/// <summary>
/// Runtime Stationeers swatch metallic detection and Unity <c>Standard</c>/<c>StandardInstanced</c>
/// material helpers using strictly shader keyword combinations compiled into Stationeers' player build.
/// </summary>
internal static class MetallicPaintHelper {
	private static readonly int ModeId = Shader.PropertyToID("_Mode");
	private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
	private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
	private static readonly int GlossMapScaleId = Shader.PropertyToID("_GlossMapScale");
	private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
	private static readonly int GlossyReflectionsId = Shader.PropertyToID("_GlossyReflections");
	private static readonly int SpecularHighlightsId = Shader.PropertyToID("_SpecularHighlights");

	/// <summary>
	/// Returns <c>true</c> when <paramref name="swatchIndex"/> refers to a metallic paint swatch
	/// (e.g. Metallic Paints DLC) and is not overridden by photoluminescent phosphor paint.
	/// </summary>
	internal static bool IsMetallicSwatch(int swatchIndex, PhosphorColorId phosphor = PhosphorColorId.None) {
		if (phosphor != PhosphorColorId.None || swatchIndex < 0 || !GameManager.IsValidColor(swatchIndex)) {
			return false;
		}
		return IsMetallicSwatch(GameManager.GetColorSwatch(swatchIndex));
	}

	/// <summary>Returns <c>true</c> when <paramref name="swatch"/> is a metallic spray-paint swatch.</summary>
	internal static bool IsMetallicSwatch(ColorSwatch swatch) {
		if (swatch == null) return false;
		if (swatch.PaintOnly) return true;

		Material normal = swatch.Normal;
		if (normal == null) return false;
		if (normal.HasProperty(MetallicGlossMapId) && normal.GetTexture(MetallicGlossMapId) != null) {
			return true;
		}
		return normal.HasProperty(MetallicId) && normal.GetFloat(MetallicId) > 0.1f;
	}

	/// <summary>
	/// Resets <paramref name="mat"/> to a standard matte/satin finish with no <c>_MetallicGlossMap</c>.
	/// </summary>
	internal static void ApplyMatteFinish(Material mat, float baseSmoothness, float baseMetallic = 0f) {
		if (mat == null) return;
		if (mat.HasProperty(MetallicGlossMapId)) mat.SetTexture(MetallicGlossMapId, null);
		mat.DisableKeyword("_METALLICGLOSSMAP");
		RestoreStandardShaderIfSwitched(mat);
		if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, baseMetallic);
		if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, baseSmoothness);
		if (mat.HasProperty(GlossMapScaleId)) mat.SetFloat(GlossMapScaleId, baseSmoothness);
	}

	/// <summary>
	/// Configures <paramref name="mat"/> for a uniform metallic finish using scalar PBR properties.
	/// </summary>
	internal static void ApplyUniformMetallicFinish(Material mat) {
		if (mat == null) return;
		if (mat.HasProperty(MetallicGlossMapId)) mat.SetTexture(MetallicGlossMapId, null);
		mat.DisableKeyword("_METALLICGLOSSMAP");
		RestoreStandardShaderIfSwitched(mat);
		if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, MetallicPaintMath.MetallicValue);
		if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, MetallicPaintMath.MetallicSmoothness);
		if (mat.HasProperty(GlossMapScaleId)) mat.SetFloat(GlossMapScaleId, 1f);
		EnableMetallicReflections(mat);
	}

	/// <summary>
	/// Binds a linear per-pixel <c>_MetallicGlossMap</c> onto <paramref name="mat"/> using a shader
	/// keyword combination guaranteed to exist in Stationeers' player build:
	/// opaque materials use <c>StandardInstanced</c> with <c>_EMISSION + _METALLICGLOSSMAP</c>
	/// (matching vanilla <c>Color*Metallic</c>); cutout decals stay on <c>Standard</c> with
	/// <c>_ALPHATEST_ON + _EMISSION + _METALLICGLOSSMAP</c>.
	/// </summary>
	internal static void ApplyMappedMetallicFinish(Material mat, Texture2D metallicGlossMap, float fallbackSmoothness = MetallicPaintMath.SignFaceBaseSmoothness) {
		if (mat == null || metallicGlossMap == null) return;

		if (IsOpaqueStandardMaterial(mat)) {
			Shader instanced = ResolveStandardInstancedShader();
			if (instanced != null && mat.shader != instanced) {
				RebindShaderPreservingTexture(mat, instanced);
			}
		}

		mat.enableInstancing = true;
		if (mat.HasProperty(MetallicGlossMapId)) mat.SetTexture(MetallicGlossMapId, metallicGlossMap);
		mat.EnableKeyword("_METALLICGLOSSMAP");
		EnsureEmissionKeywordEnabled(mat);

		// Keep scalar _Metallic = 0 matching vanilla Color*Metallic; _MetallicGlossMap.r supplies metallic
		// and _MetallicGlossMap.a * _GlossMapScale supplies smoothness.
		if (mat.HasProperty(GlossMapScaleId)) mat.SetFloat(GlossMapScaleId, 1f);
		if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);
		if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, fallbackSmoothness);
		EnableMetallicReflections(mat);
	}

	/// <summary>
	/// Clears emission output on <paramref name="mat"/> while preserving the <c>_EMISSION</c> keyword
	/// whenever <c>_METALLICGLOSSMAP</c> is active so the compiled metallic shader variant stays selected.
	/// </summary>
	internal static void ClearEmission(Material mat) {
		if (mat == null) return;
		if (mat.HasProperty(PrefabTextureHelper.EmissionColorId)) {
			mat.SetColor(PrefabTextureHelper.EmissionColorId, Color.black);
		}
		if (mat.HasProperty(PrefabTextureHelper.EmissionMapId)) {
			mat.SetTexture(PrefabTextureHelper.EmissionMapId, null);
		}
		mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
		if (!mat.IsKeywordEnabled("_METALLICGLOSSMAP")) {
			mat.DisableKeyword("_EMISSION");
		}
	}

	/// <summary>Creates a linear RGBA32 texture suitable for Unity's <c>_MetallicGlossMap</c> slot.</summary>
	internal static Texture2D CreateLinearMetallicMap(
		int width,
		int height,
		string name,
		bool mipChain = true,
		TextureWrapMode wrapMode = TextureWrapMode.Clamp,
		FilterMode filterMode = FilterMode.Trilinear,
		int anisoLevel = 4
	) => new(width, height, TextureFormat.RGBA32, mipChain: mipChain, linear: true) {
		name = name,
		wrapMode = wrapMode,
		filterMode = filterMode,
		anisoLevel = anisoLevel,
		hideFlags = HideFlags.HideAndDontSave
	};

	/// <summary>Reads <paramref name="mat"/>'s scalar <c>_Metallic</c> and <c>_Glossiness</c> properties with fallbacks.</summary>
	internal static void ReadBasePbr(Material mat, float defaultMetallic, float defaultSmoothness, out float metallic, out float smoothness) {
		metallic = mat != null && mat.HasProperty(MetallicId) ? mat.GetFloat(MetallicId) : defaultMetallic;
		smoothness = mat != null && mat.HasProperty(GlossinessId) ? mat.GetFloat(GlossinessId) : defaultSmoothness;
	}

	private static bool IsOpaqueStandardMaterial(Material mat) {
		if (mat.IsKeywordEnabled("_ALPHATEST_ON")
			|| mat.IsKeywordEnabled("_ALPHABLEND_ON")
			|| mat.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON")) {
			return false;
		}
		return !mat.HasProperty(ModeId) || mat.GetFloat(ModeId) < 0.5f;
	}

	private static Shader ResolveStandardInstancedShader() {
		Shader shader = PrefabMaterialHelper.ResolveStationeersShader();
		if (shader != null && shader.name == "StandardInstanced") {
			return shader;
		}
		Shader found = Shader.Find("StandardInstanced");
		return found != null ? found : shader;
	}

	private static void RestoreStandardShaderIfSwitched(Material mat) {
		if (mat.shader == null || mat.shader.name != "StandardInstanced") {
			return;
		}
		Shader standard = Shader.Find("Standard");
		if (standard != null) {
			RebindShaderPreservingTexture(mat, standard);
		}
	}

	private static void RebindShaderPreservingTexture(Material mat, Shader targetShader) {
		Texture mainTex = mat.mainTexture;
		Vector2 scale = mat.mainTextureScale;
		Vector2 offset = mat.mainTextureOffset;
		Color color = mat.color;
		mat.shader = targetShader;
		mat.mainTexture = mainTex;
		mat.mainTextureScale = scale;
		mat.mainTextureOffset = offset;
		mat.color = color;
	}

	private static void EnsureEmissionKeywordEnabled(Material mat) {
		if (mat.IsKeywordEnabled("_EMISSION")) return;
		if (mat.HasProperty(PrefabTextureHelper.EmissionColorId)) {
			mat.SetColor(PrefabTextureHelper.EmissionColorId, Color.black);
		}
		if (mat.HasProperty(PrefabTextureHelper.EmissionMapId)) {
			mat.SetTexture(PrefabTextureHelper.EmissionMapId, null);
		}
		mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
		mat.EnableKeyword("_EMISSION");
	}

	private static void EnableMetallicReflections(Material mat) {
		if (mat.HasProperty(GlossyReflectionsId)) mat.SetFloat(GlossyReflectionsId, 1f);
		if (mat.HasProperty(SpecularHighlightsId)) mat.SetFloat(SpecularHighlightsId, 1f);
		mat.DisableKeyword("_GLOSSYREFLECTIONS_OFF");
		mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
	}
}
