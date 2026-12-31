// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Circuitboards;

namespace Signage.Patches;

/// <summary>
/// Forwards linked <see cref="OccupancySensor"/> trigger callbacks to Signage
/// <see cref="CircuitboardBase"/> hosts (lifecycle, save/load, and Console IC10 hooks are
/// managed by <see cref="Stationeers.ScreenKit.ManagedCircuitboardHost"/>).
/// </summary>
[HarmonyPatch]
public static class CircuitboardPatches {
	[HarmonyPostfix]
	[HarmonyPatch(typeof(OccupancySensor), nameof(OccupancySensor.SetMotherboards))]
	private static void OccupancySensorSetMotherboardsPostfix(OccupancySensor __instance, bool isTriggered) {
		if (__instance == null || __instance.DataCable == null || __instance.DataCable.CableNetwork == null) return;
		var devices = __instance.DataCable.CableNetwork.DataDeviceList;
		if (devices == null) return;
		foreach (Device dev in devices) {
			if (dev is Console console
				&& CircuitboardBase.TryGetForMotherboard(console.CurrentMotherboard, out CircuitboardBase board)) {
				board.OnLinkedSensorTriggered(__instance, isTriggered);
			}
		}
	}
}
