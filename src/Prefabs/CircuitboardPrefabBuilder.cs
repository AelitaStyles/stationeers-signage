// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Signage.Circuitboards;
using Signage.Compat;
using Stationeers.PrefabKit;

namespace Signage.Prefabs;

/// <summary>
/// Clones the vanilla Gas Display circuitboard (<c>CircuitboardGasDisplay</c>) to register
/// Signage's Console circuitboards: Sign, Picture, Local Map, Infopoint, and (when Mon-O-Rail
/// is installed) Transit Map and Train Timetable.
/// </summary>
internal static class CircuitboardPrefabBuilder {
	public const string SignName = "ItemCircuitboardSignageSign";
	public const string PictureName = "ItemCircuitboardSignagePicture";
	public const string LocalMapName = "ItemCircuitboardSignageLocalMap";
	public const string InfopointName = "ItemCircuitboardSignageInfopoint";
	public const string TransitMapName = "ItemCircuitboardSignageTransitMap";
	public const string TrainTimetableName = "ItemCircuitboardSignageTrainTimetable";

	private static readonly CraftablePrefabRegistrarBase[] BaseBoards = {
		new CircuitboardPrefabRegistrar<SignCircuitboard>(
			SignName,
			"Circuitboard (Sign)",
			"Console sign controller with text, icon, navigation, and hazard-border modes. Supports IC10 control (Mode, Setting, Color).",
			tier: MachineTier.TierOne,
			recipeFactory: null
		),
		new CircuitboardPrefabRegistrar<PictureCircuitboard>(
			PictureName,
			"Circuitboard (Picture)",
			"Console slideshow board holding up to 16 local or synced images, with IC10 playback control.",
			tier: MachineTier.TierOne,
			recipeFactory: null
		),
		new CircuitboardPrefabRegistrar<LocalMapCircuitboard>(
			LocalMapName,
			"Circuitboard (Local Map)",
			"Tier 2 floor-plan board mapping rooms, doors, and current position on the console's level.",
			tier: MachineTier.TierTwo,
			recipeFactory: null
		),
		new CircuitboardPrefabRegistrar<InfopointCircuitboard>(
			InfopointName,
			"Circuitboard (Infopoint)",
			"Multi-page Markdown kiosk board for SOPs and station directories. Wakes on touch or Occupancy Sensor.",
			tier: MachineTier.TierOne,
			recipeFactory: null
		)
	};

	private static readonly CraftablePrefabRegistrarBase[] MonorailBoards = {
		new CircuitboardPrefabRegistrar<TransitMapCircuitboard>(
			TransitMapName,
			"Circuitboard (Transit Map)",
			"Tier 2 Mon-o-Rail network map with live train tracking and line diagrams. Inconel-traced for large grids.",
			tier: MachineTier.TierTwo,
			recipeFactory: null
		),
		new CircuitboardPrefabRegistrar<TrainTimetableCircuitboard>(
			TrainTimetableName,
			"Circuitboard (Train Timetable)",
			"Tier 2 Mon-o-Rail arrival board showing live ETAs, line dots, and boarding alerts.",
			tier: MachineTier.TierTwo,
			recipeFactory: null
		)
	};

	/// <summary>Builds and registers all Signage Console circuitboard prefabs.</summary>
	public static void BuildAll() {
		for (int i = 0; i < BaseBoards.Length; i++) {
			BaseBoards[i].Register();
		}
		if (MonorailCompat.IsInstalled) {
			for (int i = 0; i < MonorailBoards.Length; i++) {
				MonorailBoards[i].Register();
			}
		}
	}

	/// <summary>Resets cached registrar state on <see cref="Prefab.Clear"/>.</summary>
	public static void Reset() {
		for (int i = 0; i < BaseBoards.Length; i++) {
			BaseBoards[i].Reset();
		}
		for (int i = 0; i < MonorailBoards.Length; i++) {
			MonorailBoards[i].Reset();
		}
	}
}
