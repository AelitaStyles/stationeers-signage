// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using HarmonyLib;
using Signage.Doors;
using Stationeers.ModKit;

namespace Signage.Patches;

/// <summary>
/// Gives two-sided doors separate front and back labels: lays out the label meshes, and saves and
/// syncs the back label (the front is the door's normal name).
/// </summary>
[HarmonyPatch]
public static class DoorLabelPatches {
	private const string SaveStatePrefix = "Signage.DoorLabels:";

	/// <summary>Lays out both sides for two-sided doors; other doors keep vanilla behaviour.</summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Door), nameof(Door.SetDoorLabel))]
	private static bool SetDoorLabelPrefix(Door __instance) {
		if (!DoorLabelText.IsTwoSided(__instance)) {
			return true;
		}
		DoorLabelText.ApplyLabels(__instance);
		return false;
	}

	/// <summary>Stores the label state in the door's save record as a hidden state entry the game ignores.</summary>
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Door), nameof(Door.SerializeSave))]
	private static void SerializeSavePostfix(Door __instance, ThingSaveData __result) {
		DoorLabelState state = DoorSideLabels.Get(__instance);
		if (__result == null || __instance.IsCursor || state.IsDefault) {
			return;
		}
		ThingStatePersistence.Write(__result, SaveStatePrefix, state.Encode());
	}

	/// <summary>Restores the label state, then moves any Creative Freedom <c>Front@@Back</c> name onto it.</summary>
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Door), nameof(Door.DeserializeSave))]
	private static void DeserializeSavePostfix(Door __instance, ThingSaveData savedData) {
		if (!DoorLabelText.IsTwoSided(__instance)) {
			return;
		}

		if (ThingStatePersistence.TryRead(savedData, SaveStatePrefix, out string encoded)) {
			if (DoorLabelState.TryDecode(encoded, out DoorLabelState state)) {
				DoorSideLabels.Set(__instance, state, broadcast: false);
			} else {
				SignagePlugin.Log?.LogWarning("Ignored invalid door label save entry.");
			}
		}

		DoorLabelText.MigrateLegacyName(__instance);
		__instance.SetDoorLabel();
	}
}
