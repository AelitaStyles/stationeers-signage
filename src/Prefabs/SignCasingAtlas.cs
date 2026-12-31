// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Signs;
using Stationeers.PrefabKit;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Generates and caches recoloured sign casing atlas materials (colours.png) for spray-painted
/// Flag and Backlit signs, including the live backup-battery status LED strip and its emission mask.
/// </summary>
public static class SignCasingAtlas {
	private static readonly Color32 UnpoweredInsetColor = new(195, 199, 200, 255);
	private static readonly Color32 LedOffColor         = new(26,  29,  34,  255);
	private static readonly Color32 LedRedColor         = new(255, 38,  38,  255);
	private static readonly Color32 LedYellowColor      = new(255, 224, 26,  255);
	private static readonly Color32 LedGreenColor       = new(30,  230, 59,  255);
	private static readonly Color32 LedBlueColor        = new(20,  64,  255, 255);

	private static Material _baseCasingMaterial;

	private static readonly MaterialVariantCache<(int colorIndex, BatteryLedState led)> CachedMaterials = new();

	/// <summary>Caches the shared vanilla sign casing material as the base template for recolouring.</summary>
	internal static void RegisterBaseMaterial(Material mat) {
		if (_baseCasingMaterial == null && mat != null) {
			_baseCasingMaterial = mat;
		}
	}

	/// <summary>
	/// Destroys cached casing materials, recoloured textures, and LED emission mask on <see cref="Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() {
		CachedMaterials.Clear();
		SignCasingTextureBuilder.Reset();
		_baseCasingMaterial = null;
	}

	/// <summary>Returns whether <paramref name="mat"/> uses Stationeers' 2:1 sign casing colour atlas.</summary>
	internal static bool IsCasingAtlasMaterial(Material mat) {
		if (mat == null) return false;
		if (IsCasingAtlasTexture(mat.mainTexture)) return true;
		return ContainsAnyToken(mat.name, "colour", "color", "casing", "frame");
	}

	private static bool IsCasingAtlasTexture(Texture tex) {
		if (tex == null) return false;
		if (ContainsAnyToken(tex.name, "colour", "color")) return true;
		return tex.width == tex.height * 2;
	}

	private static bool ContainsAnyToken(string text, params string[] tokens) {
		if (string.IsNullOrEmpty(text)) return false;
		return tokens.Any(t => text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
	}

	/// <summary>
	/// Applies the cached painted casing &amp; battery LED material to a sign's custom embedded model.
	/// </summary>
	public static void ApplyCasingMaterial(SignController sign) {
		if (GameManager.IsBatchMode || sign == null || !sign.UsesCustomAtlas || _baseCasingMaterial == null) {
			return;
		}

		Transform modelRoot = sign.transform.Find(SignageAssets.ModelRootName);
		if (modelRoot == null) return;

		int colorIndex = SignRuntime.ResolveFrameColorIndex(sign);
		BatteryLedState ledState = sign.BacklitPower.ComputeLedState(sign.Owner, sign.IsBacklit);
		Material targetMat = GetOrCreateCasingMaterial(colorIndex, ledState);
		if (targetMat == null) return;

		foreach (MeshRenderer mr in modelRoot.GetComponentsInChildren<MeshRenderer>(true)) {
			ApplyCasingToRenderer(sign, mr, targetMat);
		}
	}

	private static void ApplyCasingToRenderer(SignController sign, MeshRenderer mr, Material targetMat) {
		if (mr == null) return;
		Material[] mats = mr.sharedMaterials;
		if (mats == null || mats.Length == 0) return;

		if (!ReplaceCasingSlots(sign, mr, mats, targetMat)) return;

		PrefabRegistryHelper.ApplySharedMaterials(sign.Owner, mr, mats, notifyRenderStateChanged: true);
	}

	private static bool ReplaceCasingSlots(SignController sign, MeshRenderer mr, Material[] mats, Material targetMat) {
		bool changed = false;
		for (int i = 0; i < mats.Length; i++) {
			bool isFaceSlot = (mr == sign.FrontFaceRenderer && i == sign.FrontMaterialIndex)
				|| (mr == sign.BackFaceRenderer && i == sign.BackMaterialIndex);
			if (isFaceSlot) continue;

			if (IsKnownCasingMaterial(mats[i]) && mats[i] != targetMat) {
				mats[i] = targetMat;
				changed = true;
			}
		}
		return changed;
	}

	private static Material GetOrCreateCasingMaterial(int colorIndex, BatteryLedState ledState) {
		if (!SignCasingTextureBuilder.EnsureBaseAtlasPixels(_baseCasingMaterial)) {
			return _baseCasingMaterial;
		}

		return CachedMaterials.GetOrCreateWithTexture(
			_baseCasingMaterial,
			(colorIndex, ledState),
			$"SignageCasing_c{colorIndex}_{ledState}",
			mat => ConfigureCasingMaterialInstance(mat, colorIndex, ledState)
		);
	}

	private static Color32 ResolveOuterCasingColor(int colorIndex) {
		Color32 outerCasingColor = new(33, 34, 33, 255);
		if (colorIndex >= 0 && GameManager.IsValidColor(colorIndex)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(colorIndex);
			if (swatch != null) {
				outerCasingColor = swatch.Color;
				outerCasingColor.a = 255;
			}
		}
		return outerCasingColor;
	}

	private static Color32 ResolveLedColor(BatteryLedState ledState) => ledState switch {
		BatteryLedState.UnpoweredInset => UnpoweredInsetColor,
		BatteryLedState.Off            => LedOffColor,
		BatteryLedState.Red            => LedRedColor,
		BatteryLedState.Yellow         => LedYellowColor,
		BatteryLedState.Green          => LedGreenColor,
		BatteryLedState.Blue           => LedBlueColor,
		_                              => UnpoweredInsetColor
	};

	private static Texture2D ConfigureCasingMaterialInstance(Material mat, int colorIndex, BatteryLedState ledState) {
		Color32 outerCasingColor = ResolveOuterCasingColor(colorIndex);
		Color32 ledColor = ResolveLedColor(ledState);
		Texture2D tex = SignCasingTextureBuilder.BuildAtlasTexture(colorIndex, ledState, outerCasingColor, ledColor);
		mat.mainTexture = tex;
		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard != null && (mat.shader == null || mat.shader.name == "Standard")) {
			mat.shader = playerStandard;
		}
		mat.enableInstancing = true;

		SignCasingTextureBuilder.ApplyMetallicFinish(mat, _baseCasingMaterial, colorIndex);

		bool emitLed = ledState is BatteryLedState.Red or BatteryLedState.Yellow or BatteryLedState.Green or BatteryLedState.Blue;
		if (emitLed) {
			Texture2D mask = SignCasingTextureBuilder.GetOrCreateLedEmissionMask();
			Color c = ledColor;
			float boost = ledState == BatteryLedState.Blue ? 1.8f : 1.35f;
			PrefabTextureHelper.SetEmission(mat, c * boost, mask, emissiveIsBlack: true);
		} else {
			MetallicPaintHelper.ClearEmission(mat);
		}
		return tex;
	}

	private static bool IsKnownCasingMaterial(Material mat) {
		if (mat == null) return false;
		if (mat == _baseCasingMaterial || CachedMaterials.ContainsMaterial(mat)) {
			return true;
		}
		return IsCasingAtlasMaterial(mat);
	}
}

/// <summary>
/// Generates recoloured casing atlas textures and the shared LED emission mask for <see cref="SignCasingAtlas"/>.
/// </summary>
internal static class SignCasingTextureBuilder {
	private static Color32[] _baseAtlasPixels;
	private static int _baseAtlasWidth;
	private static int _baseAtlasHeight;
	private static Texture2D _ledEmissionMask;
	private static Texture2D _outerCasingMetallicMap;

	/// <summary>Destroys the cached LED emission mask, metallic map, and copied base atlas pixels.</summary>
	internal static void Reset() {
		if (_ledEmissionMask != null) {
			Object.Destroy(_ledEmissionMask);
			_ledEmissionMask = null;
		}
		if (_outerCasingMetallicMap != null) {
			Object.Destroy(_outerCasingMetallicMap);
			_outerCasingMetallicMap = null;
		}
		_baseAtlasPixels = null;
		_baseAtlasWidth = 0;
		_baseAtlasHeight = 0;
	}

	/// <summary>Captures a readable pixel copy of the shared casing colour atlas if not already loaded.</summary>
	internal static bool EnsureBaseAtlasPixels(Material baseCasingMaterial) {
		if (_baseAtlasPixels != null) return true;

		Texture srcTex = baseCasingMaterial != null ? baseCasingMaterial.mainTexture : null;
		if (srcTex == null) return false;

		if (srcTex is Texture2D tex2D && tex2D.isReadable) {
			_baseAtlasWidth = tex2D.width;
			_baseAtlasHeight = tex2D.height;
			_baseAtlasPixels = tex2D.GetPixels32();
			return true;
		}

		Texture2D readable = PrefabTextureHelper.CopyToReadable(srcTex);
		if (readable == null) return false;
		try {
			_baseAtlasWidth = readable.width;
			_baseAtlasHeight = readable.height;
			_baseAtlasPixels = readable.GetPixels32();
			return true;
		} finally {
			Object.DestroyImmediate(readable);
		}
	}

	/// <summary>Builds a recoloured casing atlas texture with the requested outer paint and battery LED swatch.</summary>
	internal static Texture2D BuildAtlasTexture(
		int colorIndex,
		BatteryLedState ledState,
		Color32 outerCasingColor,
		Color32 ledColor
	) {
		int w = _baseAtlasWidth;
		int h = _baseAtlasHeight;
		Color32[] pixels = new Color32[_baseAtlasPixels.Length];
		Array.Copy(_baseAtlasPixels, pixels, pixels.Length);

		// Unity Texture2D pixels are bottom-up: top half of colours.png is Unity y = h/2..h-1
		int yStart = h / 2;
		int xOuterMin = w / 4;
		int xOuterMax = w / 2;
		int xLedMin = (w * 3) / 4;

		for (int y = yStart; y < h; y++) {
			int row = y * w;
			for (int x = xOuterMin; x < xOuterMax; x++) {
				pixels[row + x] = outerCasingColor;
			}
			for (int x = xLedMin; x < w; x++) {
				pixels[row + x] = ledColor;
			}
		}

		Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignageAtlas_c{colorIndex}_{ledState}",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return tex;
	}

	/// <summary>Returns the cached binary emission mask isolating the battery LED region of the casing atlas.</summary>
	internal static Texture2D GetOrCreateLedEmissionMask() {
		if (_ledEmissionMask != null) return _ledEmissionMask;

		int w = _baseAtlasWidth;
		int h = _baseAtlasHeight;
		Color32[] pixels = new Color32[w * h];
		Color32 black = new(0, 0, 0, 255);
		Color32 white = new(255, 255, 255, 255);
		for (int i = 0; i < pixels.Length; i++) pixels[i] = black;

		int yStart = h / 2;
		int xLedMin = (w * 3) / 4;
		for (int y = yStart; y < h; y++) {
			int row = y * w;
			for (int x = xLedMin; x < w; x++) {
				pixels[row + x] = white;
			}
		}

		_ledEmissionMask = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false) {
			name = "SignageLedEmissionMask",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Point,
			hideFlags = HideFlags.HideAndDontSave
		};
		_ledEmissionMask.SetPixels32(pixels);
		_ledEmissionMask.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return _ledEmissionMask;
	}

	/// <summary>Applies metallic or matte outer-casing PBR finish onto <paramref name="mat"/>.</summary>
	internal static void ApplyMetallicFinish(Material mat, Material baseCasingMaterial, int colorIndex) {
		MetallicPaintHelper.ReadBasePbr(baseCasingMaterial, defaultMetallic: 0f, defaultSmoothness: 0.30f, out float baseMetallic, out float baseSmoothness);
		if (MetallicPaintHelper.IsMetallicSwatch(colorIndex)) {
			Texture2D metallicMap = GetOrCreateOuterCasingMetallicMap(baseMetallic, baseSmoothness);
			if (metallicMap != null) {
				MetallicPaintHelper.ApplyMappedMetallicFinish(mat, metallicMap, baseSmoothness);
				return;
			}
		}
		MetallicPaintHelper.ApplyMatteFinish(mat, baseSmoothness, baseMetallic);
	}

	/// <summary>
	/// Returns the cached linear <c>_MetallicGlossMap</c> applying metallic finish strictly to the painted
	/// outer casing region of the atlas while preserving base chassis and LED material properties.
	/// </summary>
	internal static Texture2D GetOrCreateOuterCasingMetallicMap(float baseMetallic, float baseSmoothness) {
		if (_outerCasingMetallicMap != null) return _outerCasingMetallicMap;
		if (_baseAtlasWidth <= 0 || _baseAtlasHeight <= 0) return null;

		int w = _baseAtlasWidth;
		int h = _baseAtlasHeight;
		Color32[] pixels = new Color32[w * h];
		Color32 basePixel = MetallicPaintMath.EncodeMapPixel(isMetallic: false, baseSmoothness, baseMetallic);
		Color32 metalPixel = MetallicPaintMath.EncodeMapPixel(isMetallic: true, baseSmoothness, baseMetallic);
		for (int i = 0; i < pixels.Length; i++) pixels[i] = basePixel;

		int yStart = h / 2;
		int xOuterMin = w / 4;
		int xOuterMax = w / 2;
		for (int y = yStart; y < h; y++) {
			int row = y * w;
			for (int x = xOuterMin; x < xOuterMax; x++) {
				pixels[row + x] = metalPixel;
			}
		}

		_outerCasingMetallicMap = MetallicPaintHelper.CreateLinearMetallicMap(
			w,
			h,
			"SignageCasingMetallicMap",
			mipChain: false,
			wrapMode: TextureWrapMode.Clamp,
			filterMode: FilterMode.Point,
			anisoLevel: 1
		);
		_outerCasingMetallicMap.SetPixels32(pixels);
		_outerCasingMetallicMap.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return _outerCasingMetallicMap;
	}
}
