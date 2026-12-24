// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Signs;
using Signage.TankLabels;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers the standalone <c>ItemTankLabel</c> kit and <c>StructureTankLabel</c>
/// curved strip-label structure for cylindrical Stationeers tanks.
/// </summary>
internal static class TankLabelPrefabBuilder {
	public const string StructureName = "StructureTankLabel";

	/// <summary>
	/// Destroys cached Tank Label materials and preview texture on <see cref="Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() => TankLabelMaterials.Reset();

	/// <summary>
	/// Clones <c>ItemPipeLabel</c> and <c>StructureSign1x1</c> to register <c>ItemTankLabel</c>
	/// and <c>StructureTankLabel</c> with Signage's strip-label controller and procedural curved mesh.
	/// </summary>
	public static void BuildAll() {
		Constructor basePipeLabelKit = Prefab.Find<Constructor>("ItemPipeLabel");
		Sign baseSign1x1 = Prefab.Find<Sign>("StructureSign1x1");
		if (basePipeLabelKit == null || baseSign1x1 == null) {
			SignagePlugin.Log?.LogWarning("ItemPipeLabel or StructureSign1x1 not found; skipping Tank Label registration.");
			return;
		}

		Material[] tankLabelMats = TankLabelMaterials.BuildMaterials(baseSign1x1);
		if (tankLabelMats.Length == 0) return;

		Mesh previewMesh = TankLabelMeshBuilder.GetOrCreateKitPreviewMesh();
		Constructor kit = TankLabelKitBuilder.BuildKit(basePipeLabelKit, previewMesh, tankLabelMats);
		if (kit == null) return;

		Sign structure = TankLabelStructureBuilder.BuildStructure(baseSign1x1, kit, previewMesh, tankLabelMats);
		if (structure == null) return;

		kit.BuildStructure = structure;
		PrefabLocalization.RegisterThing(
			structure.PrefabHash,
			"Tank Label",
			"Curved identification strip fitted to a storage tank. Edit with a Labeller."
		);
		PrefabLocalization.RegisterThing(
			kit.PrefabHash,
			"Tank Label",
			"Curved identification collar for cylindrical storage tanks. Cheaper than guessing whether a tank holds Oxygen or Volatiles."
		);
		PrefabRegistryHelper.RegisterStructurePrefab(structure);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(kit, MachineTier.TierOne, kit.Thumbnail);
	}
}

/// <summary>Builds the held <c>ItemTankLabel</c> kit prefab.</summary>
internal static class TankLabelKitBuilder {
	/// <summary>Clones <paramref name="basePipeLabelKit"/> into the curved <c>ItemTankLabel</c> kit prefab.</summary>
	internal static Constructor BuildKit(Constructor basePipeLabelKit, Mesh previewMesh, Material[] tankLabelMats) {
		Constructor kit = PrefabCloneHelper.CloneDormant(basePipeLabelKit, PrefabRegistry.KitTankLabel, clone => {
			clone.CustomName = "Tank Label";
			clone.MaxQuantity = 20;
		});
		if (kit == null) return null;

		PrefabRegistryHelper.StripMeshComponents(kit.gameObject);
		GameObject kitVisual = new("TankLabelKitMesh");
		kitVisual.transform.SetParent(kit.transform, false);
		kitVisual.transform.localScale = Vector3.one * 0.45f;
		kitVisual.AddComponent<MeshFilter>().sharedMesh = previewMesh;
		MeshRenderer kitMr = kitVisual.AddComponent<MeshRenderer>();
		kitMr.sharedMaterials = tankLabelMats;
		PrefabRegistryHelper.RebuildThingRenderers(kit, kitMr);

		BoxCollider kitCol = kit.GetComponent<BoxCollider>();
		if (kitCol != null) {
			Bounds kb = previewMesh.bounds;
			kitCol.center = kb.center * 0.45f;
			kitCol.size = kb.size * 0.45f + Vector3.one * 0.02f;
		}

		if (!GameManager.IsBatchMode) {
			PrefabThumbnailRenderer.AssignRenderedThumbnail(
				kit,
				new Vector3(0.45f, 0.30f, 0.85f).normalized,
				padRatio: 0.12f
			);
		}
		return kit;
	}
}

/// <summary>Builds the placed <c>StructureTankLabel</c> curved strip-label prefab.</summary>
internal static class TankLabelStructureBuilder {
	/// <summary>Clones <paramref name="baseSign1x1"/> into the placed <c>StructureTankLabel</c> curved strip-label prefab.</summary>
	internal static Sign BuildStructure(Sign baseSign1x1, Constructor kit, Mesh previewMesh, Material[] tankLabelMats) {
		SmallGrid cableRef = Prefab.Find<SmallGrid>("StructureCableStraight");
		int nonBlockingLayer = cableRef != null ? cableRef.gameObject.layer : baseSign1x1.gameObject.layer;

		Sign structure = PrefabCloneHelper.CloneDormant(
			baseSign1x1,
			TankLabelPrefabBuilder.StructureName,
			clone => ConfigureStructureClone(clone, kit, nonBlockingLayer)
		);
		if (structure == null) return null;

		GameObject go = structure.gameObject;
		PrefabRegistryHelper.StripMeshComponents(go);

		GameObject visualRoot = new("TankLabelVisual") { layer = nonBlockingLayer };
		visualRoot.transform.SetParent(go.transform, false);
		MeshFilter mf = visualRoot.AddComponent<MeshFilter>();
		mf.sharedMesh = previewMesh;
		MeshRenderer mr = visualRoot.AddComponent<MeshRenderer>();
		mr.sharedMaterials = tankLabelMats;

		structure.MeshRenderer = mr;
		structure.materialLabelIndex = 1;
		TankLabelStructureSetup.AttachRuntimeComponents(structure, go, visualRoot.transform, mf, mr, previewMesh.bounds, nonBlockingLayer);

		structure.Blueprint = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(structure, mr);
		PrefabRegistryHelper.RebuildThingRenderers(structure, mr);

		if (kit.Thumbnail != null) {
			structure.Thumbnail = kit.Thumbnail;
		}
		return structure;
	}

	/// <summary>Configures shared non-blocking SmallGrid placement, rotation, and kit-entry settings on a cloned Sign prefab.</summary>
	internal static void ConfigureNonBlockingSignClone(Sign clone, Item owningKit, string displayName, int entryQuantity, int layer) {
		clone.gameObject.layer = layer;
		SignController inherited = clone.GetComponent<SignController>();
		if (inherited != null) {
			Object.DestroyImmediate(inherited);
		}
		clone.CustomName = displayName;
		clone.SmallCollisionType = 0; // Non-blocking on SmallGrid so labels/tape share cells with neighbouring geometry
		clone.PlacementType = PlacementSnap.Grid;
		clone.RotationAxis = RotationAxis.All;
		clone.AllowedRotations = AllowedRotations.All;
		clone.textTextureWidth = 1;
		clone.textTextureHeight = 1;
		if (clone.BuildStates != null && clone.BuildStates.Count > 0 && clone.BuildStates[0]?.Tool != null) {
			clone.BuildStates[0].Tool.ToolEntry = owningKit;
			clone.BuildStates[0].Tool.EntryQuantity = entryQuantity > 1 ? entryQuantity : 1;
		}
	}

	private static void ConfigureStructureClone(Sign clone, Constructor kit, int nonBlockingLayer) =>
		ConfigureNonBlockingSignClone(clone, kit, "Tank Label", 1, nonBlockingLayer);
}

/// <summary>Attaches runtime label components and trigger bounds to <c>StructureTankLabel</c>.</summary>
internal static class TankLabelStructureSetup {
	/// <summary>Configures trigger bounds and attaches <see cref="TankLabel"/> and <see cref="SignController"/> components.</summary>
	internal static void AttachRuntimeComponents(
		Sign structure,
		GameObject go,
		Transform visualRoot,
		MeshFilter mf,
		MeshRenderer mr,
		Bounds meshBounds,
		int layer
	) {
		Vector3 colSize = new(
			Mathf.Max(meshBounds.size.x, 0.16f),
			Mathf.Max(meshBounds.size.y, 0.12f),
			Mathf.Max(meshBounds.size.z, 0.04f)
		);
		BoxCollider col = ComponentLookup.FindBoxCollider(go);
		if (col != null) {
			col.gameObject.layer = layer;
			col.center = meshBounds.center;
			col.size = colSize;
			col.isTrigger = true;
		}
		structure.Bounds = new Bounds(meshBounds.center, colSize);

		TankLabel tankLabel = go.AddComponent<TankLabel>();
		tankLabel.VisualRoot = visualRoot;
		tankLabel.LabelFilter = mf;
		tankLabel.LabelRenderer = mr;

		SignController controller = go.AddComponent<SignController>();
		controller.LayoutMode = SignLayoutMode.StripLabel;
		controller.MountMode = SignMountMode.Flat;
		controller.LightingMode = SignLightingMode.Standard;
	}
}
