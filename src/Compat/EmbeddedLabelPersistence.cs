// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Signage.Patches;
using Signage.Signs;
using Stationeers.ModKit;

namespace Signage.Compat;

/// <summary>
/// Shared persistence and multiplayer join-sync helpers for third-party label structures
/// (Modular Consoles Reloaded and <see cref="LabelSurfaceRegistry"/>) that store Signage state
/// inside a hidden <see cref="InteractableState"/> entry in <c>world.xml</c>.
/// </summary>
internal static class EmbeddedLabelPersistence {
	private const string EmbeddedStatePrefix = "Signage.Label.v1:";

	/// <summary>
	/// Serialises <paramref name="controller"/> into a base64-encoded <see cref="SignSaveData"/>
	/// entry appended to <paramref name="target"/>'s <c>States</c> list.
	/// </summary>
	public static void WriteSaveState(ThingSaveData target, SignController controller, string contextLabel) {
		if (target == null || controller == null) return;
		SignSaveData data = new();
		SignSerialization.WriteToSaveData(controller, data);
		ThingStatePersistence.WriteXml(
			target,
			EmbeddedStatePrefix,
			data,
			msg => SignagePlugin.Log?.LogWarning($"[{contextLabel}] {msg}")
		);
	}

	/// <summary>
	/// Reads an embedded <see cref="SignSaveData"/> entry from <paramref name="source"/> if present.
	/// </summary>
	public static bool TryReadSaveState(ThingSaveData source, out SignSaveData data, string contextLabel) =>
		ThingStatePersistence.TryReadXml(
			source,
			EmbeddedStatePrefix,
			out data,
			msg => SignagePlugin.Log?.LogWarning($"[{contextLabel}] {msg}")
		);
}
