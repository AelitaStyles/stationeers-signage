// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using LaunchPadBooster.Networking;
using Signage.Compat;
using Signage.Patches;
using Signage.Signs;
using Stationeers.ModKit;

namespace Signage.Networking;

/// <summary>
/// Consolidated <see cref="IJoinSuffixSerializer"/> syncing all per-<see cref="Thing"/> Signage
/// state (signs, strip labels, tape channels, picture frames/decals, circuitboards, two-sided
/// door labels, and door hazard tape overlays) in a single mod-owned block after vanilla world join deserialisation.
/// </summary>
internal sealed class SignageJoinStateSerializer : IJoinSuffixSerializer {
	private const byte WireVersion = 5;
	internal const int MaxJoinEntries = 65536;

	/// <inheritdoc />
	public void SerializeJoinSuffix(RocketBinaryWriter writer) {
		JoinStateSnapshot snapshot = JoinStateSnapshot.CollectActiveTargets();

		writer.WriteByte(WireVersion);
		WriteSigns(writer, snapshot.Signs);
		JoinStateBlocks.WriteTapes(writer, snapshot.Tapes);
		JoinStateBlocks.WriteFrames(writer, snapshot.Frames);
		JoinStateBlocks.WriteBoards(writer, snapshot.Boards);
		JoinStateBlocks.WriteDoors(writer, snapshot.Doors);
		JoinStateBlocks.WriteDoorHazards(writer, snapshot.DoorHazards);
	}

	/// <inheritdoc />
	public void DeserializeJoinSuffix(RocketBinaryReader reader) {
		byte version = reader.ReadByte();
		if (version != WireVersion) {
			SignagePlugin.Log?.LogWarning($"Unsupported Signage join-suffix wire version {version} (expected {WireVersion}).");
			return;
		}

		if (!ReadSigns(reader)
			|| !JoinStateBlocks.ReadTapes(reader)
			|| !JoinStateBlocks.ReadFrames(reader)
			|| !JoinStateBlocks.ReadBoards(reader)
			|| !JoinStateBlocks.ReadDoors(reader)) {
			SignagePlugin.Log?.LogWarning("Aborted Signage join-suffix deserialisation after invalid block entry count.");
			return;
		}
		JoinStateBlocks.ReadDoorHazards(reader);
	}

	private static void WriteSigns(RocketBinaryWriter writer, List<(long id, SignController controller)> signs) {
		writer.WriteInt32(signs.Count);
		for (int i = 0; i < signs.Count; i++) {
			writer.WriteInt64(signs[i].id);
			SignSerialization.WriteJoinStream(signs[i].controller, writer);
		}
	}

	private static bool ReadSigns(RocketBinaryReader reader) {
		int count = reader.ReadInt32();
		if (count < 0 || count > MaxJoinEntries) return false;
		for (int i = 0; i < count; i++) {
			long id = reader.ReadInt64();
			SignController controller = ThingLifetime.TryFindAlive(id, out Thing thing)
				? ResolveOrAttachSignController(thing)
				: null;
			if (controller != null) {
				SignSerialization.ReadJoinStream(controller, reader);
				controller.RefreshVisuals();
			} else {
				SignSerialization.SkipJoinStream(reader);
			}
		}
		return true;
	}

	/// <summary>Returns an existing <see cref="SignController"/> or attaches one to a supported strip-label host.</summary>
	internal static SignController ResolveOrAttachSignController(Thing thing) {
		if (!thing.IsAlive()) return null;
		if (thing.TryGetComponent(out SignController controller)) return controller;
		if (thing is not Structure structure) return null;

		if (ModularConsoleCompat.IsModularLabel(structure)) {
			return SignPatches.AttachStripLabel(structure, ModularConsoleCompat.TextTextureField, force: true);
		}
		if (LabelSurfaceRegistry.IsRegistered(structure)) {
			SignLayoutMode mode = LabelSurfaceRegistry.IsBanner(structure) ? SignLayoutMode.Banner : SignLayoutMode.StripLabel;
			return SignPatches.AttachStripLabel(structure, force: true, layoutMode: mode);
		}
		if (structure is Label || CableLabelsCompat.IsCableLabel(structure)) {
			return SignPatches.AttachStripLabel(structure, force: true);
		}
		return null;
	}
}
