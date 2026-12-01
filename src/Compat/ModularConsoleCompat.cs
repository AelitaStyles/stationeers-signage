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
/// persisting state in a per-save XML sidecar so Modular Consoles' ConsoleLogicSaveData.Board is untouched.
/// </summary>
public static class ModularConsoleCompat {
	private const string SidecarFileName = "signage_modular_labels.xml";

	private static bool _installed;
	private static Type _labelType;
	private static FieldInfo _meshRendererField;
	private static FieldInfo _materialLabelIndexField;
	private static FieldInfo _textTextureField;

	private static readonly List<SignController> ActiveModularLabels = new();
	private static readonly Dictionary<long, SignSaveData> LoadedSidecarById = new();

	/// <summary>
	/// Clears tracked Modular Console labels and cached sidecar entries on world unload.
	/// </summary>
	internal static void ClearSessionState() {
		ActiveModularLabels.Clear();
		LoadedSidecarById.Clear();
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

		try {
			Type holder = typeof(ModularConsoleCompat);
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "Awake"), postfix: nameof(ModularLabelAwakePostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.DeclaredMethod(targetType, "UpdateLabelText"), prefix: nameof(ModularLabelUpdateTextPrefix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(ModularLabelOnRenamedPrefix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(ModularLabelDeserializeSavePostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "SerializeOnJoin", new[] { typeof(RocketBinaryWriter) }), postfix: nameof(ModularLabelSerializeOnJoinPostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(targetType, "DeserializeOnJoin", new[] { typeof(RocketBinaryReader) }), postfix: nameof(ModularLabelDeserializeOnJoinPostfix));

			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.GetWorldData)), postfix: nameof(SaveSidecarPostfix));
			CompatPatchUtility.PatchIfFound(harmony, holder, AccessTools.Method(typeof(XmlSaveLoad), nameof(XmlSaveLoad.LoadWorld)), prefix: nameof(LoadSidecarPrefix));

			_installed = true;
			SignagePlugin.Log?.LogInfo("Modular Consoles Reloaded detected: enabled label plate support.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to patch modularconsolemod.StructureConsoleLabel: {ex}");
		}
	}

	private static void ModularLabelAwakePostfix(Thing __instance) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return;
		SignController controller = SignPatches.AttachStripLabel(structure, _textTextureField);
		if (controller != null && !structure.IsCursor && !ActiveModularLabels.Contains(controller)) {
			ActiveModularLabels.Add(controller);
		}
	}

	private static bool ModularLabelUpdateTextPrefix() => false;

	private static bool ModularLabelOnRenamedPrefix(Thing __instance) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return true;
		return SignPatches.HandleOnRenamed(structure);
	}

	private static void ModularLabelDeserializeSavePostfix(Thing __instance) {
		if (!IsModularLabel(__instance) || __instance is not Structure structure) return;
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) return;

		if (LoadedSidecarById.TryGetValue(structure.ReferenceId, out SignSaveData saved) && saved != null) {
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
			if (controller != null && !structure.IsCursor && !ActiveModularLabels.Contains(controller)) {
				ActiveModularLabels.Add(controller);
			}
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
		ActiveModularLabels.Clear();
		string path = GetSidecarPath();
		if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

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

	private static void SaveSidecarPostfix() {
		string path = GetSidecarPath();
		if (string.IsNullOrEmpty(path)) return;

		try {
			ModularLabelSidecar sidecar = new();
			for (int i = ActiveModularLabels.Count - 1; i >= 0; i--) {
				SignController sc = ActiveModularLabels[i];
				if (sc == null || sc.OwnerStructure == null || sc.OwnerStructure.BeingDestroyed || sc.OwnerStructure.IsCursor) {
					ActiveModularLabels.RemoveAt(i);
					continue;
				}
				SignSaveData data = new();
				SignSerialization.WriteToSaveData(sc, data);
				sidecar.Entries.Add(new ModularLabelEntry {
					ReferenceId = sc.OwnerStructure.ReferenceId,
					Data = data
				});
			}

			if (sidecar.Entries.Count == 0) {
				if (File.Exists(path)) File.Delete(path);
				return;
			}

			string tmp = path + ".tmp";
			XmlSerializer ser = new(typeof(ModularLabelSidecar));
			using (FileStream fs = File.Create(tmp)) {
				ser.Serialize(fs, sidecar);
			}
			if (File.Exists(path)) File.Delete(path);
			File.Move(tmp, path);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to save {SidecarFileName}: {ex.Message}");
		}
	}
}
