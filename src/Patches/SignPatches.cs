// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Compat;
using Signage.Signs;
using Signage.Tape;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Routes vanilla Sign, Label (Pipe Label), Device, and Thing lifecycle, backlit power,
/// save/load, and join-sync hooks to <see cref="SignController"/>.
/// </summary>
[HarmonyPatch]
public static class SignPatches {
	// --- Vanilla Signs ---

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Sign), nameof(Sign.Awake))]
	private static void SignAwakePostfix(Sign __instance) =>
		__instance.GetComponent<SignController>()?.OnSignAwake(__instance);

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Sign), "ChangeText")]
	private static bool SignChangeTextPrefix(Sign __instance) =>
		__instance.GetComponent<SignController>() == null && __instance.GetComponent<TapeStrip>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Sign), nameof(Sign.RedrawTextTexture))]
	private static bool SignRedrawTextTexturePrefix(Sign __instance) =>
		__instance.GetComponent<SignController>() == null && __instance.GetComponent<TapeStrip>() == null;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Sign), "Draw")]
	private static bool SignDrawPrefix(Sign __instance, ref IEnumerator __result) {
		if (__instance.GetComponent<SignController>() != null || __instance.GetComponent<TapeStrip>() != null) {
			__result = EmptyCoroutine();
			return false;
		}
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Sign), nameof(Sign.OnRenamed))]
	private static bool SignOnRenamedPrefix(Sign __instance) => HandleOnRenamed(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Sign), nameof(Sign.OnFinishedThingSync))]
	private static void SignOnFinishedThingSyncPostfix(Sign __instance) => HandleOnFinishedThingSync(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Sign), nameof(Sign.DeserializeSave))]
	private static void SignDeserializeSavePostfix(Sign __instance, ThingSaveData savedData) =>
		HandleDeserializeSave(__instance, savedData);

	// --- Vanilla Pipe Labels ---

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Label), nameof(Label.Awake))]
	private static void LabelAwakePostfix(Label __instance) =>
		AttachStripLabel(__instance);

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), nameof(Label.ChangeText))]
	private static bool LabelChangeTextPrefix() => false;

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), "RedrawTextTexture")]
	private static bool LabelRedrawTextTexturePrefix() => false;

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), "SetupCamera")]
	private static bool LabelSetupCameraPrefix() {
		if (CursorManager.Instance?.TextCamera != null) {
			CursorManager.Instance.TextCamera.gameObject.SetActive(false);
		}
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), "Draw")]
	private static bool LabelDrawPrefix(ref IEnumerator __result) {
		__result = EmptyCoroutine();
		return false;
	}

	internal static IEnumerator EmptyCoroutine() {
		yield break;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Label), nameof(Label.OnRenamed))]
	private static bool LabelOnRenamedPrefix(Label __instance) => HandleOnRenamed(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Label), nameof(Label.OnFinishedThingSync))]
	private static void LabelOnFinishedThingSyncPostfix(Label __instance) => HandleOnFinishedThingSync(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Label), nameof(Label.DeserializeSave))]
	private static void LabelDeserializeSavePostfix(Label __instance, ThingSaveData savedData) =>
		HandleDeserializeSave(__instance, savedData);

	// --- Shared Sign / Pipe Label / Cable Label / Modular Label helpers ---

	/// <summary>
	/// Attaches and initialises a strip-label <see cref="SignController"/> on a Pipe Label,
	/// Cable Label, or Modular Consoles label plate, releasing any vanilla/modded RenderTexture safely.
	/// </summary>
	internal static SignController AttachStripLabel(Structure structure, FieldInfo textTextureField = null, bool force = false) {
		if (structure == null) return null;
		if (!force && WorldSetting.Current == null && GameManager.GameState == GameState.None) return null;
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) {
			controller = structure.gameObject.AddComponent<SignController>();
			controller.LayoutMode = SignLayoutMode.StripLabel;
			controller.MountMode = SignMountMode.Flat;
			controller.LightingMode = SignLightingMode.Standard;
		}
		RenderTexture existingRt = null;
		if (structure is Label pipeLabel && pipeLabel._textTexture != null) {
			existingRt = pipeLabel._textTexture;
			pipeLabel._textTexture = null;
		} else if (textTextureField?.GetValue(structure) is RenderTexture reflectedRt) {
			textTextureField.SetValue(structure, null);
			existingRt = reflectedRt;
		}
		if (existingRt != null) {
			// Defer destruction slightly so any third-party mod (e.g. Modular Console's TextQueue)
			// that already queued this RenderTexture in Awake finishes rendering offscreen
			// instead of hitting a null targetTexture and flashing onto the main viewport.
			Object.Destroy(existingRt, 10f);
		}
		controller.OnSignAwake(structure);
		return controller;
	}

	internal static bool HandleOnRenamed(Structure owner) {
		if (owner == null) return true;
		SignController controller = owner.GetComponent<SignController>();
		if (controller == null) return true;

		controller.FrontFace.Text = owner.DisplayName ?? string.Empty;
		controller.RefreshVisuals();
		return false;
	}

	internal static void HandleOnFinishedThingSync(Structure owner) {
		if (owner == null) return;
		SignController controller = owner.GetComponent<SignController>();
		if (controller == null) return;

		if (!controller.IsIconSign && !controller.IsFlagSign && !controller.IsPictureSign && !controller.IsStationSign && !controller.IsStripLabel) {
			controller.FrontFace.Text = owner.DisplayName ?? string.Empty;
		}
		controller.RefreshVisuals();
	}

	internal static void HandleDeserializeSave(Device device, ThingSaveData savedData) {
		if (device == null) return;
		SignController controller = device.GetComponent<SignController>();
		if (controller == null) return;

		if (savedData is SignSaveData data) {
			SignSerialization.ReadFromSaveData(controller, data);
			controller.RefreshVisuals();
		} else if (!controller.IsIconSign && !controller.IsFlagSign && !controller.IsPictureSign && !controller.IsStationSign) {
			controller.FrontFace.Text = device.DisplayName ?? string.Empty;
			controller.RefreshVisuals();
		}
	}

	// --- Paint refresh ---

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(int), typeof(bool) })]
	private static void SetCustomColorIntPostfix(Thing __instance) => RefreshOnColorChange(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(bool) })]
	private static void SetCustomColorBoolPostfix(Thing __instance) => RefreshOnColorChange(__instance);

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(ColorSwatch) })]
	private static void SetCustomColorSwatchPostfix(Thing __instance) => RefreshOnColorChange(__instance);

	private static void RefreshOnColorChange(Thing thing) {
		if (thing is Structure) {
			thing.GetComponent<SignController>()?.RefreshVisuals();
		}
	}

	// --- Backlit power & internal backup battery ---
	// These callbacks run on background power/atmospherics threads, so we use SignController.TryGetForDevice
	// instead of Unity's main-thread-only GetComponent<T>().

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

	// --- Save / Load & Multiplayer Join Sync ---

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.SerializeSave))]
	private static bool SerializeSavePrefix(Structure __instance, ref ThingSaveData __result) {
		if (__instance is Device && !ModularConsoleCompat.IsModularLabel(__instance) && __instance.GetComponent<SignController>() != null) {
			ThingSaveData savedData = new SignSaveData();
			__instance.InitialiseSaveData(ref savedData);
			__result = savedData;
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.InitialiseSaveData))]
	private static void InitialiseSaveDataPostfix(Structure __instance, ref ThingSaveData savedData) {
		if (__instance is Device && !ModularConsoleCompat.IsModularLabel(__instance) && savedData is SignSaveData data) {
			SignController controller = __instance.GetComponent<SignController>();
			if (controller != null) {
				SignSerialization.WriteToSaveData(controller, data);
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SerializeOnJoin))]
	private static void SerializeOnJoinPostfix(Thing __instance, RocketBinaryWriter writer) {
		if (__instance is Device && !ModularConsoleCompat.IsModularLabel(__instance)) {
			SignController controller = __instance.GetComponent<SignController>();
			if (controller != null) {
				SignSerialization.WriteJoinStream(controller, writer);
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.DeserializeOnJoin))]
	private static void DeserializeOnJoinPostfix(Thing __instance, RocketBinaryReader reader) {
		if (__instance is Device device && !ModularConsoleCompat.IsModularLabel(device)) {
			SignController controller = device.GetComponent<SignController>();
			if (controller == null && (device is Label || CableLabelsCompat.IsCableLabel(device))) {
				AttachStripLabel(device, force: true);
				controller = device.GetComponent<SignController>();
			}
			if (controller != null) {
				SignSerialization.ReadJoinStream(controller, reader);
				controller.RefreshVisuals();
			}
		}
	}
}
