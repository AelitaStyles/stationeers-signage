// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using Assets.Scripts.Objects;
using Signage.Signs;
using Signage.Utilities;
using Stationeers.PrefabKit;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Binds custom Flag and Backlit sign 3D models from the embedded asset pack onto cloned Sign prefabs
/// and normalises sign label face materials onto the player-build Standard shader.
/// </summary>
public static class SignModelLoader {
	private static readonly ConcurrentDictionary<(Mesh Mesh, int Submesh), float> SubmeshAspectCache = new();

	private sealed class ModelScanResult {
		public MeshRenderer FrontMr;
		public MeshRenderer BackMr;
		public int FrontMatIdx;
		public int BackMatIdx;
		public bool FoundCasingAtlas;
	}

	/// <summary>
	/// Clears cached submesh aspect ratios on <see cref="Assets.Scripts.Objects.Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() => SubmeshAspectCache.Clear();

	/// <summary>
	/// Measures the physical UV aspect ratio (|dP/du| / |dP/dv|) of a readable label submesh,
	/// returning <paramref name="defaultAspect"/> if the mesh is unreadable or degenerate.
	/// </summary>
	internal static float MeasureSubmeshUvAspect(
		MeshRenderer renderer,
		int submeshIndex,
		float minAspect,
		float maxAspect,
		float defaultAspect
	) => PrefabRegistryHelper.MeasureSubmeshUvAspect(renderer, submeshIndex, minAspect, maxAspect, defaultAspect);

	/// <summary>
	/// Replaces the vanilla flat Sign mesh with the matching Flag or Backlit model from the embedded asset pack.
	/// </summary>
	public static bool TryApplyBundleModel(
		Sign sign,
		SignController controller,
		SignLayoutMode layout,
		SignMountMode mount,
		SignLightingMode lighting
	) {
		bool isWide = IsWideLayout(layout);
		bool isFlag = mount == SignMountMode.Flag;
		bool isBacklit = lighting == SignLightingMode.Backlit;

		GameObject prefabAsset = SignageAssets.LoadModel(ResolveModelCandidates(isFlag, isBacklit, isWide));
		if (prefabAsset == null) return false;

		DestroyVanillaSignMesh(sign);
		GameObject modelRoot = InstantiateBundleModel(sign, prefabAsset);
		MeshRenderer[] allRenderers = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
		ModelScanResult scan = ScanModelRenderers(modelRoot, allRenderers, isFlag);

		BindSignFaces(sign, controller, scan, isFlag, isWide);

		PrefabRegistryHelper.FitBoundsToModel(sign, modelRoot);
		controller.UsesCustomAtlas = scan.FoundCasingAtlas;
		MeshRenderer primaryVisualizer = allRenderers.Length > 0 ? allRenderers[0] : null;
		sign.Blueprint = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(sign, primaryVisualizer);
		PrefabRegistryHelper.RebuildThingRenderers(sign, allRenderers);

		SignCasingAtlas.ApplyCasingMaterial(controller);
		return true;
	}

	/// <summary>
	/// Normalises a sign label material onto the player-build Standard shader with uniform matte-satin
	/// properties so dynamic _EMISSION keywords are always available on imported model materials.
	/// </summary>
	internal static void NormalizeLabelMaterial(Material mat) => SignLabelMaterialHelper.NormalizeLabelMaterial(mat);

	private static bool IsWideLayout(SignLayoutMode layout) =>
		layout is SignLayoutMode.Text2x1
			or SignLayoutMode.IconArrow2x1
			or SignLayoutMode.Picture2x1
			or SignLayoutMode.Station2x1;

	private static string[] ResolveModelCandidates(bool isFlag, bool isBacklit, bool isWide) => (isFlag, isBacklit, isWide) switch {
		(false, true,  false) => new[] { "Backlit1x1", "BacklitSign1x1" },
		(false, true,  true)  => new[] { "Backlit1x2", "Backlit2x1", "BacklitSign1x2", "BacklitSign2x1" },
		(true,  false, false) => new[] { "FlagSign1x1", "Flag1x1" },
		(true,  false, true)  => new[] { "FlagSign1x2", "FlagSign2x1", "Flag1x2", "Flag2x1" },
		(true,  true,  false) => new[] { "BacklitFlagSign1x1", "BacklitFlag1x1" },
		(true,  true,  true)  => new[] { "BacklitFlagSign1x2", "BacklitFlagSign2x1", "BacklitFlag1x2", "BacklitFlag2x1" },
		_                     => Array.Empty<string>()
	};

	private static void DestroyVanillaSignMesh(Sign sign) {
		if (sign.MeshRenderer == null) return;
		MeshFilter oldMf = sign.MeshRenderer.GetComponent<MeshFilter>();
		Object.DestroyImmediate(sign.MeshRenderer);
		if (oldMf != null) Object.DestroyImmediate(oldMf);
	}

	private static GameObject InstantiateBundleModel(Sign sign, GameObject prefabAsset) {
		GameObject modelRoot = Object.Instantiate(prefabAsset, sign.transform, false);
		modelRoot.name = SignageAssets.ModelRootName;
		PrefabRegistryHelper.SetLayerRecursively(modelRoot, sign.gameObject.layer);
		return modelRoot;
	}

	private static ModelScanResult ScanModelRenderers(GameObject modelRoot, MeshRenderer[] allRenderers, bool isFlag) {
		ModelScanResult scan = new() {
			FrontMr = PrefabRegistryHelper.FindRendererByChildNames(modelRoot.transform, "FrontFace", "SignFront", "FrontLabel", "LabelFront", "FaceFront"),
			BackMr = PrefabRegistryHelper.FindRendererByChildNames(modelRoot.transform, "BackFace", "SignBack", "BackLabel", "LabelBack", "FaceBack")
		};
		Texture2D casingAtlasTex = SignageAssets.LoadTexture("colours");

		foreach (MeshRenderer mr in allRenderers) {
			ScanRendererMaterials(mr, isFlag, casingAtlasTex, scan);
		}
		return scan;
	}

	private static void ScanRendererMaterials(
		MeshRenderer mr,
		bool isFlag,
		Texture2D casingAtlasTex,
		ModelScanResult scan
	) {
		if (mr == null || mr.sharedMaterials == null) return;
		Material[] mats = mr.sharedMaterials;
		bool matsUpdated = false;

		for (int i = 0; i < mats.Length; i++) {
			if (mats[i] == null) continue;
			if (TryAssignLabelSlot(mr, i, mats[i], isFlag, scan)) continue;
			if (TryRegisterCasingSlot(mr, mats, i, casingAtlasTex, scan)) {
				matsUpdated = true;
			}
		}

		if (matsUpdated) {
			mr.sharedMaterials = mats;
		}
	}

	private static bool TryAssignLabelSlot(MeshRenderer mr, int slot, Material mat, bool isFlag, ModelScanResult scan) {
		if (!IsLabelSlotName(mat.name) && !IsLabelSlotName(mat.mainTexture != null ? mat.mainTexture.name : null)) {
			return false;
		}

		if (scan.FrontMr == null) {
			scan.FrontMr = mr;
			scan.FrontMatIdx = slot;
		} else if (isFlag && scan.BackMr == null && (mr != scan.FrontMr || slot != scan.FrontMatIdx)) {
			scan.BackMr = mr;
			scan.BackMatIdx = slot;
		}
		return true;
	}

	private static bool TryRegisterCasingSlot(
		MeshRenderer mr,
		Material[] mats,
		int slot,
		Texture2D casingAtlasTex,
		ModelScanResult scan
	) {
		if (mr == scan.FrontMr || mr == scan.BackMr || !SignCasingAtlas.IsCasingAtlasMaterial(mats[slot])) {
			return false;
		}

		bool updated = false;
		Material mat = mats[slot];
		if (casingAtlasTex != null && mat.mainTexture == null) {
			mat = new Material(mat) { name = mat.name, mainTexture = casingAtlasTex };
			mats[slot] = mat;
			updated = true;
		}
		SignCasingAtlas.RegisterBaseMaterial(mat);
		scan.FoundCasingAtlas = true;
		return updated;
	}

	private static void BindSignFaces(
		Sign sign,
		SignController controller,
		ModelScanResult scan,
		bool isFlag,
		bool isWide
	) {
		bool frontUvFixed = false;
		if (scan.FrontMr != null) {
			EnsureLabelMaterialSlot(scan.FrontMr, scan.FrontMatIdx);
			if (isFlag && SignFaceUvNormalizer.NormalizeLabelFaceUvs(scan.FrontMr, scan.FrontMatIdx, sign.transform, out bool frontMountOnLeft)) {
				frontUvFixed = true;
				controller.FlagFrontMountOnLeft = frontMountOnLeft;
			}
			sign.MeshRenderer = scan.FrontMr;
			sign.materialLabelIndex = scan.FrontMatIdx;
		}

		if (isFlag && scan.BackMr != null) {
			EnsureLabelMaterialSlot(scan.BackMr, scan.BackMatIdx);
			if (SignFaceUvNormalizer.NormalizeLabelFaceUvs(scan.BackMr, scan.BackMatIdx, sign.transform, out bool backMountOnLeft)) {
				controller.FlagBackMountOnLeft = backMountOnLeft;
			}
			controller.BackFaceRenderer = scan.BackMr;
			controller.BackMaterialIndex = scan.BackMatIdx;
		}

		// FlagSign1x1 / BacklitFlagSign1x1 imported meshes have UVs rotated 90 deg CCW;
		// if the mesh isn't CPU-readable, rotate the composited texture 90 deg CW instead.
		controller.RotateFaceTexture90CW = isFlag && !isWide && !frontUvFixed;
	}

	private static void EnsureLabelMaterialSlot(MeshRenderer mr, int slotIndex) =>
		SignLabelMaterialHelper.EnsureLabelMaterialSlot(mr, slotIndex);

	private static bool IsLabelSlotName(string name) {
		if (string.IsNullOrEmpty(name)) return false;
		return name.IndexOf("signmaterial", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("sign_sample", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("label", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("screen", StringComparison.OrdinalIgnoreCase) >= 0;
	}
}

/// <summary>Normalises sign label face materials onto the player-build Standard shader.</summary>
internal static class SignLabelMaterialHelper {
	internal static void NormalizeLabelMaterial(Material mat) {
		if (mat == null) return;

		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard != null && mat.shader != playerStandard) {
			Texture preservedMain = mat.mainTexture;
			mat.shader = playerStandard;
			mat.mainTexture = preservedMain;
		}

		mat.color = Color.white;
		Stationeers.PrefabKit.PrefabMaterialHelper.ConfigureMatteMaterial(mat, glossiness: 0.22f, metallic: 0f, clearMapsAndKeywords: true);
	}

	internal static void EnsureLabelMaterialSlot(MeshRenderer mr, int slotIndex) {
		Material[] mats = mr.sharedMaterials;
		if (mats == null || slotIndex < 0 || slotIndex >= mats.Length) return;

		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard == null) return;

		Material labelMat = new Material(playerStandard) { name = "SignageLabelFace" };
		NormalizeLabelMaterial(labelMat);
		labelMat.mainTexture = null;

		mats[slotIndex] = labelMat;
		mr.sharedMaterials = mats;
	}
}
