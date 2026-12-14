// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Signs;
using Signage.Utilities;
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
	private static Color32[] _baseAtlasPixels;
	private static int _baseAtlasWidth;
	private static int _baseAtlasHeight;
	private static Texture2D _ledEmissionMask;

	private static readonly Dictionary<(int colorIndex, BatteryLedState led), Material> CachedMaterials = new();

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
		Texture baseTex = _baseCasingMaterial != null ? _baseCasingMaterial.mainTexture : null;
		foreach (Material mat in CachedMaterials.Values) {
			if (mat == null) continue;
			if (mat.mainTexture != null && mat.mainTexture != baseTex) {
				Object.Destroy(mat.mainTexture);
			}
			Object.Destroy(mat);
		}
		CachedMaterials.Clear();

		if (_ledEmissionMask != null) {
			Object.Destroy(_ledEmissionMask);
			_ledEmissionMask = null;
		}
		_baseCasingMaterial = null;
		_baseAtlasPixels = null;
		_baseAtlasWidth = 0;
		_baseAtlasHeight = 0;
	}

	/// <summary>Returns whether <paramref name="mat"/> uses Stationeers' 2:1 sign casing colour atlas.</summary>
	internal static bool IsCasingAtlasMaterial(Material mat) {
		if (mat == null) return false;
		if (mat.mainTexture != null) {
			string texName = mat.mainTexture.name ?? string.Empty;
			if (texName.IndexOf("colour", StringComparison.OrdinalIgnoreCase) >= 0
				|| texName.IndexOf("color", StringComparison.OrdinalIgnoreCase) >= 0) {
				return true;
			}
			if (mat.mainTexture.width == mat.mainTexture.height * 2) {
				return true;
			}
		}
		return mat.name != null && (
			mat.name.IndexOf("colour", StringComparison.OrdinalIgnoreCase) >= 0
			|| mat.name.IndexOf("color", StringComparison.OrdinalIgnoreCase) >= 0
			|| mat.name.IndexOf("casing", StringComparison.OrdinalIgnoreCase) >= 0
			|| mat.name.IndexOf("frame", StringComparison.OrdinalIgnoreCase) >= 0
		);
	}

	/// <summary>
	/// Applies the cached painted casing &amp; battery LED material to a sign's custom bundle model.
	/// </summary>
	public static void ApplyCasingMaterial(SignController sign) {
		if (sign == null || !sign.UsesCustomAtlas || _baseCasingMaterial == null) {
			return;
		}

		Transform bundleRoot = sign.transform.Find(SignageAssetBundle.BundleRootName);
		if (bundleRoot == null) return;

		int colorIndex = TextureUtility.GetCustomColorIndex(sign.Owner);
		BatteryLedState ledState = sign.BacklitPower.ComputeLedState(sign.Owner, sign.IsBacklit);
		Material targetMat = GetOrCreateCasingMaterial(colorIndex, ledState);
		if (targetMat == null) return;

		MeshRenderer frontMr = sign.FrontFaceRenderer;
		int frontSlot = sign.FrontMaterialIndex;
		MeshRenderer backMr = sign.BackFaceRenderer;
		int backSlot = sign.BackMaterialIndex;

		foreach (MeshRenderer mr in bundleRoot.GetComponentsInChildren<MeshRenderer>(true)) {
			if (mr == null) continue;
			Material[] mats = mr.sharedMaterials;
			if (mats == null || mats.Length == 0) continue;

			bool changed = false;
			for (int i = 0; i < mats.Length; i++) {
				if ((mr == frontMr && i == frontSlot) || (mr == backMr && i == backSlot)) {
					continue;
				}
				if (IsKnownCasingMaterial(mats[i]) && mats[i] != targetMat) {
					mats[i] = targetMat;
					changed = true;
				}
			}

			if (changed) {
				mr.sharedMaterials = mats;
				if (sign.Owner?.Renderers != null) {
					foreach (ThingRenderer tr in sign.Owner.Renderers) {
						if (tr != null && tr.IsCurrentRenderer(mr)) {
							tr.sharedMaterials = mats;
							tr.RenderStateChanged();
							break;
						}
					}
				}
			}
		}
	}

	private static Material GetOrCreateCasingMaterial(int colorIndex, BatteryLedState ledState) {
		var key = (colorIndex, ledState);
		if (CachedMaterials.TryGetValue(key, out Material cached) && cached != null) {
			return cached;
		}

		if (!EnsureBaseAtlasPixels()) {
			return _baseCasingMaterial;
		}

		Color32 outerCasingColor = new(33, 34, 33, 255);
		if (colorIndex >= 0 && GameManager.IsValidColor(colorIndex)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(colorIndex);
			if (swatch != null) {
				outerCasingColor = swatch.Color;
				outerCasingColor.a = 255;
			}
		}

		Color32 ledColor = ledState switch {
			BatteryLedState.UnpoweredInset => UnpoweredInsetColor,
			BatteryLedState.Off            => LedOffColor,
			BatteryLedState.Red            => LedRedColor,
			BatteryLedState.Yellow         => LedYellowColor,
			BatteryLedState.Green          => LedGreenColor,
			BatteryLedState.Blue           => LedBlueColor,
			_                              => UnpoweredInsetColor
		};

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
			filterMode = FilterMode.Bilinear
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

		Material mat = new Material(_baseCasingMaterial) {
			name = $"SignageCasing_c{colorIndex}_{ledState}",
			mainTexture = tex
		};
		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard != null && (mat.shader == null || mat.shader.name == "Standard")) {
			mat.shader = playerStandard;
		}

		bool emitLed = ledState is BatteryLedState.Red or BatteryLedState.Yellow or BatteryLedState.Green or BatteryLedState.Blue;
		if (emitLed) {
			Texture2D mask = GetOrCreateLedEmissionMask(w, h);
			Color c = ledColor;
			float boost = ledState == BatteryLedState.Blue ? 1.8f : 1.35f;
			TextureUtility.SetEmission(mat, c * boost, mask, emissiveIsBlack: true);
		} else {
			TextureUtility.ClearEmission(mat);
		}

		CachedMaterials[key] = mat;
		return mat;
	}

	private static Texture2D GetOrCreateLedEmissionMask(int w, int h) {
		if (_ledEmissionMask != null) return _ledEmissionMask;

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
			filterMode = FilterMode.Point
		};
		_ledEmissionMask.SetPixels32(pixels);
		_ledEmissionMask.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return _ledEmissionMask;
	}

	private static bool EnsureBaseAtlasPixels() {
		if (_baseAtlasPixels != null) return true;

		Texture srcTex = _baseCasingMaterial?.mainTexture;
		if (srcTex == null) return false;

		if (srcTex is Texture2D tex2D && tex2D.isReadable) {
			_baseAtlasWidth = tex2D.width;
			_baseAtlasHeight = tex2D.height;
			_baseAtlasPixels = tex2D.GetPixels32();
			return true;
		}

		Texture2D readable = TextureUtility.CopyToReadable(srcTex);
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

	private static bool IsKnownCasingMaterial(Material mat) {
		if (mat == null) return false;
		if (mat == _baseCasingMaterial) return true;
		foreach (Material cached in CachedMaterials.Values) {
			if (mat == cached) return true;
		}
		return IsCasingAtlasMaterial(mat);
	}
}
