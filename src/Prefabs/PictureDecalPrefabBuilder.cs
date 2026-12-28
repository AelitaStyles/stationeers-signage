// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Pictures;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Enhances vanilla PictureFrame prefabs (attaching PictureFrameController and stripping corner buttons)
/// and registers the auto-sizing flush-mounted Picture Decal prefab.
/// </summary>
internal static class PictureDecalPrefabBuilder {
	// Wall outer cladding sits at +/-0.130 m from the BigGrid plane (matching TapePrefabBuilder.TapeSurfaceOffset = 0.131f).
	// Front quad sits at 0.1315 m (+1.5 mm) and backing quad 0.5 mm behind it at 0.1310 m (+1.0 mm).
	private const float DecalSurfaceOffset = 0.1315f;

	/// <summary>
	/// Enhances vanilla PictureFrame prefabs and registers the auto-sizing Picture Decal on <c>ItemKitPictureFrame</c>.
	/// </summary>
	public static void BuildAll() {
		MultiConstructor picKit = Prefab.Find<MultiConstructor>(PrefabRegistry.KitPictureFrame);
		if (picKit == null) {
			SignagePlugin.Log?.LogWarning("ItemKitPictureFrame not found; skipping picture decal setup.");
			return;
		}

		HashSet<PictureFrame> processed = new();
		PictureFrame decalBase = EnhanceKitConstructables(picKit, processed);
		EnhanceRemainingPrefabs(processed);

		if (decalBase == null) return;

		PictureFrame decal = CreateFlushDecalPrefab(decalBase, "StructurePictureDecal", "Picture Decal");
		if (decal != null) {
			PrefabRegistryHelper.AttachConstructable(picKit, decal);
			processed.Add(decal);
		}

		BuiltinPictureRegistry.Initialize(processed);
		picKit.CustomName = "Kit (Picture Frame)";
	}

	private static PictureFrame EnhanceKitConstructables(MultiConstructor picKit, HashSet<PictureFrame> processed) {
		PictureFrame landscapeSmall = null;
		PictureFrame portraitSmall = null;
		if (picKit.Constructables == null) return null;

		for (int i = 0; i < picKit.Constructables.Count; i++) {
			if (picKit.Constructables[i] is not PictureFrame pf) continue;
			PictureFrame found = Prefab.Find<PictureFrame>(pf.PrefabHash);
			PictureFrame registered = found != null ? found : pf;
			EnhancePictureFrame(registered);
			picKit.Constructables[i] = registered;
			processed.Add(registered);

			if (landscapeSmall == null && registered.Orientation == FrameOrientation.Landscape) {
				landscapeSmall = registered;
			} else if (portraitSmall == null && registered.Orientation == FrameOrientation.Portrait) {
				portraitSmall = registered;
			}
		}

		return landscapeSmall != null ? landscapeSmall : portraitSmall;
	}

	private static void EnhanceRemainingPrefabs(HashSet<PictureFrame> processed) {
		foreach (Thing t in Prefab.AllPrefabs) {
			if (t is PictureFrame pf && processed.Add(pf)) {
				EnhancePictureFrame(pf);
			}
		}
	}

	private static void EnhancePictureFrame(PictureFrame pf) {
		if (pf.GetComponent<PictureFrameController>() == null) {
			pf.gameObject.AddComponent<PictureFrameController>();
		}
		PictureFrameCleaner.RemoveCornerButtons(pf);
		PictureFrameCleaner.StripCornerArrowMeshes(pf);
	}

	private static PictureFrame CreateFlushDecalPrefab(PictureFrame source, string prefabName, string displayName) {
		PictureFrame pf = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.CustomName = displayName;
			clone.Orientation = FrameOrientation.Landscape;
		});
		if (pf == null) return null;

		GameObject go = pf.gameObject;
		PictureFrameController controller = go.GetComponent<PictureFrameController>();
		if (controller == null) controller = go.AddComponent<PictureFrameController>();
		controller.IsDecal = true;
		controller.DecalScale = 1f;

		ExtractSourcePlacement(go, out Vector3 localCenter, out bool facingNegZ, out Material sourcePicMat);
		PrefabRegistryHelper.StripMeshComponents(go);

		MeshRenderer quadMr = PictureDecalQuadBuilder.CreateFrontQuad(go, localCenter, facingNegZ, sourcePicMat);
		MeshRenderer backMr = PictureDecalQuadBuilder.CreateBackQuad(quadMr.gameObject, go.layer, facingNegZ, sourcePicMat);
		controller.DecalRenderer = quadMr;
		controller.DecalBackRenderer = backMr;

		PictureFrameCleaner.RemoveCornerButtons(pf);
		PictureDecalQuadBuilder.ConfigureDecalBounds(pf, go, localCenter);

		pf.Blueprint = null;
		pf.PaintableMaterial = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(pf, quadMr);
		PrefabRegistryHelper.RebuildThingRenderers(pf, quadMr, backMr);
		PictureDecalQuadBuilder.RegisterDecalLocalization(pf, displayName);
		PrefabRegistryHelper.RegisterStructurePrefab(pf);
		return pf;
	}

	private static void ExtractSourcePlacement(
		GameObject go,
		out Vector3 localCenter,
		out bool facingNegZ,
		out Material sourcePicMat
	) {
		localCenter = new Vector3(0f, 0f, 0.128f);
		facingNegZ = false;
		sourcePicMat = null;

		MeshRenderer srcMr = go.GetComponentInChildren<MeshRenderer>(true);
		if (srcMr == null) return;

		if (srcMr.sharedMaterials != null && srcMr.sharedMaterials.Length > 1 && srcMr.sharedMaterials[1] != null) {
			sourcePicMat = srcMr.sharedMaterials[1];
		}

		MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
		if (srcMf == null || srcMf.sharedMesh == null) return;

		Bounds localBounds = PrefabRegistryHelper.TransformBounds(srcMr.transform, go.transform, srcMf.sharedMesh.bounds);
		facingNegZ = Mathf.Abs(localBounds.min.z) > Mathf.Abs(localBounds.max.z);
		float decalZ = facingNegZ ? -DecalSurfaceOffset : DecalSurfaceOffset;
		localCenter = new Vector3(localBounds.center.x, localBounds.center.y, decalZ);
	}
}

/// <summary>Builds front/back flush decal quads and collider bounds for <see cref="PictureDecalPrefabBuilder"/>.</summary>
internal static class PictureDecalQuadBuilder {
	/// <summary>Creates the front cutout quad renderer for a flush-mounted Picture Decal prefab.</summary>
	internal static MeshRenderer CreateFrontQuad(
		GameObject root,
		Vector3 localCenter,
		bool facingNegZ,
		Material sourcePicMat
	) {
		GameObject quadGo = new GameObject("FlushDecalQuad") { layer = root.layer };
		quadGo.transform.SetParent(root.transform, false);
		quadGo.transform.localPosition = localCenter;
		quadGo.transform.localScale = new Vector3(PictureDecalVisuals.BaseDecalSize, PictureDecalVisuals.BaseDecalSize, 1f);
		quadGo.AddComponent<MeshFilter>().sharedMesh = PictureFrameCleaner.CreateQuad(1f, 1f, flipNormal: facingNegZ);

		MeshRenderer quadMr = quadGo.AddComponent<MeshRenderer>();
		Material decalMat = PrefabRegistry.TrackGeneratedAsset(
			PrefabMaterialHelper.CreateCutoutDecalMaterial(sourcePicMat, hideFlags: HideFlags.HideAndDontSave)
		);
		if (decalMat != null) {
			// Two slots satisfy vanilla PictureFrame.Awake's Renderers[0].Materials[1] lookup.
			quadMr.sharedMaterials = new[] { decalMat, decalMat };
		}
		return quadMr;
	}

	/// <summary>Creates the opaque rear silhouette-backing quad renderer behind a Picture Decal.</summary>
	internal static MeshRenderer CreateBackQuad(
		GameObject frontQuadGo,
		int layer,
		bool facingNegZ,
		Material sourcePicMat
	) {
		GameObject backGo = new GameObject("FlushDecalBack") { layer = layer };
		backGo.transform.SetParent(frontQuadGo.transform, false);
		backGo.transform.localPosition = new Vector3(0f, 0f, facingNegZ ? 0.0005f : -0.0005f);
		backGo.transform.localScale = Vector3.one;
		backGo.AddComponent<MeshFilter>().sharedMesh = PictureFrameCleaner.CreateQuad(1f, 1f, flipNormal: !facingNegZ);

		MeshRenderer backMr = backGo.AddComponent<MeshRenderer>();
		Material backMat = PrefabRegistry.TrackGeneratedAsset(
			PrefabMaterialHelper.CreateCutoutDecalMaterial(sourcePicMat, hideFlags: HideFlags.HideAndDontSave)
		);
		if (backMat != null) {
			backMat.name = "SignageDecalBacking";
			backMat.color = new Color(0.92f, 0.92f, 0.92f, 1f);
			backMr.sharedMaterial = backMat;
		}
		return backMr;
	}

	/// <summary>Sizes the decal prefab's selection collider and structure bounds to match the base quad.</summary>
	internal static void ConfigureDecalBounds(PictureFrame pf, GameObject go, Vector3 localCenter) {
		pf.SmallCollisionType = SmallGridBlock.None; // Flush surface decal; does not block wall cables, pipes, or devices
		Vector3 colSize = new(PictureDecalVisuals.BaseDecalSize, PictureDecalVisuals.BaseDecalSize, 0.02f);
		BoxCollider col = ComponentLookup.FindBoxCollider(go);
		if (col != null) {
			col.center = localCenter;
			col.size = colSize;
			col.isTrigger = true;
		}
		pf.Bounds = new Bounds(localCenter, colSize);
	}

	/// <summary>Registers the display name and Stationpedia description for a Picture Decal prefab.</summary>
	internal static void RegisterDecalLocalization(PictureFrame pf, string displayName) =>
		PrefabLocalization.RegisterThing(
			pf.PrefabHash,
			displayName,
			"Frameless wall decal with transparency support. Flush-mounted for hull stencils and bulkhead markings."
		);
}
