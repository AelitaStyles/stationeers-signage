// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;
using Signage.Compat;
using Signage.Doors;
using Signage.Patches;
using Signage.Pictures;
using Signage.Signs;
using Signage.Tape;
using Stationeers.ModKit;

namespace Signage.Networking;

/// <summary>
/// Consolidated <see cref="IJoinSuffixSerializer"/> syncing all per-<see cref="Thing"/> Signage
/// state (signs, strip labels, tape channels, picture frames/decals, circuitboards, and two-sided
/// door labels) in a single mod-owned block after vanilla world join deserialisation.
/// </summary>
internal sealed class SignageJoinStateSerializer : IJoinSuffixSerializer {
	private const byte WireVersion = 1;

	/// <inheritdoc />
	public void SerializeJoinSuffix(RocketBinaryWriter writer) {
		List<(long id, SignController controller)> signs = new();
		List<(long id, ITapeColorChannels tape)> tapes = new();
		List<(long id, PictureFrameController frame)> frames = new();
		List<(long id, CircuitboardBase board)> boards = new();
		List<(long id, DoorLabelState state)> doors = new();

		CollectActiveTargets(signs, tapes, frames, boards, doors);

		writer.WriteByte(WireVersion);
		WriteSigns(writer, signs);
		JoinStateBlocks.WriteTapes(writer, tapes);
		JoinStateBlocks.WriteFrames(writer, frames);
		JoinStateBlocks.WriteBoards(writer, boards);
		JoinStateBlocks.WriteDoors(writer, doors);
	}

	/// <inheritdoc />
	public void DeserializeJoinSuffix(RocketBinaryReader reader) {
		byte version = reader.ReadByte();
		if (version != WireVersion) {
			SignagePlugin.Log?.LogWarning($"Unsupported Signage join-suffix wire version {version} (expected {WireVersion}).");
			return;
		}

		ReadSigns(reader);
		JoinStateBlocks.ReadTapes(reader);
		JoinStateBlocks.ReadFrames(reader);
		JoinStateBlocks.ReadBoards(reader);
		JoinStateBlocks.ReadDoors(reader);
	}

	private static void CollectActiveTargets(
		List<(long id, SignController controller)> signs,
		List<(long id, ITapeColorChannels tape)> tapes,
		List<(long id, PictureFrameController frame)> frames,
		List<(long id, CircuitboardBase board)> boards,
		List<(long id, DoorLabelState state)> doors
	) {
		foreach (Thing thing in OcclusionManager.AllThings.Active()) {
			if (!thing.IsAlive() || thing.ReferenceId <= 0 || thing.IsCursor) continue;
			ClassifyThing(thing, signs, tapes, frames, boards, doors);
		}
	}

	private static void ClassifyThing(
		Thing thing,
		List<(long id, SignController controller)> signs,
		List<(long id, ITapeColorChannels tape)> tapes,
		List<(long id, PictureFrameController frame)> frames,
		List<(long id, CircuitboardBase board)> boards,
		List<(long id, DoorLabelState state)> doors
	) {
		if (thing.TryGetComponent(out SignController signCtrl)) {
			signs.Add((thing.ReferenceId, signCtrl));
		}
		if (thing.TryGetComponent(out ITapeColorChannels tapeChannels)) {
			tapes.Add((thing.ReferenceId, tapeChannels));
		}
		if (thing is PictureFrame && thing.TryGetComponent(out PictureFrameController frameCtrl)) {
			frames.Add((thing.ReferenceId, frameCtrl));
		}
		if (thing is Circuitboard && thing.TryGetComponent(out CircuitboardBase boardCtrl)) {
			boards.Add((thing.ReferenceId, boardCtrl));
		}
		if (thing is Door door && DoorLabelText.IsTwoSided(door)) {
			doors.Add((door.ReferenceId, DoorSideLabels.Get(door)));
		}
	}

	private static void WriteSigns(RocketBinaryWriter writer, List<(long id, SignController controller)> signs) {
		writer.WriteInt32(signs.Count);
		for (int i = 0; i < signs.Count; i++) {
			writer.WriteInt64(signs[i].id);
			SignSerialization.WriteJoinStream(signs[i].controller, writer);
		}
	}

	private static void ReadSigns(RocketBinaryReader reader) {
		int count = reader.ReadInt32();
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
	}

	private static SignController ResolveOrAttachSignController(Thing thing) {
		if (!thing.IsAlive()) return null;
		if (thing.TryGetComponent(out SignController controller)) return controller;
		if (thing is not Structure structure) return null;

		if (ModularConsoleCompat.IsModularLabel(structure)) {
			return SignPatches.AttachStripLabel(structure, ModularConsoleCompat.TextTextureField, force: true);
		}
		if (LabelSurfaceRegistry.IsRegistered(structure)
			|| structure is Label
			|| CableLabelsCompat.IsCableLabel(structure)) {
			return SignPatches.AttachStripLabel(structure, force: true);
		}
		return null;
	}
}
