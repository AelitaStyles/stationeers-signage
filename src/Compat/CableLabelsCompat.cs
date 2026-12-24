// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Patches;
using Stationeers.ModKit;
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

		if (!SoftModCompat.TryFindType("CableLabels.CableLabel", out Type targetType)) return;

		_cableLabelType = targetType;
		_meshRendererField = AccessTools.Field(targetType, "MeshRenderer");
		_materialLabelIndexField = AccessTools.Field(targetType, "materialLabelIndex");
		_textTextureField = AccessTools.Field(targetType, "_textTexture");

		try {
			Type holder = typeof(CableLabelsCompat);
			Action<string> warn = msg => SignagePlugin.Log?.LogWarning(msg);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "Awake"), postfix: nameof(CableLabelAwakePostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.DeclaredMethod(targetType, "ChangeText", new[] { typeof(string) }), prefix: nameof(CableLabelChangeTextPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.DeclaredMethod(targetType, "Draw", new[] { typeof(string) }), prefix: nameof(CableLabelDrawPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(CableLabelOnRenamedPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "OnFinishedThingSync"), postfix: nameof(CableLabelOnFinishedSyncPostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(CableLabelDeserializeSavePostfix), logWarning: warn);

			_installed = true;
			SignagePlugin.Log?.LogInfo("Cable Labels detected: enabled CableLabel support.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to patch CableLabels.CableLabel: {ex}");
		}
	}

	/// <summary>Resets cached reflection handles on plugin teardown.</summary>
	internal static void Shutdown() {
		_installed = false;
		_cableLabelType = null;
		_meshRendererField = null;
		_materialLabelIndexField = null;
		_textTextureField = null;
	}

	private static void CableLabelAwakePostfix(Thing __instance) {
		if (!IsCableLabel(__instance) || __instance is not Device device) return;
		SignPatches.AttachStripLabel(device, _textTextureField);
	}

	[SuppressMessage("SonarAnalyzer.CSharp", "S3400", Justification = "Harmony prefix method signature requires returning bool.")]
	private static bool CableLabelChangeTextPrefix() => false;

	private static bool CableLabelDrawPrefix(ref IEnumerator __result) {
		__result = SignPatches.EmptyCoroutine();
		return false;
	}

	private static bool CableLabelOnRenamedPrefix(Thing __instance) {
		if (!IsCableLabel(__instance) || __instance is not Device device) return true;
		return SignPatches.HandleOnRenamed(device);
	}

	private static void CableLabelOnFinishedSyncPostfix(Thing __instance) {
		if (!IsCableLabel(__instance) || __instance is not Device device) return;
		SignPatches.HandleOnFinishedThingSync(device);
	}

	private static void CableLabelDeserializeSavePostfix(Thing __instance, ThingSaveData savedData) {
		if (!IsCableLabel(__instance) || __instance is not Device device) return;
		SignPatches.HandleDeserializeSave(device, savedData);
	}
}
