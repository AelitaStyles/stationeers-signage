// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Signage.Circuitboards;

namespace Signage.Patches;

/// <summary>
/// Routes Circuitboard lifecycle, mode-screw toggling, save/load, join-sync, IC10 Console logic,
/// and linked OccupancySensor callbacks to <see cref="CircuitboardBase"/>, while suppressing
/// cloned GasDisplay UI/polling routines.
/// </summary>
[HarmonyPatch]
public static class CircuitboardPatches {
	// Signage strips vanilla screen children in OnCircuitboardAwake, so suppress vanilla visibility toggling.
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.SetMainScreenVisibility))]
	private static bool CircuitboardSetMainScreenVisibilityPrefix(Circuitboard __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	// --- Signage Circuitboard lifecycle ---
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.Awake))]
	private static void CircuitboardAwakePostfix(Circuitboard __instance) {
		if (__instance.TryGetComponent(out CircuitboardBase board)) board.OnCircuitboardAwake(__instance);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Motherboard), nameof(Motherboard.OnInsertedToComputer))]
	private static void MotherboardOnInsertedToComputerPostfix(Motherboard __instance) {
		if (__instance.TryGetComponent(out CircuitboardBase board)) board.ClearStaleConsoleError();
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.SetMode))]
	private static void CircuitboardSetModePostfix(Circuitboard __instance, bool isNormal) {
		if (__instance.TryGetComponent(out CircuitboardBase board)) board.HandleModeChanged(isNormal);
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.SerializeSave))]
	private static bool CircuitboardSerializeSavePrefix(Circuitboard __instance, ref ThingSaveData __result) {
		if (__instance.GetComponent<CircuitboardBase>() != null) {
			ThingSaveData savedData = new SignageCircuitboardSaveData();
			__instance.InitialiseSaveData(ref savedData);
			__result = savedData;
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), "InitialiseSaveData")]
	private static void CircuitboardInitialiseSaveDataPostfix(Circuitboard __instance, ref ThingSaveData savedData) {
		if (savedData is SignageCircuitboardSaveData data) {
			CircuitboardBase board = __instance.GetComponent<CircuitboardBase>();
			if (board != null) {
				data.SignagePayload = board.SerializePayload() ?? string.Empty;
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.DeserializeSave))]
	private static void CircuitboardDeserializeSavePostfix(Circuitboard __instance, ThingSaveData saveData) {
		if (saveData is SignageCircuitboardSaveData data) {
			CircuitboardBase board = __instance.GetComponent<CircuitboardBase>();
			if (board != null) {
				board.DeserializePayload(data.SignagePayload);
				if (!GameManager.IsBatchMode) {
					board.RefreshAfterExternalUpdate();
				}
			}
		}
	}

	// --- IC10 direct Console logic support for Signage circuitboards ---
	// Console overrides CanLogicRead(LogicType) and GetLogicValue(LogicType) and short-circuits
	// LogicType.Setting before calling base, so those two must patch Console directly.
	// These callbacks can run on background simulation threads, so we use TryGetForMotherboard
	// instead of Unity's main-thread-only GetComponent<T>().

	private static CircuitboardBase GetHostedBoard(Computer computer) =>
		computer != null && computer.CurrentMotherboard != null && CircuitboardBase.TryGetForMotherboard(computer.CurrentMotherboard, out CircuitboardBase board)
			? board
			: null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Console), nameof(Console.CanLogicRead), typeof(LogicType))]
	private static bool ConsoleCanLogicReadPrefix(Console __instance, LogicType logicType, ref bool __result) {
		CircuitboardBase board = GetHostedBoard(__instance);
		if (board != null && board.CanLogicRead(logicType)) {
			__result = true;
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.CanLogicWrite), typeof(LogicType))]
	private static bool DeviceCanLogicWritePrefix(Device __instance, LogicType logicType, ref bool __result) {
		if (__instance is Console console) {
			CircuitboardBase board = GetHostedBoard(console);
			if (board != null && board.CanLogicWrite(logicType)) {
				__result = true;
				return false;
			}
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Console), nameof(Console.GetLogicValue), typeof(LogicType))]
	private static bool ConsoleGetLogicValuePrefix(Console __instance, LogicType logicType, ref double __result) {
		CircuitboardBase board = GetHostedBoard(__instance);
		if (board != null && board.CanLogicRead(logicType)) {
			__result = board.GetLogicValue(logicType);
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.SetLogicValue), typeof(LogicType), typeof(double))]
	private static bool DeviceSetLogicValuePrefix(Device __instance, LogicType logicType, double value) {
		if (__instance is Console console) {
			CircuitboardBase board = GetHostedBoard(console);
			if (board != null && board.SetLogicValue(logicType, value)) {
				return false;
			}
		}
		return true;
	}

	// --- Presence sensor forwarding to InfopointCircuitboard ---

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
