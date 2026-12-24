// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Signage.Tape;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Clones and configures individual SmallGrid tape strip structure prefabs from <c>StructureSign1x1</c>.
/// </summary>
internal static class TapeStripPrefabBuilder {
	// Wall/floor outer cladding sits at +/-0.130 m from the BigGrid plane; 0.131 m (+1 mm) sits flush with zero z-fighting.
	private const float TapeSurfaceOffset = 0.131f;

	/// <summary>
	/// Builds and registers a single tape strip structure prefab for the given kit and shape.
	/// </summary>
	public static Sign BuildPiece(
		Sign source,
		MultiConstructor owningKit,
		TapeShape shape,
		TapeStyle style,
		int lengthCells,
		string prefabName,
		string displayName,
		string description,
		Material tapeMat,
		int layer
	) {
		Sign sign = PrefabCloneHelper.CloneDormant(
			source,
			prefabName,
			clone => ConfigureClone(clone, owningKit, displayName, lengthCells, layer)
		);
		if (sign == null) return null;

		GameObject go = sign.gameObject;
		PrefabRegistryHelper.StripMeshComponents(go);
		sign.MeshRenderer = null;

		Mesh mesh = PrefabRegistry.TrackGeneratedAsset(
			TapeMeshBuilder.CreateTapeMesh(shape, TapeSurfaceOffset, lengthCells, planarHazardUvs: style == TapeStyle.HazardStripe)
		);
		MeshRenderer tapeMr = TapePieceGeometry.AttachTapeMesh(go, mesh, tapeMat, layer);
		TapePieceGeometry.ConfigureBoundsAndCollider(sign, go, mesh.bounds, layer);

		TapeStrip strip = go.AddComponent<TapeStrip>();
		strip.Shape = shape;
		strip.Style = style;
		strip.TapeRenderer = tapeMr;

		sign.Blueprint = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(sign, tapeMr);
		PrefabRegistryHelper.RebuildThingRenderers(sign, tapeMr);

		if (owningKit.Thumbnail != null) {
			sign.Thumbnail = owningKit.Thumbnail;
		}
		PrefabLocalization.RegisterThing(sign.PrefabHash, displayName, description);
		PrefabRegistryHelper.RegisterStructurePrefab(sign);
		return sign;
	}

	/// <summary>Registers display name and Stationpedia description for a tape roll kit.</summary>
	internal static void RegisterKitLocalization(MultiConstructor kit, string displayName, string description) =>
		PrefabLocalization.RegisterThing(kit.PrefabHash, displayName, description);

	private static void ConfigureClone(Sign clone, MultiConstructor owningKit, string displayName, int lengthCells, int layer) =>
		TankLabelStructureBuilder.ConfigureNonBlockingSignClone(clone, owningKit, displayName, lengthCells, layer);
}

/// <summary>Attaches tape mesh renderers and configures trigger colliders for <see cref="TapeStripPrefabBuilder"/>.</summary>
internal static class TapePieceGeometry {
	/// <summary>Creates a child MeshFilter and MeshRenderer for a tape strip mesh.</summary>
	internal static MeshRenderer AttachTapeMesh(GameObject root, Mesh mesh, Material tapeMat, int layer) {
		GameObject meshGo = new("TapeMesh") { layer = layer };
		meshGo.transform.SetParent(root.transform, false);
		meshGo.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer tapeMr = meshGo.AddComponent<MeshRenderer>();
		tapeMr.sharedMaterial = tapeMat;
		return tapeMr;
	}

	/// <summary>Sizes the trigger BoxCollider and structure bounds to match the tape mesh.</summary>
	internal static void ConfigureBoundsAndCollider(Sign sign, GameObject go, Bounds meshBounds, int layer) {
		Vector3 colSize = new(
			Mathf.Max(meshBounds.size.x, 0.10f),
			Mathf.Max(meshBounds.size.y, 0.10f),
			Mathf.Max(meshBounds.size.z, 0.02f)
		);
		BoxCollider col = ComponentLookup.FindBoxCollider(go);
		if (col != null) {
			col.gameObject.layer = layer;
			col.center = meshBounds.center;
			col.size = colSize;
			col.isTrigger = true;
		}
		sign.Bounds = new Bounds(meshBounds.center, colSize);
	}
}
