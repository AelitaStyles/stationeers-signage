// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Tape;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers the Marking Tape, Hazard Tape, and Chevron Tape kits and their SmallGrid strip pieces.
/// </summary>
internal static class TapePrefabBuilder {
	/// <summary>Descriptor defining a single constructable tape strip piece's shape, length, and prefab suffix.</summary>
	private readonly struct PieceSpec {
		public TapeShape Shape { get; }
		public int LengthCells { get; }
		public string Suffix { get; }
		public string Label { get; }

		public PieceSpec(TapeShape shape, int lengthCells, string suffix, string label) {
			Shape = shape;
			LengthCells = lengthCells;
			Suffix = suffix;
			Label = label;
		}
	}

	private static readonly PieceSpec[] StandardPieces = {
		new(TapeShape.Straight,  1,  "Straight",   "Straight"),
		new(TapeShape.Straight,  3,  "Straight3",  "Straight 3"),
		new(TapeShape.Straight,  5,  "Straight5",  "Straight 5"),
		new(TapeShape.Straight,  10, "Straight10", "Straight 10"),
		new(TapeShape.Corner,    1,  "Corner",     "Corner"),
		new(TapeShape.TJunction, 1,  "TJunction",  "T-Junction"),
		new(TapeShape.Cross,     1,  "Cross",      "Cross"),
		new(TapeShape.InnerBend, 1,  "InnerBend",  "Inside Corner"),
		new(TapeShape.OuterBend, 1,  "OuterBend",  "Outside Corner"),
		new(TapeShape.End,       1,  "End",        "End")
	};

	private static readonly PieceSpec[] ChevronPieces = {
		new(TapeShape.Straight,            1,  "Straight",            "Straight"),
		new(TapeShape.Straight,            3,  "Straight3",           "Straight 3"),
		new(TapeShape.Straight,            5,  "Straight5",           "Straight 5"),
		new(TapeShape.Straight,            10, "Straight10",          "Straight 10"),
		new(TapeShape.Corner,              1,  "Corner",              "Corner (Left)"),
		new(TapeShape.CornerRight,         1,  "CornerRight",         "Corner (Right)"),
		new(TapeShape.TJunction,           1,  "TJunction",           "T-Junction (Merge Left)"),
		new(TapeShape.TJunctionMergeRight, 1,  "TJunctionMergeRight", "T-Junction (Merge Right)"),
		new(TapeShape.TJunctionToFork,     1,  "TJunctionToFork",     "T-Junction (To Fork)"),
		new(TapeShape.Cross,               1,  "Cross",               "Cross"),
		new(TapeShape.InnerBend,           1,  "InnerBend",           "Inside Corner"),
		new(TapeShape.OuterBend,           1,  "OuterBend",           "Outside Corner"),
		new(TapeShape.Start,               1,  "Start",               "Start"),
		new(TapeShape.End,                 1,  "End",                 "End")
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

		RegisterKit(
			baseKit, baseSign1x1, nonBlockingLayer,
			PrefabRegistry.KitTape, "Marking Tape",
			"Solid floor and wall tape for lanes, bays, and sign borders. Paint the roll to set its colour.",
			"StructureTape", "Marking Tape",
			"Solid floor or wall marking strip.",
			TapeStyle.Solid, includeArrow: true
		);
		RegisterKit(
			baseKit, baseSign1x1, nonBlockingLayer,
			PrefabRegistry.KitHazardTape, "Hazard Tape",
			"Diagonal warning tape for airlocks, furnace bays, doors, and sign borders. Remove with a Crowbar.",
			"StructureHazardTape", "Hazard Tape",
			"Diagonal warning strip for hazard boundaries.",
			TapeStyle.HazardStripe, includeArrow: false
		);
		RegisterKit(
			baseKit, baseSign1x1, nonBlockingLayer,
			PrefabRegistry.KitChevronTape, "Chevron Tape",
			"Directional chevron tape for escape routes and one-way corridors. Paint the roll to set its colour.",
			"StructureChevronTape", "Chevron Tape",
			"Directional chevron strip for corridor routing.",
			TapeStyle.Chevron, includeArrow: false
		);
	}

	private static void RegisterKit(
		MultiConstructor baseKit,
		Sign baseSign1x1,
		int nonBlockingLayer,
		string kitPrefabName,
		string kitDisplayName,
		string kitDescription,
		string piecePrefix,
		string pieceDisplayPrefix,
		string pieceDescription,
		TapeStyle rollStyle,
		bool includeArrow
	) {
		MultiConstructor tapeKit = PrefabRegistryHelper.CloneKit(baseKit, kitPrefabName, kitDisplayName);
		tapeKit.MaxQuantity = 50;
		tapeKit.PaintableMaterial = null;
		tapeKit.CustomColor = new ColorSwatch();

		TapeRoll roll = ComponentLookup.GetOrAdd<TapeRoll>(tapeKit.gameObject);
		roll.RollStyle = rollStyle;

		if (TapeRollModelLoader.TryApplyModel(tapeKit, rollStyle) && !PrefabRegistryHelper.IsHeadless) {
			PrefabThumbnailRenderer.AssignRenderedThumbnail(
				tapeKit,
				TapeRoll.RollThumbViewDir,
				cameraRollDeg: TapeRoll.RollThumbRollDeg,
				padRatio: 0.04f
			);
		}

		Material pieceMat = PrefabRegistryHelper.IsHeadless
			? null
			: TapeStrip.GetOrCreateSharedTapeMaterial(
				rollStyle, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None
			);

		PieceSpec[] pieces = rollStyle == TapeStyle.Chevron ? ChevronPieces : StandardPieces;
		List<Structure> constructables = new(pieces.Length + (includeArrow ? 1 : 0));
		foreach (PieceSpec piece in pieces) {
			AddPieceIfCreated(constructables, baseSign1x1, tapeKit, piece, rollStyle, piecePrefix, pieceDisplayPrefix, pieceDescription, pieceMat, nonBlockingLayer);
		}
		if (includeArrow) {
			PieceSpec arrowSpec = new(TapeShape.Arrow, 1, "Arrow", "Arrow");
			AddPieceIfCreated(constructables, baseSign1x1, tapeKit, arrowSpec, rollStyle, piecePrefix, pieceDisplayPrefix, pieceDescription, pieceMat, nonBlockingLayer);
		}

		tapeKit.Constructables = constructables;
		TapeStripPrefabBuilder.RegisterKitLocalization(tapeKit, kitDisplayName, kitDescription);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(tapeKit, MachineTier.TierOne);
	}

	private static void AddPieceIfCreated(
		List<Structure> list,
		Sign source,
		MultiConstructor owningKit,
		PieceSpec piece,
		TapeStyle style,
		string piecePrefix,
		string pieceDisplayPrefix,
		string pieceDescription,
		Material tapeMat,
		int layer
	) {
		Sign built = TapeStripPrefabBuilder.BuildPiece(
			source,
			owningKit,
			piece.Shape,
			style,
			piece.LengthCells,
			piecePrefix + piece.Suffix,
			$"{pieceDisplayPrefix} ({piece.Label})",
			pieceDescription,
			tapeMat,
			layer
		);
		if (built != null) {
			list.Add(built);
		}
	}
}
