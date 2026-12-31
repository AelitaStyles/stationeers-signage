// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Tape;
using Stationeers.PrefabKit;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Binds the custom 3-material TapeRoll model from the embedded asset pack onto tape kit prefabs,
/// normalises circumference UVs, and updates live roll materials when painted.
/// </summary>
public static class TapeRollModelLoader {
	/// <summary>
	/// Replaces the placeholder kit mesh on tapeKit with the custom TapeRoll model from the embedded asset pack.
	/// </summary>
	public static bool TryApplyModel(MultiConstructor tapeKit, TapeStyle rollStyle) {
		if (tapeKit == null) return false;

		GameObject prefabAsset = SignageAssets.LoadModel("TapeRoll", "ItemTapeRoll", "DuctTapeRoll", "Tape");
		if (prefabAsset == null) return false;

		PrefabRegistryHelper.StripMeshComponents(tapeKit.gameObject);

		GameObject modelRoot = Object.Instantiate(prefabAsset, tapeKit.transform, false);
		modelRoot.name = SignageAssets.ModelRootName;
		PrefabRegistryHelper.SetLayerRecursively(modelRoot, tapeKit.gameObject.layer);

		Shader playerStandard = GameManager.IsBatchMode ? null : Shader.Find("Standard");
		Texture2D cardboardTex = GameManager.IsBatchMode ? null : SignageAssets.LoadTexture("Cardboard");
		bool isPatterned = rollStyle != TapeStyle.Solid;
		(Texture2D patternTex, _) = !GameManager.IsBatchMode && isPatterned
			? TapeStrip.GetOrCreatePatternTextures(rollStyle, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None)
			: (null, null);

		MeshRenderer[] allRenderers = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
		foreach (MeshRenderer mr in allRenderers) {
			TapeRollInitialMaterialBuilder.ConfigureRollRenderer(mr, playerStandard, cardboardTex, isPatterned, patternTex);
		}

		PrefabMaterialHelper.RebindBundleShaders(modelRoot, playerStandard);
		PrefabRegistryHelper.FitBoundsToModel(tapeKit, modelRoot);
		PrefabRegistryHelper.RebuildThingRenderers(tapeKit, allRenderers);
		return true;
	}

	/// <summary>
	/// Updates the live instanced materials on a painted or phosphor-sprayed TapeRoll GameObject.
	/// </summary>
	public static void ApplyRollMaterials(
		GameObject rollRoot,
		bool isPatterned,
		Color sideColor,
		Color sideGlowColor,
		PhosphorColorId p1,
		PhosphorColorId p2,
		Texture2D patternTex,
		Texture2D patternMask,
		HashSet<Material> ownedMaterials = null,
		bool sideMetallic = false,
		MetallicFinishMode patternMetallicMode = MetallicFinishMode.Matte,
		Texture2D patternMetallicMap = null
	) {
		if (GameManager.IsBatchMode || rollRoot == null) return;
		bool isGlow = p1 != PhosphorColorId.None || p2 != PhosphorColorId.None;
		HashSet<Material> activeNow = ownedMaterials != null ? new HashSet<Material>() : null;

		foreach (MeshRenderer mr in rollRoot.GetComponentsInChildren<MeshRenderer>(true)) {
			ApplyLiveMaterialsToRenderer(
				mr,
				isPatterned,
				isGlow,
				sideColor,
				sideGlowColor,
				p1,
				patternTex,
				patternMask,
				sideMetallic,
				patternMetallicMode,
				patternMetallicMap,
				activeNow
			);
		}

		SyncOwnedMaterials(ownedMaterials, activeNow);
	}

	private static void ApplyLiveMaterialsToRenderer(
		MeshRenderer mr,
		bool isPatterned,
		bool isGlow,
		Color sideColor,
		Color sideGlowColor,
		PhosphorColorId p1,
		Texture2D patternTex,
		Texture2D patternMask,
		bool sideMetallic,
		MetallicFinishMode patternMetallicMode,
		Texture2D patternMetallicMap,
		HashSet<Material> activeNow
	) {
		if (mr == null) return;
		Material[] mats = mr.materials;
		if (mats == null || mats.Length == 0) return;

		for (int i = 0; i < mats.Length; i++) {
			Material m = mats[i];
			if (m == null) continue;
			activeNow?.Add(m);

			ClassifySlot(m.name, mr.gameObject.name, out bool isCore, out bool isSurface);
			if (isCore) continue;

			ApplyLiveMaterialAppearance(
				m,
				isSurface,
				isPatterned,
				isGlow,
				sideColor,
				sideGlowColor,
				p1,
				patternTex,
				patternMask,
				sideMetallic,
				patternMetallicMode,
				patternMetallicMap
			);
		}
	}

	private static void ApplyLiveMaterialAppearance(
		Material m,
		bool isSurface,
		bool isPatterned,
		bool isGlow,
		Color sideColor,
		Color sideGlowColor,
		PhosphorColorId p1,
		Texture2D patternTex,
		Texture2D patternMask,
		bool sideMetallic,
		MetallicFinishMode patternMetallicMode,
		Texture2D patternMetallicMap
	) {
		if (isSurface && isPatterned && patternTex != null) {
			m.mainTexture = patternTex;
			m.color = Color.white;
			TapeMaterialCache.ApplyTapeMetallicFinish(m, patternMetallicMode, patternMetallicMap, 0.22f);
		} else {
			m.mainTexture = null;
			m.color = sideColor;
			TapeMaterialCache.ApplyTapeMetallicFinish(
				m,
				sideMetallic ? MetallicFinishMode.UniformMetallic : MetallicFinishMode.Matte,
				metallicMap: null,
				0.22f
			);
		}

		if (isGlow && isSurface && isPatterned && patternMask != null) {
			PrefabTextureHelper.SetEmission(m, Color.white * 0.26f, patternMask, emissiveIsBlack: true);
		} else if (p1 != PhosphorColorId.None) {
			PrefabTextureHelper.SetEmission(m, sideGlowColor * 0.24f, emissionMap: null, emissiveIsBlack: true);
		} else {
			TapeMaterialCache.ClearEmission(m);
		}
	}

	private static void SyncOwnedMaterials(HashSet<Material> ownedMaterials, HashSet<Material> activeNow) {
		if (ownedMaterials == null) return;
		foreach (Material old in ownedMaterials.Where(m => m != null && !activeNow.Contains(m))) {
			Object.Destroy(old);
		}
		ownedMaterials.Clear();
		ownedMaterials.UnionWith(activeNow);
	}

	/// <summary>Classifies a tape roll material slot as cardboard core, side wall, or outer patterned surface.</summary>
	internal static void ClassifySlot(string matName, string goName, out bool isCore, out bool isSurface) {
		string m = matName ?? string.Empty;
		string g = goName ?? string.Empty;
		isCore = m.IndexOf("cardboard", StringComparison.OrdinalIgnoreCase) >= 0
			|| m.IndexOf("core", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("core", StringComparison.OrdinalIgnoreCase) >= 0;
		bool isSides = m.IndexOf("side", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("side", StringComparison.OrdinalIgnoreCase) >= 0;
		isSurface = m.IndexOf("surface", StringComparison.OrdinalIgnoreCase) >= 0
			|| m.IndexOf("band", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("surface", StringComparison.OrdinalIgnoreCase) >= 0
			|| !isSides;
	}
}

/// <summary>Configures initial prefab materials and cylindrical roll meshes for <see cref="TapeRollModelLoader"/>.</summary>
internal static class TapeRollInitialMaterialBuilder {
	/// <summary>Clones and styles initial roll materials and replaces the mesh with cylindrical circumference UVs.</summary>
	internal static void ConfigureRollRenderer(
		MeshRenderer mr,
		Shader playerStandard,
		Texture2D cardboardTex,
		bool isPatterned,
		Texture2D patternTex
	) {
		if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length == 0) return;

		Material[] mats = mr.sharedMaterials;
		int coreSlot = -1;
		int sidesSlot = -1;
		int surfaceSlot = -1;
		Material[] updated = new Material[mats.Length];

		for (int i = 0; i < mats.Length; i++) {
			Material m = CloneMaterialOrDefault(mats[i], playerStandard);
			if (m != null) {
				ConfigureInitialSlotMaterial(
					m,
					mr.gameObject.name,
					i,
					cardboardTex,
					isPatterned,
					patternTex,
					ref coreSlot,
					ref sidesSlot,
					ref surfaceSlot
				);
			}
			updated[i] = m;
		}

		mr.sharedMaterials = updated;
		TapeRollMeshGenerator.ReplaceWithCylindricalRollMesh(mr, mats.Length, coreSlot, sidesSlot, surfaceSlot);
	}

	private static Material CloneMaterialOrDefault(Material src, Shader playerStandard) {
		Material mat = null;
		if (src != null) {
			mat = new Material(src);
		} else if (playerStandard != null) {
			mat = new Material(playerStandard);
		}
		if (mat != null) {
			mat.hideFlags = HideFlags.HideAndDontSave;
			PrefabRegistry.TrackGeneratedAsset(mat);
		}
		return mat;
	}

	private static void ConfigureInitialSlotMaterial(
		Material m,
		string goName,
		int slotIndex,
		Texture2D cardboardTex,
		bool isPatterned,
		Texture2D patternTex,
		ref int coreSlot,
		ref int sidesSlot,
		ref int surfaceSlot
	) {
		TapeRollModelLoader.ClassifySlot(m.name, goName, out bool isCore, out bool isSurface);
		if (isCore) {
			if (coreSlot < 0) coreSlot = slotIndex;
			ApplyCoreStyle(m, cardboardTex);
			return;
		}

		if (isSurface) {
			if (surfaceSlot < 0) surfaceSlot = slotIndex;
		} else if (sidesSlot < 0) {
			sidesSlot = slotIndex;
		}
		ApplyTapeBandStyle(m, isSurface, isPatterned, patternTex);
	}

	private static void ApplyCoreStyle(Material m, Texture2D cardboardTex) {
		if (m.mainTexture == null && cardboardTex != null) {
			m.mainTexture = cardboardTex;
			m.color = Color.white;
		} else if (m.mainTexture == null) {
			m.color = new Color(0.56f, 0.43f, 0.29f, 1f);
		}
		if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
		if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
		PrefabTextureHelper.ClearEmission(m);
	}

	private static void ApplyTapeBandStyle(Material m, bool isSurface, bool isPatterned, Texture2D patternTex) {
		if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
		if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.22f);
		if (isSurface && isPatterned && patternTex != null) {
			m.mainTexture = patternTex;
			m.mainTextureScale = Vector2.one;
			m.mainTextureOffset = Vector2.zero;
			m.color = Color.white;
		} else {
			m.mainTexture = null;
			m.color = TapeStrip.DefaultDaylight;
		}
		PrefabTextureHelper.ClearEmission(m);
	}
}
