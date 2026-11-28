using System;
using System.Collections;
using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Patches;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency soft-compatibility bridge for the optional Cable Labels mod (CableLabels.dll).
/// Discovers CableLabels.CableLabel at runtime and wires it into Signage's strip-label pipeline.
/// </summary>
public static class CableLabelsCompat {
	private static bool _installed;
	private static Type _cableLabelType;
	private static FieldInfo _meshRendererField;
	private static FieldInfo _materialLabelIndexField;
	private static FieldInfo _textTextureField;

	/// <summary>
	/// Returns true if obj is an instance of CableLabels.CableLabel.
	/// </summary>
	public static bool IsCableLabel(object obj) =>
		obj != null && _cableLabelType != null && _cableLabelType.IsInstanceOfType(obj);

	/// <summary>
	/// Extracts the label MeshRenderer and material index from a CableLabel instance via reflection.
	/// </summary>
	public static bool TryGetLabelSurface(Device device, out MeshRenderer meshRenderer, out int materialIndex) {
		meshRenderer = null;
		materialIndex = -1;
		if (!IsCableLabel(device) || _meshRendererField == null || _materialLabelIndexField == null) {
			return false;
		}
		meshRenderer = _meshRendererField.GetValue(device) as MeshRenderer;
		materialIndex = (int)_materialLabelIndexField.GetValue(device);
		return meshRenderer != null && materialIndex >= 0;
	}

	/// <summary>
	/// Installs Harmony patches on CableLabels.CableLabel if the mod is loaded. Safe to call repeatedly.
	/// </summary>
	public static void TryInstall(Harmony harmony) {
		if (_installed || harmony == null) return;

		Type targetType = AccessTools.TypeByName("CableLabels.CableLabel");
		if (targetType == null) return;

		_cableLabelType = targetType;
		_meshRendererField = AccessTools.Field(targetType, "MeshRenderer");
		_materialLabelIndexField = AccessTools.Field(targetType, "materialLabelIndex");
		_textTextureField = AccessTools.Field(targetType, "_textTexture");

		try {
			PatchIfFound(harmony, AccessTools.Method(targetType, "Awake"), postfix: nameof(CableLabelAwakePostfix));
			PatchIfFound(harmony, AccessTools.Method(targetType, "ChangeText", new[] { typeof(string) }), prefix: nameof(CableLabelChangeTextPrefix));
			PatchIfFound(harmony, AccessTools.Method(targetType, "Draw", new[] { typeof(string) }), prefix: nameof(CableLabelDrawPrefix));
			PatchIfFound(harmony, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(CableLabelOnRenamedPrefix));
			PatchIfFound(harmony, AccessTools.Method(targetType, "OnFinishedThingSync"), postfix: nameof(CableLabelOnFinishedSyncPostfix));
			PatchIfFound(harmony, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(CableLabelDeserializeSavePostfix));

			_installed = true;
			SignagePlugin.Log?.LogInfo("Cable Labels mod detected — enabled enhanced CableLabel support.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to patch CableLabels.CableLabel: {ex}");
		}
	}

	private static void PatchIfFound(Harmony harmony, MethodInfo target, string prefix = null, string postfix = null) {
		if (target == null) return;
		HarmonyMethod pre = prefix != null ? new HarmonyMethod(typeof(CableLabelsCompat), prefix) : null;
		HarmonyMethod post = postfix != null ? new HarmonyMethod(typeof(CableLabelsCompat), postfix) : null;
		harmony.Patch(target, prefix: pre, postfix: post);
	}

	private static void CableLabelAwakePostfix(Device __instance) =>
		SignPatches.AttachStripLabel(__instance, _textTextureField);

	private static bool CableLabelChangeTextPrefix() => false;

	private static bool CableLabelDrawPrefix(ref IEnumerator __result) {
		__result = SignPatches.EmptyCoroutine();
		return false;
	}

	private static bool CableLabelOnRenamedPrefix(Device __instance) =>
		SignPatches.HandleOnRenamed(__instance);

	private static void CableLabelOnFinishedSyncPostfix(Device __instance) =>
		SignPatches.HandleOnFinishedThingSync(__instance);

	private static void CableLabelDeserializeSavePostfix(Device __instance, ThingSaveData savedData) =>
		SignPatches.HandleDeserializeSave(__instance, savedData);
}
