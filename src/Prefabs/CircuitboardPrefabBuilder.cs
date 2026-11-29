// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Signage.Circuitboards;
using Signage.Compat;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Clones the vanilla Gas Display circuitboard (<c>CircuitboardGasDisplay</c>) to register
/// Signage's Console circuitboards: Sign, Local Map, Infopoint, and (when Mon-O-Rail is installed)
/// Transit Map and Train Timetable.
/// </summary>
internal static class CircuitboardPrefabBuilder {
	public const string SignName = "ItemCircuitboardSignageSign";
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

		BuildBoard<SignCircuitboard>(baseBoard, SignName, "Circuitboard (Sign)", MachineTier.TierOne);
		BuildBoard<LocalMapCircuitboard>(baseBoard, LocalMapName, "Circuitboard (Local Map)", MachineTier.TierTwo);
		BuildBoard<InfopointCircuitboard>(baseBoard, InfopointName, "Circuitboard (Infopoint)", MachineTier.TierOne);

		if (MonorailCompat.IsInstalled) {
			BuildBoard<TransitMapCircuitboard>(baseBoard, TransitMapName, "Circuitboard (Transit Map)", MachineTier.TierTwo);
			BuildBoard<TrainTimetableCircuitboard>(baseBoard, TrainTimetableName, "Circuitboard (Train Timetable)", MachineTier.TierTwo);
		}
	}

	private static void BuildBoard<TBoard>(Circuitboard source, string prefabName, string displayName, MachineTier tier)
		where TBoard : CircuitboardBase {
		if (Prefab.Find<Circuitboard>(prefabName) != null) return;

		GameObject go = Object.Instantiate(source.gameObject, Prefab.PrefabsGameObject.transform);
		go.name = prefabName;

		// Keep the cloned GasDisplay component (which inherits Circuitboard) so vanilla Console slot and
		// Blueprint references remain valid; CircuitboardBase strips and replaces the screens on Awake.
		Circuitboard cb = go.GetComponent<Circuitboard>();
		if (cb == null) {
			Object.DestroyImmediate(go);
			return;
		}

		cb.PrefabName = prefabName;
		cb.PrefabHash = Animator.StringToHash(prefabName);
		cb.CustomName = displayName;

		go.AddComponent<TBoard>();
		PrefabUtility.RegisterCraftableDynamicThing(cb, tier);
	}
}
