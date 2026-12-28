// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers flush-mounted 1x1, 1x2, and 1x3 sign decal constructables on <c>ItemKitSign</c>.
/// </summary>
internal static class SignDecalPrefabBuilder {
	/// <summary>
	/// Creates 1x1, 1x2, and 1x3 flush sign decal prefabs cloned from <c>StructureSign1x1</c>
	/// and attaches them to <c>ItemKitSign</c>.
	/// </summary>
	public static void BuildAll() {
		MultiConstructor baseKit = Prefab.Find<MultiConstructor>(PrefabRegistry.KitSignStandard);
		Sign baseSign1x1 = Prefab.Find<Sign>("StructureSign1x1");
		Sign baseSign2x1 = Prefab.Find<Sign>("StructureSign2x1");
		if (baseKit == null || baseSign1x1 == null || baseSign2x1 == null) return;

		float offset1x2X = SignDecalQuadBuilder.ExtractCenterX(baseSign2x1.gameObject);

		AttachVariant(
			baseKit,
			baseSign1x1,
			"StructureDecal1x1",
			"Decal 1x1",
			"Frameless 1x1 wall decal supporting text, icons, arrows, and line badges. Edit and scale with a Labeller, or spray paint to recolour.",
			SignLayoutMode.IconArrowDecal,
			SignDecalAspect.Ratio1x1,
			0f
		);
		AttachVariant(
			baseKit,
			baseSign1x1,
			"StructureDecal1x2",
			"Decal 1x2",
			"Frameless 1x2 wall decal supporting text, icons, arrows, and line badges. Edit and scale with a Labeller, or spray paint to recolour.",
			SignLayoutMode.IconArrowDecal,
			SignDecalAspect.Ratio1x2,
			offset1x2X
		);
		AttachVariant(
			baseKit,
			baseSign1x1,
			"StructureDecal1x3",
			"Decal 1x3",
			"Frameless 1x3 wall decal supporting text, icons, arrows, and line badges. Edit and scale with a Labeller, or spray paint to recolour.",
			SignLayoutMode.IconArrowDecal,
			SignDecalAspect.Ratio1x3,
			0f
		);
	}

	private static void AttachVariant(
		MultiConstructor owningKit,
		Sign source,
		string prefabName,
		string displayName,
		string description,
		SignLayoutMode layout,
		SignDecalAspect defaultAspect,
		float offset1x2X
	) {
		Sign sign = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.CustomName = displayName;
			clone.SmallCollisionType = SmallGridBlock.None; // Flush surface decal; does not block wall cables, pipes, or devices
			clone.PaintableMaterial = null;
			clone.CustomColor = new ColorSwatch();
			clone.textTextureWidth = 1;
			clone.textTextureHeight = 1;
			if (clone.BuildStates != null && clone.BuildStates.Count > 0 && clone.BuildStates[0]?.Tool != null) {
				clone.BuildStates[0].Tool.ToolEntry = owningKit;
			}
		});
		if (sign == null) return;

		SignDecalQuadBuilder.ConfigureDecalSign(sign, layout, defaultAspect, offset1x2X, displayName, description);
		PrefabRegistryHelper.AttachConstructable(owningKit, sign);
	}
}

/// <summary>Builds the flush cutout quad, collider bounds, and controller setup for sign decals.</summary>
internal static class SignDecalQuadBuilder {
	// Matches PictureDecalPrefabBuilder.DecalSurfaceOffset (+1.5 mm proud of BigGrid wall cladding at +/-0.130 m).
	private const float DecalSurfaceOffset = 0.1315f;

	/// <summary>Extracts the local X centre offset of a reference sign's mesh (e.g. StructureSign2x1's half-cell shift).</summary>
	internal static float ExtractCenterX(GameObject go) {
		MeshRenderer srcMr = go != null ? go.GetComponentInChildren<MeshRenderer>(true) : null;
		MeshFilter srcMf = srcMr != null ? srcMr.GetComponent<MeshFilter>() : null;
		if (srcMf == null || srcMf.sharedMesh == null) return 0f;

		Bounds localBounds = PrefabRegistryHelper.TransformBounds(srcMr.transform, go.transform, srcMf.sharedMesh.bounds);
		return localBounds.center.x;
	}

	/// <summary>Replaces <paramref name="sign"/>'s mesh with a flush cutout quad, configures its controller, and registers it.</summary>
	internal static void ConfigureDecalSign(
		Sign sign,
		SignLayoutMode layout,
		SignDecalAspect defaultAspect,
		float offset1x2X,
		string displayName,
		string description
	) {
		GameObject go = sign.gameObject;
		ExtractSourcePlacement(go, out Vector3 localCenter, out bool facingNegZ);
		localCenter.x = defaultAspect == SignDecalAspect.Ratio1x2 ? offset1x2X : 0f;
		PrefabRegistryHelper.StripMeshComponents(go);

		float baseHeight = SignController.BaseDecalHeight;
		float baseWidth = baseHeight * SignDecalRuntime.GetAspectWidthFactor(defaultAspect);

		MeshRenderer quadMr = CreateDecalQuad(go, localCenter, baseWidth, baseHeight, facingNegZ);
		sign.MeshRenderer = quadMr;
		sign.materialLabelIndex = 0;

		SignController controller = ComponentLookup.GetOrAdd<SignController>(go);
		controller.LayoutMode = layout;
		controller.MountMode = SignMountMode.Flat;
		controller.LightingMode = SignLightingMode.Standard;
		controller.DecalScale = 1f;
		controller.DecalAspect = defaultAspect;
		controller.DecalOffset1x2X = offset1x2X;

		ConfigureDecalBounds(sign, go, localCenter, baseWidth, baseHeight);

		sign.Blueprint = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(sign, quadMr);
		PrefabRegistryHelper.RebuildThingRenderers(sign, quadMr);
		PrefabLocalization.RegisterThing(sign.PrefabHash, displayName, description);
		PrefabRegistryHelper.RegisterStructurePrefab(sign);
	}

	private static void ExtractSourcePlacement(GameObject go, out Vector3 localCenter, out bool facingNegZ) {
		localCenter = new Vector3(0f, 0f, DecalSurfaceOffset);
		facingNegZ = false;

		MeshRenderer srcMr = go.GetComponentInChildren<MeshRenderer>(true);
		MeshFilter srcMf = srcMr != null ? srcMr.GetComponent<MeshFilter>() : null;
		if (srcMf == null || srcMf.sharedMesh == null) return;

		Bounds localBounds = PrefabRegistryHelper.TransformBounds(srcMr.transform, go.transform, srcMf.sharedMesh.bounds);
		facingNegZ = Mathf.Abs(localBounds.min.z) > Mathf.Abs(localBounds.max.z);
		float decalZ = facingNegZ ? -DecalSurfaceOffset : DecalSurfaceOffset;
		localCenter = new Vector3(localBounds.center.x, localBounds.center.y, decalZ);
	}

	private static MeshRenderer CreateDecalQuad(GameObject root, Vector3 localCenter, float width, float height, bool facingNegZ) {
		GameObject quadGo = new("FlushDecalQuad") { layer = root.layer };
		quadGo.transform.SetParent(root.transform, false);
		quadGo.transform.localPosition = localCenter;
		quadGo.transform.localScale = new Vector3(width, height, 1f);
		quadGo.AddComponent<MeshFilter>().sharedMesh = PictureFrameCleaner.CreateQuad(1f, 1f, flipNormal: facingNegZ);

		MeshRenderer quadMr = quadGo.AddComponent<MeshRenderer>();
		Material decalMat = PrefabRegistry.TrackGeneratedAsset(
			PrefabMaterialHelper.CreateCutoutDecalMaterial(cutoff: 0.35f, glossiness: 0.12f, metallic: 0f, hideFlags: HideFlags.HideAndDontSave)
		);
		if (decalMat != null) {
			decalMat.name = "SignageTextDecalMat";
			quadMr.sharedMaterial = decalMat;
		}
		return quadMr;
	}

	private static void ConfigureDecalBounds(Sign sign, GameObject go, Vector3 localCenter, float width, float height) {
		Vector3 colSize = new(width, height, 0.02f);
		BoxCollider col = ComponentLookup.FindBoxCollider(go);
		if (col != null) {
			col.center = localCenter;
			col.size = colSize;
			col.isTrigger = true;
		}
		sign.Bounds = new Bounds(localCenter, colSize);
	}
}
