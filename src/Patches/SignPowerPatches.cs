// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Signs;

namespace Signage.Patches;

/// <summary>
/// Routes backlit sign power consumption, backup battery charging/discharging, and power-state
/// checks to <see cref="SignController"/> safely from background power simulation threads.
/// </summary>
[HarmonyPatch]
public static class SignPowerPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.GetUsedPower))]
	private static bool GetUsedPowerPrefix(Device __instance, CableNetwork cableNetwork, ref float __result) {
		if (__instance is Sign
			&& SignController.TryGetForDevice(__instance, out SignController controller)
			&& controller.IsBacklit) {
			__result = controller.GetBacklitUsedPower(cableNetwork);
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Device), nameof(Device.ReceivePower))]
	private static void ReceivePowerPostfix(Device __instance, CableNetwork cableNetwork, float powerAdded) {
		if (__instance is Sign && SignController.TryGetForDevice(__instance, out SignController controller)) {
			controller.OnBacklitReceivePower(cableNetwork, powerAdded);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Device), nameof(Device.OnPowerTick))]
	private static void OnPowerTickPostfix(Device __instance) {
		if (__instance is Sign && SignController.TryGetForDevice(__instance, out SignController controller)) {
			controller.OnBacklitPowerTick();
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.SetPower))]
	private static bool SetPowerPrefix(Device __instance, ref bool hasPower) {
		if (!hasPower
			&& __instance is Sign
			&& SignController.TryGetForDevice(__instance, out SignController controller)
			&& controller.IsBacklit
			&& controller.BacklitPower.HasPower(__instance)) {
			hasPower = true;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Device), nameof(Device.AssessPower))]
	private static void AssessPowerPostfix(Device __instance) {
		if (__instance is Sign && SignController.TryGetForDevice(__instance, out SignController controller)) {
			controller.CheckBacklitPowerState();
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Device), nameof(Device.OnInteractableUpdated))]
	private static void OnInteractableUpdatedPostfix(Device __instance) {
		if (__instance is Sign
			&& SignController.TryGetForDevice(__instance, out SignController controller)
			&& controller.IsBacklit) {
			controller.CheckBacklitPowerState();
		}
	}
}
