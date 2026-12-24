// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Creates and caches the gunmetal casing material and strip-label preview material/texture
/// used by the <c>ItemTankLabel</c> kit and <c>StructureTankLabel</c> prefab.
/// </summary>
internal static class TankLabelMaterials {
	private static Material _casingMaterial;
	private static Material _kitLabelMaterial;
	private static Texture2D _kitPreviewTexture;

	/// <summary>
	/// Destroys cached Tank Label materials and preview texture on <see cref="Prefab.Clear"/>.
	/// </summary>
	public static void Reset() {
		DestroyAndClear(ref _casingMaterial);
		DestroyAndClear(ref _kitLabelMaterial);
		DestroyAndClear(ref _kitPreviewTexture);
	}

	/// <summary>
	/// Builds the two-slot material array (casing + preview label) from the vanilla sign's label material.
	/// </summary>
	public static Material[] BuildMaterials(Sign baseSign1x1) {
		Material[] sourceMats = baseSign1x1.MeshRenderer != null ? baseSign1x1.MeshRenderer.sharedMaterials : null;
		if (sourceMats == null || sourceMats.Length == 0) {
			SignagePlugin.Log?.LogWarning("StructureSign1x1 has no materials; skipping Tank Label registration.");
			return Array.Empty<Material>();
		}

		int labelIdx = baseSign1x1.materialLabelIndex >= 0 && baseSign1x1.materialLabelIndex < sourceMats.Length
			? baseSign1x1.materialLabelIndex
			: 0;

		Shader foundStd = Shader.Find("Standard");
		Shader std = foundStd != null ? foundStd : sourceMats[labelIdx].shader;
		_casingMaterial = new Material(std) {
			name = "TankLabelCasingMat",
			color = new Color(0.24f, 0.26f, 0.29f, 1f),
			hideFlags = HideFlags.HideAndDontSave
		};
		_casingMaterial.SetFloat("_Metallic", 0.55f);
		_casingMaterial.SetFloat("_Glossiness", 0.45f);

		_kitLabelMaterial = new Material(sourceMats[labelIdx]) {
			name = "TankLabelPreviewMat",
			color = Color.white,
			hideFlags = HideFlags.HideAndDontSave
		};
		if (!GameManager.IsBatchMode) {
			_kitPreviewTexture = BuildKitPreviewTexture();
			_kitLabelMaterial.mainTexture = _kitPreviewTexture;
		}

		return new[] { _casingMaterial, _kitLabelMaterial };
	}

	private static void DestroyAndClear<T>(ref T asset) where T : Object {
		if (asset != null) {
			Object.Destroy(asset);
			asset = null;
		}
	}

	/// <summary>
	/// Renders a clean light-slate strip-label preview texture with an industrial orange header band
	/// for the held <c>ItemTankLabel</c> kit and its Stationpedia/inventory thumbnail.
	/// </summary>
	private static Texture2D BuildKitPreviewTexture() {
		const int w = 256;
		const int h = 104;
		Texture2D tex = new(w, h, TextureFormat.RGBA32, mipChain: false) {
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear,
			hideFlags = HideFlags.HideAndDontSave
		};

		Color32 bg = new(226, 230, 235, 255);
		Color32 stripe = new(235, 118, 28, 255);
		Color32 bar = new(34, 38, 44, 255);
		Color32[] px = new Color32[w * h];

		for (int y = 0; y < h; y++) {
			for (int x = 0; x < w; x++) {
				px[y * w + x] = SamplePreviewPixel(x, y, w, h, bg, stripe, bar);
			}
		}

		tex.SetPixels32(px);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return tex;
	}

	private static Color32 SamplePreviewPixel(int x, int y, int w, int h, Color32 bg, Color32 stripe, Color32 bar) {
		if (y < 10 || y >= h - 10) return stripe;
		if (IsRect(x, y, 26, 76, 28, h - 28)) return bar;
		if (IsRect(x, y, 96, w - 26, 54, 70)) return bar;
		if (IsRect(x, y, 96, w - 64, 32, 44)) return bar;
		return bg;
	}

	private static bool IsRect(int x, int y, int x0, int x1, int y0, int y1) =>
		x >= x0 && x < x1 && y >= y0 && y < y1;
}
