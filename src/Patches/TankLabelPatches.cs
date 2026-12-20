// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Localization2;
using Assets.Scripts.Objects;
using HarmonyLib;
using Signage.TankLabels;

namespace Signage.Patches;

/// <summary>
/// Validates <see cref="TankLabel"/> construction against an adjacent cylindrical tank
/// and fits the curved label mesh when registered on the grid.
/// </summary>
[HarmonyPatch]
public static class TankLabelPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(SmallGrid), nameof(SmallGrid.CanConstruct))]
	private static bool SmallGridCanConstructPrefix(SmallGrid __instance, ref CanConstructInfo __result) {
		if (__instance == null || __instance.GetComponent<TankLabel>() == null) {
			return true;
		}

		SmallCell cell = __instance.GridController != null
			? __instance.GridController.GetSmallCell(__instance.ThingTransformPosition)
			: null;
		if (cell?.Device != null && cell.Device != __instance) {
			__result = CanConstructInfo.InvalidPlacement(GameStrings.PlacementBlockedBySmallGrid.AsString(cell.Device.DisplayName));
			return false;
		}

		Structure hostTank = TankLabel.TryFindHostTank(__instance.ThingTransform);
		if (hostTank == null) {
			__result = CanConstructInfo.InvalidPlacement("Must mount to Tank");
			return false;
		}

		__result = CanConstructInfo.ValidPlacement;
		return false;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(SmallGrid), nameof(SmallGrid.OnRegistered))]
	private static void SmallGridOnRegisteredPostfix(SmallGrid __instance) {
		if (__instance == null || __instance.IsCursor) return;
		TankLabel tankLabel = __instance.GetComponent<TankLabel>();
		if (tankLabel != null) {
			tankLabel.FitToTank(null);
		}
	}
}
