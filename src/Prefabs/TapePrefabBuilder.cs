// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Reagents;
using Signage.Paint;
using Signage.Signs;
using Signage.Tape;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers the Marking Tape, Hazard Tape, and Chevron Tape kits and their SmallGrid strip pieces.
/// </summary>
internal static class TapePrefabBuilder {
	// Wall/floor outer cladding sits at +/-0.130 m from the BigGrid plane; 0.131 m (+1 mm) sits flush with zero z-fighting.
	private const float TapeSurfaceOffset = 0.131f;

	private static readonly (TapeShape shape, int lengthCells, string suffix, string label)[] StandardPieces = {
		(TapeShape.Straight,  1,  "Straight",   "Straight"),
		(TapeShape.Straight,  3,  "Straight3",  "Straight 3"),
		(TapeShape.Straight,  5,  "Straight5",  "Straight 5"),
		(TapeShape.Straight,  10, "Straight10", "Straight 10"),
		(TapeShape.Corner,    1,  "Corner",     "Corner"),
		(TapeShape.TJunction, 1,  "TJunction",  "T-Junction"),
		(TapeShape.Cross,     1,  "Cross",      "Cross"),
		(TapeShape.InnerBend, 1,  "InnerBend",  "Inside Corner"),
		(TapeShape.OuterBend, 1,  "OuterBend",  "Outside Corner"),
		(TapeShape.End,       1,  "End",        "End")
	};

	private static readonly (TapeShape shape, int lengthCells, string suffix, string label)[] ChevronPieces = {
		(TapeShape.Straight,            1,  "Straight",            "Straight"),
		(TapeShape.Straight,            3,  "Straight3",           "Straight 3"),
		(TapeShape.Straight,            5,  "Straight5",           "Straight 5"),
		(TapeShape.Straight,            10, "Straight10",          "Straight 10"),
		(TapeShape.Corner,              1,  "Corner",              "Corner (Left)"),
		(TapeShape.CornerRight,         1,  "CornerRight",         "Corner (Right)"),
		(TapeShape.TJunction,           1,  "TJunction",           "T-Junction (Merge Left)"),
		(TapeShape.TJunctionMergeRight, 1,  "TJunctionMergeRight", "T-Junction (Merge Right)"),
		(TapeShape.TJunctionToFork,     1,  "TJunctionToFork",     "T-Junction (To Fork)"),
		(TapeShape.Cross,               1,  "Cross",               "Cross"),
		(TapeShape.InnerBend,           1,  "InnerBend",           "Inside Corner"),
		(TapeShape.OuterBend,           1,  "OuterBend",           "Outside Corner"),
		(TapeShape.End,                 1,  "End",                 "End")
	};

	/// <summary>
	/// Builds and registers all Marking, Hazard, and Chevron tape kits and strip shapes.
	/// </summary>
	public static void BuildAll() {
		MultiConstructor baseKit = Prefab.Find<MultiConstructor>(PrefabRegistry.KitSignStandard);
		Sign baseSign1x1 = Prefab.Find<Sign>("StructureSign1x1");
		if (baseKit == null || baseSign1x1 == null) return;

		SmallGrid cableRef = Prefab.Find<SmallGrid>("StructureCableStraight");
		int nonBlockingLayer = cableRef != null ? cableRef.gameObject.layer : baseSign1x1.gameObject.layer;

		RegisterKit(baseKit, baseSign1x1, nonBlockingLayer, PrefabRegistry.KitTape,        "Marking Tape", "StructureTape",        "Marking Tape", TapeStyle.Solid,        includeArrow: true);
		RegisterKit(baseKit, baseSign1x1, nonBlockingLayer, PrefabRegistry.KitHazardTape,  "Hazard Tape",  "StructureHazardTape",  "Hazard Tape",  TapeStyle.HazardStripe, includeArrow: false);
		RegisterKit(baseKit, baseSign1x1, nonBlockingLayer, PrefabRegistry.KitChevronTape, "Chevron Tape", "StructureChevronTape", "Chevron Tape", TapeStyle.Chevron,      includeArrow: false);
	}

	private static void RegisterKit(
		MultiConstructor baseKit,
		Sign baseSign1x1,
		int nonBlockingLayer,
		string kitPrefabName,
		string kitDisplayName,
		string piecePrefix,
		string pieceDisplayPrefix,
		TapeStyle rollStyle,
		bool includeArrow
	) {
		MultiConstructor tapeKit = PrefabRegistryHelper.CloneKit(baseKit, kitPrefabName, kitDisplayName);
		tapeKit.MaxQuantity = 50;
		tapeKit.PaintableMaterial = null;
		tapeKit.CustomColor = new ColorSwatch();

		TapeRoll roll = tapeKit.gameObject.GetComponent<TapeRoll>() ?? tapeKit.gameObject.AddComponent<TapeRoll>();
		roll.RollStyle = rollStyle;

		if (TapeRollModelLoader.TryApplyModel(tapeKit, rollStyle)) {
			PrefabThumbnailRenderer.AssignRenderedThumbnail(
				tapeKit,
				TapeRoll.RollThumbViewDir,
				cameraRollDeg: TapeRoll.RollThumbRollDeg,
				padRatio: 0.04f
			);
		}

		Material pieceMat = TapeStrip.GetOrCreateSharedTapeMaterial(
			rollStyle, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None
		);

		var pieces = rollStyle == TapeStyle.Chevron ? ChevronPieces : StandardPieces;
		List<Structure> constructables = new(pieces.Length + (includeArrow ? 1 : 0));
		foreach (var (shape, lengthCells, suffix, label) in pieces) {
			AddPiece(constructables, baseSign1x1, tapeKit, shape, rollStyle, lengthCells, piecePrefix + suffix, $"{pieceDisplayPrefix} ({label})", pieceMat, nonBlockingLayer);
		}
		if (includeArrow) {
			AddPiece(constructables, baseSign1x1, tapeKit, TapeShape.Arrow, rollStyle, 1, piecePrefix + "Arrow", $"{pieceDisplayPrefix} (Arrow)", pieceMat, nonBlockingLayer);
		}

		tapeKit.Constructables = constructables;
		PrefabRegistryHelper.RegisterCraftableDynamicThing(tapeKit, MachineTier.TierOne);
	}

	private static void AddPiece(
		List<Structure> list,
		Sign source,
		MultiConstructor owningKit,
		TapeShape shape,
		TapeStyle style,
		int lengthCells,
		string prefabName,
		string displayName,
		Material tapeMat,
		int layer
	) {
		Sign sign = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.gameObject.layer = layer;
			SignController inherited = clone.GetComponent<SignController>();
			if (inherited != null) {
				Object.DestroyImmediate(inherited);
			}
			clone.CustomName = displayName;
			clone.SmallCollisionType = 0; // Non-blocking on SmallGrid so tape shares cells with cables, pipes, and walls
			clone.PlacementType = PlacementSnap.Grid;
			clone.RotationAxis = RotationAxis.All;
			clone.AllowedRotations = AllowedRotations.All;
			clone.textTextureWidth = 1;
			clone.textTextureHeight = 1;
			if (clone.BuildStates != null && clone.BuildStates.Count > 0 && clone.BuildStates[0]?.Tool != null) {
				clone.BuildStates[0].Tool.ToolEntry = owningKit;
				clone.BuildStates[0].Tool.EntryQuantity = Mathf.Max(1, lengthCells);
			}
		});
		if (sign == null) return;
		GameObject go = sign.gameObject;

		PrefabRegistryHelper.StripMeshComponents(go);
		sign.MeshRenderer = null;

		Mesh mesh = TapeMeshBuilder.CreateTapeMesh(shape, TapeSurfaceOffset, lengthCells, planarHazardUvs: style == TapeStyle.HazardStripe);
		GameObject meshGo = new GameObject("TapeMesh");
		meshGo.layer = layer;
		meshGo.transform.SetParent(go.transform, false);
		meshGo.AddComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer tapeMr = meshGo.AddComponent<MeshRenderer>();
		tapeMr.sharedMaterial = tapeMat;

		Bounds meshBounds = mesh.bounds;
		Vector3 colSize = new(
			Mathf.Max(meshBounds.size.x, 0.10f),
			Mathf.Max(meshBounds.size.y, 0.10f),
			Mathf.Max(meshBounds.size.z, 0.02f)
		);
		BoxCollider col = go.GetComponent<BoxCollider>() ?? go.GetComponentInChildren<BoxCollider>(true);
		if (col != null) {
			col.gameObject.layer = layer;
			col.center = meshBounds.center;
			col.size = colSize;
			col.isTrigger = true;
		}
		sign.Bounds = new Bounds(meshBounds.center, colSize);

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
		PrefabRegistryHelper.RegisterStructurePrefab(sign);
		list.Add(sign);
	}
}
