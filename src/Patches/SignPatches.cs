// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Serialization;
using HarmonyLib;
using LaunchPadBooster.Utils;
using Signage.Compat;
using Signage.Prefabs;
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
	private static void SignAwakePostfix(Sign __instance) {
		if (__instance.TryGetComponent(out SignController controller)) controller.OnSignAwake(__instance);
	}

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
	[SuppressMessage("SonarAnalyzer.CSharp", "S3400", Justification = "Harmony prefix method signature requires returning bool.")]
	private static bool LabelChangeTextPrefix() => false;

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), "RedrawTextTexture")]
	[SuppressMessage("SonarAnalyzer.CSharp", "S3400", Justification = "Harmony prefix method signature requires returning bool.")]
	private static bool LabelRedrawTextTexturePrefix() => false;

	[HarmonyPrefix]
	[HarmonyPriority(Priority.First)]
	[HarmonyPatch(typeof(Label), "SetupCamera")]
	private static bool LabelSetupCameraPrefix() {
		if (CursorManager.Instance != null && CursorManager.Instance.TextCamera != null) {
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

	/// <summary>Returns an empty coroutine used to suppress vanilla <see cref="Label"/> redraws.</summary>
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
	/// Attaches and initialises a strip-label or banner <see cref="SignController"/> on a Pipe Label,
	/// Cable Label, Modular Consoles label plate, or third-party banner structure, releasing any
	/// vanilla/modded RenderTexture safely.
	/// </summary>
	internal static SignController AttachStripLabel(
		Structure structure,
		FieldInfo textTextureField = null,
		bool force = false,
		SignLayoutMode layoutMode = SignLayoutMode.StripLabel
	) {
		if (structure == null) return null;
		if (!force && WorldSetting.Current == null && GameManager.GameState == GameState.None) return null;

		SignController controller = GetOrCreateStripController(structure, layoutMode);
		ReleaseExistingRenderTexture(structure, textTextureField);
		controller.OnSignAwake(structure);
		return controller;
	}

	private static SignController GetOrCreateStripController(Structure structure, SignLayoutMode layoutMode) {
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) {
			controller = structure.gameObject.AddComponent<SignController>();
			controller.LayoutMode = layoutMode;
			controller.MountMode = SignMountMode.Flat;
			controller.LightingMode = SignLightingMode.Standard;
		}
		return controller;
	}

	private static void ReleaseExistingRenderTexture(Structure structure, FieldInfo textTextureField) {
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
	}

	/// <summary>Updates front-face text and refreshes visuals when a sign or strip label is renamed externally.</summary>
	internal static bool HandleOnRenamed(Structure owner) => SignRenameSyncHelper.HandleOnRenamed(owner);

	/// <summary>Refreshes sign visuals after multiplayer Thing sync completes.</summary>
	internal static void HandleOnFinishedThingSync(Structure owner) => SignRenameSyncHelper.HandleOnFinishedThingSync(owner);

	/// <summary>Restores saved sign state onto <paramref name="device"/>'s <see cref="SignController"/>.</summary>
	internal static void HandleDeserializeSave(Device device, ThingSaveData savedData) =>
		SignRenameSyncHelper.HandleDeserializeSave(device, savedData);
}

/// <summary>
/// Helpers for reconciling <c>Thing.CustomName</c>, <see cref="SignSaveData"/>, and rich
/// <see cref="SignFaceState.Text"/> across renames, joins, and saves.
/// </summary>
internal static class SignRenameSyncHelper {
	/// <summary>Updates front-face text and refreshes visuals unless the rename is a stripped echo of rich text.</summary>
	internal static bool HandleOnRenamed(Structure owner) {
		if (owner == null || !owner.TryGetComponent(out SignController controller)) return true;

		string incoming = owner.DisplayName ?? string.Empty;
		if (!ShouldPreserveRichFrontText(owner, controller, incoming)) {
			controller.FrontFace.Text = incoming;
		}
		controller.RefreshVisuals();
		return false;
	}

	/// <summary>Migrates legacy plain-sign custom names if needed and refreshes visuals after MP Thing sync.</summary>
	internal static void HandleOnFinishedThingSync(Structure owner) {
		if (owner == null || !owner.TryGetComponent(out SignController controller)) return;

		TryMigrateLegacyPlainSignName(owner, controller);
		controller.RefreshVisuals();
	}

	/// <summary>Restores <see cref="SignSaveData"/> or migrates legacy <c>CustomName</c> text on save load.</summary>
	internal static void HandleDeserializeSave(Device device, ThingSaveData savedData) {
		if (device == null || !device.TryGetComponent(out SignController controller)) return;

		if (savedData is SignSaveData data) {
			SignSerialization.ReadFromSaveData(controller, data);
			TryMigrateLegacyPlainSignName(device, controller);
			controller.RefreshVisuals();
			return;
		}
		if (IsStandardFlatSign(controller) || controller.IsStripLabel) {
			controller.FrontFace.Text = device.DisplayName ?? string.Empty;
			controller.RefreshVisuals();
		}
	}

	private static void TryMigrateLegacyPlainSignName(Structure owner, SignController controller) {
		if (!IsStandardFlatSign(controller) || SignSerialization.HasVisibleFaceContent(controller.FrontFace)) {
			return;
		}
		if (!string.IsNullOrEmpty(owner.CustomName) && !IsPrefabFallbackName(owner, owner.CustomName)) {
			controller.FrontFace.Text = owner.CustomName;
		}
	}

	private static bool ShouldPreserveRichFrontText(Structure owner, SignController controller, string incomingName) {
		if (SignSerialization.HasVisibleFaceContent(controller.FrontFace)) {
			if (!IsStandardFlatSign(controller)) {
				return !string.IsNullOrEmpty(controller.FrontFace.Text);
			}
			string stripped = SignMarkdown.StripToPlainName(controller.FrontFace.Text);
			if (string.Equals(stripped, incomingName, System.StringComparison.Ordinal)) {
				return true;
			}
			return string.IsNullOrEmpty(controller.FrontFace.Text);
		}
		return IsPrefabFallbackName(owner, incomingName);
	}

	private static bool IsStandardFlatSign(SignController controller) =>
		!controller.IsFlagSign && controller.LayoutMode is SignLayoutMode.Text1x1 or SignLayoutMode.Text2x1;

	private static bool IsPrefabFallbackName(Structure owner, string candidate) {
		string fallback = owner.SourcePrefab != null ? owner.SourcePrefab.DisplayName : owner.PrefabName;
		return string.Equals(fallback ?? string.Empty, candidate ?? string.Empty, System.StringComparison.Ordinal);
	}
}

/// <summary>
/// Lifecycle and embedded <c>world.xml</c> persistence hooks for Signage's freestanding banner flags
/// (<see cref="BannerFlagSurface"/>).
/// </summary>
[HarmonyPatch]
internal static class BannerFlagPatches {
	[HarmonyPostfix]
	[HarmonyPatch(typeof(SmallGrid), nameof(SmallGrid.Awake))]
	private static void AwakePostfix(SmallGrid __instance) {
		if (__instance != null
			&& __instance.TryGetComponent(out BannerFlagSurface _)
			&& __instance.TryGetComponent(out SignController controller)) {
			controller.OnSignAwake(__instance);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.SerializeSave))]
	private static void SerializeSavePostfix(Structure __instance, ref ThingSaveData __result) {
		if (__instance == null
			|| __result == null
			|| __instance.IsCursor
			|| __instance.GetComponent<BannerFlagSurface>() == null) {
			return;
		}
		EmbeddedLabelPersistence.WriteSaveState(__result, __instance.GetComponent<SignController>(), "banner flag");
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.DeserializeSave))]
	private static void DeserializeSavePostfix(Structure __instance, ThingSaveData savedData) {
		if (__instance == null || __instance.GetComponent<BannerFlagSurface>() == null) {
			return;
		}
		SignController controller = __instance.GetComponent<SignController>();
		if (controller == null) {
			return;
		}
		if (EmbeddedLabelPersistence.TryReadSaveState(savedData, out SignSaveData embedded, "banner flag")) {
			SignSerialization.ReadFromSaveData(controller, embedded);
		} else {
			controller.FrontPicture = SignController.NoPictureState;
		}
		controller.RefreshVisuals();
	}
}

/// <summary>
/// Harmony patches for sign/label custom colour refresh and <see cref="SignSaveData"/> persistence.
/// </summary>
[HarmonyPatch]
internal static class SignSaveAndColorPatches {
	internal static void RefreshOnColorChange(Thing thing) {
		if (thing is Structure && thing.TryGetComponent(out SignController controller)) {
			controller.RefreshVisuals();
		}
	}

	private static bool UsesEmbeddedPersistence(Thing thing) =>
		ModularConsoleCompat.IsModularLabel(thing) || LabelSurfaceRegistry.IsRegistered(thing);

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.SerializeSave))]
	private static bool SerializeSavePrefix(Structure __instance, ref ThingSaveData __result) {
		if (__instance is Device && !UsesEmbeddedPersistence(__instance) && __instance.GetComponent<SignController>() != null) {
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
		if (__instance is Device && !UsesEmbeddedPersistence(__instance) && savedData is SignSaveData data) {
			SignController controller = __instance.GetComponent<SignController>();
			if (controller != null) {
				SignSerialization.WriteToSaveData(controller, data);
			}
		}
	}
}

/// <summary>
/// Silently upgrades retired Signage sign and decal prefab names in XML saves before <see cref="Prefab.Find(string)"/>.
/// </summary>
[HarmonyPatch]
internal static class SignSaveMigrationPatches {
	[HarmonyTargetMethod]
	private static MethodBase TargetMethod() =>
		ReflectionUtils.Method(() => XmlSaveLoad.Load((ThingSaveData)null, false));

	[HarmonyPrefix]
	private static void LoadPrefix(ThingSaveData thingData) {
		if (thingData == null || string.IsNullOrEmpty(thingData.PrefabName)) return;

		int decalAspect = thingData is SignSaveData signData ? signData.DecalAspect : -1;
		string upgraded = SignLegacyMigration.ResolveUpgradedPrefabName(thingData.PrefabName, decalAspect);
		if (!string.Equals(upgraded, thingData.PrefabName, System.StringComparison.Ordinal)) {
			thingData.PrefabName = upgraded;
		}
	}
}
