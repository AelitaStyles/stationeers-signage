// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Signage.Circuitboards;
using Signage.Compat;
using Stationeers.PrefabKit;
using UnityEngine;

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

	/// <summary>
	/// Builds and registers all Signage Console circuitboard prefabs.
	/// </summary>
	public static void BuildAll() {
		Circuitboard baseBoard = Prefab.Find<Circuitboard>("CircuitboardGasDisplay");
		if (baseBoard == null) {
			SignagePlugin.Log?.LogWarning("Could not find vanilla CircuitboardGasDisplay prefab; skipping Signage circuitboards.");
			return;
		}

		BuildBoard<SignCircuitboard>(
			baseBoard,
			SignName,
			"Circuitboard (Sign)",
			"Console sign controller with text, icon, navigation, and hazard-border modes. Supports Recatek IC10 control (Mode, Setting, Color).",
			MachineTier.TierOne
		);
		BuildBoard<PictureCircuitboard>(
			baseBoard,
			PictureName,
			"Circuitboard (Picture)",
			"Console slideshow board holding up to 16 local or synced images, with IC10 playback control.",
			MachineTier.TierOne
		);
		BuildBoard<LocalMapCircuitboard>(
			baseBoard,
			LocalMapName,
			"Circuitboard (Local Map)",
			"Tier 2 floor-plan board mapping rooms, doors, and current position on the console's level.",
			MachineTier.TierTwo
		);
		BuildBoard<InfopointCircuitboard>(
			baseBoard,
			InfopointName,
			"Circuitboard (Infopoint)",
			"Multi-page Markdown kiosk board for SOPs and station directories. Wakes on touch or Occupancy Sensor.",
			MachineTier.TierOne
		);

		if (MonorailCompat.IsInstalled) {
			BuildBoard<TransitMapCircuitboard>(
				baseBoard,
				TransitMapName,
				"Circuitboard (Transit Map)",
				"Tier 2 Mon-o-Rail network map with live train tracking and line diagrams. Inconel-traced for large grids.",
				MachineTier.TierTwo
			);
			BuildBoard<TrainTimetableCircuitboard>(
				baseBoard,
				TrainTimetableName,
				"Circuitboard (Train Timetable)",
				"Tier 2 Mon-o-Rail arrival board showing live ETAs, line dots, and boarding alerts.",
				MachineTier.TierTwo
			);
		}
	}

	private static void BuildBoard<TBoard>(
		Circuitboard source,
		string prefabName,
		string displayName,
		string description,
		MachineTier tier
	)
		where TBoard : CircuitboardBase {
		StandaloneCircuitboardHelper.Register(prefabName, blockConfigMode: false);
		if (Prefab.Find<Circuitboard>(prefabName) != null) return;

		// Keep the cloned GasDisplay component (which inherits Circuitboard) so vanilla Console slot and
		// Blueprint references remain valid; CircuitboardBase strips and replaces the screens on Awake.
		Circuitboard cb = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.CustomName = displayName;
			clone.gameObject.AddComponent<TBoard>();
		});
		if (cb == null) return;

		PrefabLocalization.RegisterThing(cb.PrefabHash, displayName, description);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(cb, tier);
	}
}
