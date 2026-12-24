// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Serialization;
using HarmonyLib;
using Signage.Patches;
using Signage.Signs;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency soft-compatibility bridge for Modular Consoles Reloaded (ModularConsoleReloaded.dll).
/// Enhances StructureConsoleLabel plates with Signage's icon/arrow/text/hazard/phosphor pipeline while
/// persisting state inside each label's own save record (an unused InteractableState entry, which the game
/// and Modular Consoles ignore) so it travels in world.xml. Legacy per-save sidecar files are still read.
/// </summary>
public static class ModularConsoleCompat {
	private static bool _installed;
	private static Type _labelType;
	private static FieldInfo _meshRendererField;
	private static FieldInfo _materialLabelIndexField;
	private static FieldInfo _textTextureField;
	private static MethodInfo _updateLabelTextMethod;

	/// <summary>True while a Modular label's Awake runs; its initial text render is suppressed (main thread only).</summary>
	private static bool _inLabelAwake;

	/// <summary>
	/// Clears tracked Modular Console labels and cached sidecar entries on world unload.
	/// </summary>
	internal static void ClearSessionState() => ModularLabelSidecarMigration.ClearSessionState();

	/// <summary>
	/// Clears session state and cached reflection handles on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		ClearSessionState();
		_inLabelAwake = false;
		_installed = false;
		_labelType = null;
		_meshRendererField = null;
		_materialLabelIndexField = null;
		_textTextureField = null;
		_updateLabelTextMethod = null;
	}

	/// <summary>
	/// Returns true if obj is an instance of modularconsolemod.StructureConsoleLabel.
	/// </summary>
	public static bool IsModularLabel(object obj) =>
		obj != null && _labelType != null && _labelType.IsInstanceOfType(obj);

	/// <summary>
	/// Extracts the label MeshRenderer and material index from a StructureConsoleLabel via reflection.
	/// </summary>
	public static bool TryGetLabelSurface(Structure structure, out MeshRenderer meshRenderer, out int materialIndex) {
		meshRenderer = null;
		materialIndex = -1;
		if (!IsModularLabel(structure) || _meshRendererField == null || _materialLabelIndexField == null) {
			return false;
		}
		meshRenderer = _meshRendererField.GetValue(structure) as MeshRenderer;
		materialIndex = (int)_materialLabelIndexField.GetValue(structure);
		return meshRenderer != null && materialIndex >= 0;
	}

	/// <summary>
	/// Measures the physical width-to-height aspect ratio of a Modular Console label plate from its
	/// mesh bounds (CPU-readable even on GPU-only meshes).
	/// </summary>
	public static bool TryGetLabelAspect(Structure structure, out float aspect) {
		aspect = 1f;
		return TryGetLabelSurface(structure, out MeshRenderer mr, out _)
			&& ModularLabelAspectHelper.TryGetAspect(mr, out aspect);
	}

	/// <summary>
	/// Installs Harmony patches on modularconsolemod.StructureConsoleLabel if Modular Consoles Reloaded is loaded.
	/// </summary>
	public static void TryInstall(Harmony harmony) {
		if (_installed || harmony == null) return;

		if (!SoftModCompat.TryFindType("modularconsolemod.StructureConsoleLabel", out Type targetType)) return;

		_labelType = targetType;
		_meshRendererField = AccessTools.Field(targetType, "MeshRenderer");
		_materialLabelIndexField = AccessTools.Field(targetType, "materialLabelIndex");
		_textTextureField = AccessTools.Field(targetType, "_textTexture");
		_updateLabelTextMethod = AccessTools.DeclaredMethod(targetType, "UpdateLabelText");

		try {
			Type holder = typeof(ModularConsoleCompat);
			Action<string> warn = msg => SignagePlugin.Log?.LogWarning(msg);
			SoftModCompat.TryPatch(
				harmony,
				holder,
				AccessTools.Method(targetType, "Awake"),
				prefix: nameof(ModularLabelAwakePrefix),
				postfix: nameof(ModularLabelAwakePostfix),
				finalizer: nameof(ModularLabelAwakeFinalizer),
				logWarning: warn
			);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.DeclaredMethod(targetType, "UpdateLabelText"), prefix: nameof(ModularLabelUpdateTextPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(ModularLabelOnRenamedPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(ModularLabelDeserializeSavePostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "SerializeSave", Type.EmptyTypes), postfix: nameof(ModularLabelSerializeSavePostfix), logWarning: warn);

			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData)), postfix: nameof(DeleteMigratedSidecarPostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.LoadWorld)), prefix: nameof(LoadSidecarPrefix), logWarning: warn);

			_installed = true;
			SignagePlugin.Log?.LogInfo("Modular Consoles Reloaded detected: enabled label plate support.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to patch modularconsolemod.StructureConsoleLabel: {ex}");
		}
	}

	private static void ModularLabelAwakePrefix() => _inLabelAwake = true;

	private static void ModularLabelAwakeFinalizer() => _inLabelAwake = false;

	private static void ModularLabelAwakePostfix(Thing __instance) {
		_inLabelAwake = false;
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return;
		SignController controller = SignPatches.AttachStripLabel(structure, _textTextureField);
		if (controller == null && !structure.IsCursor) {
			// Signage could not take over this plate; let Modular Consoles draw its name after all.
			_updateLabelTextMethod?.Invoke(structure, null);
		}
	}

	/// <summary>
	/// Suppresses Modular Consoles' own text rendering only when Signage owns the plate, so a label whose
	/// controller failed to attach still shows its name instead of going blank.
	/// </summary>
	private static bool ModularLabelUpdateTextPrefix(Thing __instance) =>
		!_inLabelAwake && (!IsModularLabel(__instance) || __instance.GetComponent<SignController>() == null);

	private static bool ModularLabelOnRenamedPrefix(Thing __instance) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return true;
		return SignPatches.HandleOnRenamed(structure);
	}

	/// <summary>
	/// Appends Signage's label state to the label's own save record as a hidden InteractableState entry.
	/// </summary>
	private static void ModularLabelSerializeSavePostfix(Thing __instance, ref ThingSaveData __result) {
		if (!IsModularLabel(__instance) || __result == null || __instance.IsCursor) return;
		EmbeddedLabelPersistence.WriteSaveState(__result, __instance.GetComponent<SignController>(), "Modular label");
	}

	private static void ModularLabelDeserializeSavePostfix(Thing __instance, ThingSaveData __0) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return;
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) return;

		if (EmbeddedLabelPersistence.TryReadSaveState(__0, out SignSaveData embedded, "Modular label")) {
			SignSerialization.ReadFromSaveData(controller, embedded);
		} else if (ModularLabelSidecarMigration.TryConsume(structure.ReferenceId, out SignSaveData saved)) {
			// Legacy sidecar entry: consume it. The next world save embeds this state in world.xml.
			SignSerialization.ReadFromSaveData(controller, saved);
		} else {
			controller.FrontFace.Text = structure.CustomName ?? structure.DisplayName ?? string.Empty;
		}
		controller.RefreshVisuals();
	}

	internal static FieldInfo TextTextureField => _textTextureField;

	private static void LoadSidecarPrefix() => ModularLabelSidecarMigration.LoadSidecar();

	private static void DeleteMigratedSidecarPostfix() => ModularLabelSidecarMigration.DeleteMigratedSidecar();
}

/// <summary>
/// Resolves physical UV aspect ratios for Modular Consoles Reloaded label plates.
/// </summary>
internal static class ModularLabelAspectHelper {
	private static readonly Dictionary<string, float> MeasuredFaceAspects = new(StringComparer.Ordinal) {
		["LabelPlate"] = 0.853f,
		["LabelPlate2"] = 2.323f,
		["LabelPlate3"] = 3.967f,
		["LabelPlate4"] = 5.61f,
		["LabelPlate5"] = 7.254f,
		["LabelPlate2x2"] = 0.899f,
		["LabelPlate3x2"] = 1.486f,
		["LabelPlate4x2"] = 2.077f,
		["LabelPlate6x2"] = 2.668f,
		["LabelPlate8x2"] = 3.259f,
		["LabelPlate12x2"] = 4.442f,
		["LabelPlate3x3"] = 0.905f,
		["LabelPlate4x4"] = 0.91f,
		["LabelPlate5x5"] = 0.913f,
		["LabelPlate6x6"] = 0.914f
	};

	/// <summary>Resolves the display width-to-height aspect ratio of a Modular Consoles label plate renderer.</summary>
	internal static bool TryGetAspect(MeshRenderer mr, out float aspect) {
		aspect = 1f;
		MeshFilter mf = mr.GetComponent<MeshFilter>();
		Mesh mesh = mf != null ? mf.sharedMesh : null;
		if (mesh == null) return false;

		if (MeasuredFaceAspects.TryGetValue(NormaliseMeshName(mesh.name), out float measured)) {
			aspect = measured;
			return true;
		}
		Vector3 s = mesh.bounds.size;
		float a = Mathf.Abs(s.x);
		float b = Mathf.Abs(s.y);
		float c = Mathf.Abs(s.z);
		if (b > a) (a, b) = (b, a);
		if (c > a) (a, c) = (c, a);
		if (c > b) (b, c) = (c, b);
		if (b <= 0.0001f) return false;

		aspect = Mathf.Clamp(a / b, 0.5f, 8f);
		return true;
	}

	private static string NormaliseMeshName(string name) {
		if (string.IsNullOrEmpty(name)) return string.Empty;
		int dot = name.IndexOf('.');
		if (dot >= 0) name = name.Substring(0, dot);
		int space = name.IndexOf(' ');
		return space >= 0 ? name.Substring(0, space) : name;
	}
}
