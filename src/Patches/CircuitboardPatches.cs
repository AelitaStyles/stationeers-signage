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
	// --- Suppress cloned GasDisplay / vanilla DynamicGrid behaviours on Signage boards ---

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.SetFlag))]
	private static bool GasDisplaySetFlagPrefix(GasDisplay __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.OnThreadUpdate))]
	private static bool GasDisplayOnThreadUpdatePrefix(GasDisplay __instance) =>
		!CircuitboardBase.TryGetForMotherboard(__instance, out _);

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.UpdateEachFrame))]
	private static bool GasDisplayUpdateEachFramePrefix(GasDisplay __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.OnDeviceListChanged))]
	private static bool GasDisplayOnDeviceListChangedPrefix(GasDisplay __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.CanDeviceLink))]
	private static bool GasDisplayCanDeviceLinkPrefix(GasDisplay __instance, ref bool __result) {
		if (__instance.GetComponent<CircuitboardBase>() != null) {
			__result = false;
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.ButtonToggleMode))]
	private static bool GasDisplayButtonToggleModePrefix(GasDisplay __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.DeviceListChangeTask))]
	private static bool CircuitboardDeviceListChangeTaskPrefix(Circuitboard __instance, ref UniTask __result) {
		if (__instance.GetComponent<CircuitboardBase>() != null) {
			__result = UniTask.CompletedTask;
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.SetMainScreenVisibility))]
	private static bool CircuitboardSetMainScreenVisibilityPrefix(Circuitboard __instance) =>
		__instance.GetComponent<CircuitboardBase>() == null;

	// Signage circuitboards clone GasDisplay, so prevent vanilla GasDisplay boards from enslaving
	// Signage consoles (and vice versa) via GetType() equality in Circuitboard.IsEnslaveable.
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.IsEnslaveable))]
	private static bool CircuitboardIsEnslaveablePrefix(Circuitboard __instance, Console console, ref bool __result) {
		if (__instance.GetComponent<CircuitboardBase>() != null
			|| (console != null && console.CurrentMotherboard != null && console.CurrentMotherboard.GetComponent<CircuitboardBase>() != null)) {
			__result = false;
			return false;
		}
		return true;
	}

	// Signage circuitboards do not rely on vanilla LinkedDevices, so report operable / non-error
	// to keep the hosting Console's error indicator light off. Use TryGetForMotherboard since
	// status / error getters may be queried from background simulation threads.
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Motherboard), nameof(Motherboard.IsOperable), MethodType.Getter)]
	private static bool MotherboardIsOperablePrefix(Motherboard __instance, ref bool __result) {
		if (CircuitboardBase.TryGetForMotherboard(__instance, out _)) {
			__result = true;
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GasDisplay), nameof(GasDisplay.IsError), MethodType.Getter)]
	private static bool GasDisplayIsErrorPrefix(GasDisplay __instance, ref bool __result) {
		if (CircuitboardBase.TryGetForMotherboard(__instance, out _)) {
			__result = false;
			return false;
		}
		return true;
	}

	// --- Signage Circuitboard lifecycle ---
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.Awake))]
	private static void CircuitboardAwakePostfix(Circuitboard __instance) =>
		__instance.GetComponent<CircuitboardBase>()?.OnCircuitboardAwake(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Motherboard), nameof(Motherboard.OnInsertedToComputer))]
	private static void MotherboardOnInsertedToComputerPostfix(Motherboard __instance) =>
		__instance.GetComponent<CircuitboardBase>()?.ClearStaleConsoleError();

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Circuitboard), nameof(Circuitboard.SetMode))]
	private static void CircuitboardSetModePostfix(Circuitboard __instance, bool isNormal) =>
		__instance.GetComponent<CircuitboardBase>()?.HandleModeChanged(isNormal);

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

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SerializeOnJoin))]
	private static void CircuitboardSerializeOnJoinPostfix(Thing __instance, RocketBinaryWriter writer) {
		if (__instance is Circuitboard cb) {
			CircuitboardBase board = cb.GetComponent<CircuitboardBase>();
			if (board != null) {
				writer.WriteString(board.SerializePayload() ?? string.Empty);
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.DeserializeOnJoin))]
	private static void CircuitboardDeserializeOnJoinPostfix(Thing __instance, RocketBinaryReader reader) {
		if (__instance is Circuitboard cb) {
			CircuitboardBase board = cb.GetComponent<CircuitboardBase>();
			if (board != null) {
				string payload = reader.ReadString() ?? string.Empty;
				board.DeserializePayload(payload);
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
		computer?.CurrentMotherboard != null && CircuitboardBase.TryGetForMotherboard(computer.CurrentMotherboard, out CircuitboardBase board)
			? board
			: null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Console), nameof(Console.CanLogicRead), new[] { typeof(LogicType) })]
	private static bool ConsoleCanLogicReadPrefix(Console __instance, LogicType logicType, ref bool __result) {
		CircuitboardBase board = GetHostedBoard(__instance);
		if (board != null && board.CanLogicRead(logicType)) {
			__result = true;
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.CanLogicWrite), new[] { typeof(LogicType) })]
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
	[HarmonyPatch(typeof(Console), nameof(Console.GetLogicValue), new[] { typeof(LogicType) })]
	private static bool ConsoleGetLogicValuePrefix(Console __instance, LogicType logicType, ref double __result) {
		CircuitboardBase board = GetHostedBoard(__instance);
		if (board != null && board.CanLogicRead(logicType)) {
			__result = board.GetLogicValue(logicType);
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Device), nameof(Device.SetLogicValue), new[] { typeof(LogicType), typeof(double) })]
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
		var devices = __instance?.DataCable?.CableNetwork?.DataDeviceList;
		if (devices == null) return;
		foreach (Device dev in devices) {
			if (dev is Console console
				&& CircuitboardBase.TryGetForMotherboard(console.CurrentMotherboard, out CircuitboardBase board)) {
				board.OnLinkedSensorTriggered(__instance, isTriggered);
			}
		}
	}
}
