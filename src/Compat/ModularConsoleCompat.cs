// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Serialization;
using HarmonyLib;
using Signage.Patches;
using Signage.Signs;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency soft-compatibility bridge for Modular Consoles Reloaded (ModularConsoleReloaded.dll).
/// Enhances StructureConsoleLabel plates with Signage's icon/arrow/text/hazard/phosphor pipeline while
/// persisting state inside each label's own save record (an unused InteractableState entry, which the game
/// and Modular Consoles ignore) so it travels in world.xml. Legacy per-save sidecar files are still read.
/// </summary>
public static class ModularConsoleCompat {
	private const string SidecarFileName = "signage_modular_labels.xml";

	private static bool _installed;
	private static Type _labelType;
	private static FieldInfo _meshRendererField;
	private static FieldInfo _materialLabelIndexField;
	private static FieldInfo _textTextureField;

	private const string EmbeddedStatePrefix = "Signage.Label.v1:";
	private static XmlSerializer _embeddedSerializer;
	private static string _pendingSidecarPath;
	private static MethodInfo _updateLabelTextMethod;

	/// <summary>True while a Modular label's Awake runs; its initial text render is suppressed (main thread only).</summary>
	private static bool _inLabelAwake;
	private static readonly Dictionary<long, SignSaveData> LoadedSidecarById = new();

	/// <summary>
	/// Clears tracked Modular Console labels and cached sidecar entries on world unload.
	/// </summary>
	internal static void ClearSessionState() {
		LoadedSidecarById.Clear();
		_pendingSidecarPath = null;
	}

	/// <summary>
	/// Root XML container for persisted Modular Console label sign configurations.
	/// </summary>
	[XmlRoot("SignageModularLabels")]
	public sealed class ModularLabelSidecar {
		[XmlElement("Label")]
		public List<ModularLabelEntry> Entries = new();
	}

	/// <summary>
	/// Single Modular Console label entry keyed by structure <c>ReferenceId</c>.
	/// </summary>
	public sealed class ModularLabelEntry {
		[XmlAttribute]
		public long ReferenceId;

		[XmlElement]
		public SignSaveData Data;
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
	/// UV-space aspect ratios (|dP/du| / |dP/dv|) of each stock plate's label submesh, measured offline from
	/// modularconsolesreloaded.assets. The runtime meshes are not CPU-readable, and the whole-mesh bounding box
	/// misjudges the face (up to ~38% on 1xN plates), which stretched text and icons.
	/// </summary>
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

	/// <summary>Strips Blender-style numeric suffixes (e.g. "LabelPlate4x2.001") and instance markers from a mesh name.</summary>
	private static string NormaliseMeshName(string name) {
		if (string.IsNullOrEmpty(name)) return string.Empty;
		int dot = name.IndexOf('.');
		if (dot >= 0) name = name.Substring(0, dot);
		int space = name.IndexOf(' ');
		return space >= 0 ? name.Substring(0, space) : name;
	}

	/// <summary>
	/// Measures the physical width-to-height aspect ratio of a Modular Console label plate from its
	/// mesh bounds (CPU-readable even on GPU-only AssetBundle meshes).
	/// </summary>
	public static bool TryGetLabelAspect(Structure structure, out float aspect) {
		aspect = 1f;
		if (!TryGetLabelSurface(structure, out MeshRenderer mr, out _)) {
			return false;
		}
		MeshFilter mf = mr.GetComponent<MeshFilter>();
		Mesh mesh = mf != null ? mf.sharedMesh : null;
		if (mesh == null) {
			return false;
		}
		if (MeasuredFaceAspects.TryGetValue(NormaliseMeshName(mesh.name), out float measured)) {
			aspect = measured;
			return true;
		}
		Vector3 s = mesh.bounds.size;
		// Sort the 3 local-space extents descending: largest two are the plate's width and height, smallest is thickness.
		float a = Mathf.Abs(s.x);
		float b = Mathf.Abs(s.y);
		float c = Mathf.Abs(s.z);
		if (b > a) (a, b) = (b, a);
		if (c > a) (a, c) = (c, a);
		if (c > b) (b, c) = (c, b);
		if (b <= 0.0001f) {
			return false;
		}
		aspect = Mathf.Clamp(a / b, 0.5f, 8f);
		return true;
	}

	/// <summary>
	/// Installs Harmony patches on modularconsolemod.StructureConsoleLabel if Modular Consoles Reloaded is loaded.
	/// </summary>
	public static void TryInstall(Harmony harmony) {
		if (_installed || harmony == null) return;

		Type targetType = AccessTools.TypeByName("modularconsolemod.StructureConsoleLabel");
		if (targetType == null) return;

		_labelType = targetType;
		_meshRendererField = AccessTools.Field(targetType, "MeshRenderer");
		_materialLabelIndexField = AccessTools.Field(targetType, "materialLabelIndex");
		_textTextureField = AccessTools.Field(targetType, "_textTexture");
		_updateLabelTextMethod = AccessTools.DeclaredMethod(targetType, "UpdateLabelText");

		try {
			Type holder = typeof(ModularConsoleCompat);
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "Awake"), prefix: nameof(ModularLabelAwakePrefix), postfix: nameof(ModularLabelAwakePostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.DeclaredMethod(targetType, "UpdateLabelText"), prefix: nameof(ModularLabelUpdateTextPrefix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(ModularLabelOnRenamedPrefix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(ModularLabelDeserializeSavePostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "SerializeSave", Type.EmptyTypes), postfix: nameof(ModularLabelSerializeSavePostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "SerializeOnJoin", new[] { typeof(RocketBinaryWriter) }), postfix: nameof(ModularLabelSerializeOnJoinPostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "DeserializeOnJoin", new[] { typeof(RocketBinaryReader) }), postfix: nameof(ModularLabelDeserializeOnJoinPostfix));

			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData)), postfix: nameof(DeleteMigratedSidecarPostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.LoadWorld)), prefix: nameof(LoadSidecarPrefix));

			_installed = true;
			SignagePlugin.Log?.LogInfo("Modular Consoles Reloaded detected: enabled label plate support.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to patch modularconsolemod.StructureConsoleLabel: {ex}");
		}
	}

	private static void ModularLabelAwakePrefix() => _inLabelAwake = true;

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

	private static XmlSerializer EmbeddedSerializer => _embeddedSerializer ??= new XmlSerializer(typeof(SignSaveData));

	/// <summary>
	/// Appends Signage's label state to the label's own save record as a hidden InteractableState entry.
	/// </summary>
	private static void ModularLabelSerializeSavePostfix(Thing __instance, ref ThingSaveData __result) {
		if (!IsModularLabel(__instance) || __result == null || __instance.IsCursor) return;
		SignController controller = __instance.GetComponent<SignController>();
		if (controller == null) return;

		try {
			SignSaveData data = new();
			SignSerialization.WriteToSaveData(controller, data);
			using MemoryStream ms = new();
			EmbeddedSerializer.Serialize(ms, data);
			__result.States ??= new List<InteractableState>();
			__result.States.RemoveAll(s => s?.StateName != null && s.StateName.StartsWith(EmbeddedStatePrefix, StringComparison.Ordinal));
			__result.States.Add(new InteractableState {
				StateName = EmbeddedStatePrefix + Convert.ToBase64String(ms.ToArray()),
				State = 0
			});
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to embed Modular label state: {ex.Message}");
		}
	}

	private static bool TryReadEmbedded(ThingSaveData baseData, out SignSaveData data) {
		data = null;
		if (baseData?.States == null) return false;
		foreach (InteractableState state in baseData.States) {
			string name = state?.StateName;
			if (name == null || !name.StartsWith(EmbeddedStatePrefix, StringComparison.Ordinal)) continue;
			try {
				byte[] bytes = Convert.FromBase64String(name.Substring(EmbeddedStatePrefix.Length));
				using MemoryStream ms = new(bytes);
				data = EmbeddedSerializer.Deserialize(ms) as SignSaveData;
				return data != null;
			} catch (Exception ex) {
				SignagePlugin.Log?.LogWarning($"Failed to read embedded Modular label state: {ex.Message}");
				return false;
			}
		}
		return false;
	}

	private static void ModularLabelDeserializeSavePostfix(Thing __instance, ThingSaveData __0) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return;
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) return;

		if (TryReadEmbedded(__0, out SignSaveData embedded)) {
			SignSerialization.ReadFromSaveData(controller, embedded);
		} else if (LoadedSidecarById.TryGetValue(structure.ReferenceId, out SignSaveData saved) && saved != null) {
			// Legacy sidecar entry: consume it. The next world save embeds this state in world.xml.
			LoadedSidecarById.Remove(structure.ReferenceId);
			SignSerialization.ReadFromSaveData(controller, saved);
		} else {
			controller.FrontFace.Text = structure.CustomName ?? structure.DisplayName ?? string.Empty;
		}
		controller.RefreshVisuals();
	}

	private static void ModularLabelSerializeOnJoinPostfix(Thing __instance, RocketBinaryWriter writer) {
		if (!IsModularLabel(__instance)) return;
		SignController controller = __instance.GetComponent<SignController>();
		writer.WriteBoolean(controller != null);
		if (controller != null) {
			SignSerialization.WriteJoinStream(controller, writer);
		}
	}

	private static void ModularLabelDeserializeOnJoinPostfix(Thing __instance, RocketBinaryReader reader) {
		if (!IsModularLabel(__instance)) return;
		bool hasData = reader.ReadBoolean();
		if (!hasData) return;

		SignController controller = __instance.GetComponent<SignController>();
		if (controller == null && __instance is Structure structure) {
			controller = SignPatches.AttachStripLabel(structure, _textTextureField, force: true);
		}
		if (controller != null) {
			SignSerialization.ReadJoinStream(controller, reader);
			controller.RefreshVisuals();
		} else {
			SignSerialization.SkipJoinStream(reader);
		}
	}

	private static string GetSidecarPath() {
		string dir = XmlSaveLoad.Instance?.CurrentWorldSave?.World?.DirectoryName;
		return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, SidecarFileName);
	}

	private static void LoadSidecarPrefix() {
		LoadedSidecarById.Clear();
		string path = GetSidecarPath();
		if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
		_pendingSidecarPath = path;

		try {
			XmlSerializer ser = new(typeof(ModularLabelSidecar));
			using FileStream fs = File.OpenRead(path);
			if (ser.Deserialize(fs) is ModularLabelSidecar sidecar && sidecar.Entries != null) {
				foreach (ModularLabelEntry entry in sidecar.Entries) {
					if (entry != null && entry.Data != null) {
						LoadedSidecarById[entry.ReferenceId] = entry.Data;
					}
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to load {SidecarFileName}: {ex.Message}");
		}
	}

	/// <summary>
	/// After the first world save following a sidecar load, every surviving label has been re-serialised with
	/// embedded state, so the legacy file is deleted.
	/// </summary>
	private static void DeleteMigratedSidecarPostfix() {
		string path = _pendingSidecarPath;
		if (string.IsNullOrEmpty(path)) return;
		_pendingSidecarPath = null;
		try {
			if (!File.Exists(path)) return;
			File.Delete(path);
			SignagePlugin.Log?.LogInfo($"Migrated {SidecarFileName} into world save data.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to retire {SidecarFileName}: {ex.Message}");
		}
	}
}
