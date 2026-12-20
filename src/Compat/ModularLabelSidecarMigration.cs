// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Assets.Scripts.Serialization;
using Signage.Signs;

namespace Signage.Compat;

/// <summary>
/// Root XML container for legacy persisted Modular Console label sign configurations.
/// </summary>
[XmlRoot("SignageModularLabels")]
public sealed class ModularLabelSidecar {
	/// <summary>Persisted label entries keyed by structure reference ID.</summary>
	[XmlElement("Label")]
	public List<ModularLabelEntry> Entries { get; set; } = new();
}

/// <summary>
/// Single legacy Modular Console label entry keyed by structure <c>ReferenceId</c>.
/// </summary>
public sealed class ModularLabelEntry {
	/// <summary>Reference ID of the Modular Console label structure.</summary>
	[XmlAttribute]
	public long ReferenceId { get; set; }

	/// <summary>Saved sign state for this label.</summary>
	[XmlElement]
	public SignSaveData Data { get; set; }
}

/// <summary>
/// Reads legacy <c>signage_modular_labels.xml</c> sidecar files on load and deletes them after the first
/// world save embeds their data into <c>world.xml</c>.
/// </summary>
internal static class ModularLabelSidecarMigration {
	private const string SidecarFileName = "signage_modular_labels.xml";

	private static readonly Dictionary<long, SignSaveData> LoadedSidecarById = new();
	private static string _pendingSidecarPath;

	/// <summary>Clears loaded legacy sidecar entries and any pending migration path on world unload.</summary>
	internal static void ClearSessionState() {
		LoadedSidecarById.Clear();
		_pendingSidecarPath = null;
	}

	/// <summary>Consumes and removes the legacy sidecar save entry for <paramref name="referenceId"/>, if present.</summary>
	internal static bool TryConsume(long referenceId, out SignSaveData saved) {
		if (LoadedSidecarById.TryGetValue(referenceId, out saved) && saved != null) {
			LoadedSidecarById.Remove(referenceId);
			return true;
		}
		saved = null;
		return false;
	}

	/// <summary>Reads the legacy sidecar XML file from the current save directory when present.</summary>
	internal static void LoadSidecar() {
		LoadedSidecarById.Clear();
		string path = GetSidecarPath();
		if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
		_pendingSidecarPath = path;

		try {
			XmlSerializer ser = new(typeof(ModularLabelSidecar));
			using FileStream fs = File.OpenRead(path);
			if (ser.Deserialize(fs) is not ModularLabelSidecar sidecar || sidecar.Entries == null) return;
			for (int i = 0; i < sidecar.Entries.Count; i++) {
				ModularLabelEntry entry = sidecar.Entries[i];
				if (entry != null && entry.Data != null) {
					LoadedSidecarById[entry.ReferenceId] = entry.Data;
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to load {SidecarFileName}: {ex.Message}");
		}
	}

	/// <summary>Deletes the legacy sidecar file once its label data has been embedded in the world save.</summary>
	internal static void DeleteMigratedSidecar() {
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

	private static string GetSidecarPath() {
		XmlSaveLoad saveLoad = XmlSaveLoad.Instance;
		string dir = saveLoad != null ? saveLoad.CurrentWorldSave?.World?.DirectoryName : null;
		return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, SidecarFileName);
	}
}
