// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Signage.Circuitboards;
using Signage.Doors;
using Signage.Patches;
using Signage.Pictures;
using Signage.Signs;
using Signage.Tape;
using Stationeers.ModKit;

namespace Signage.Networking;

/// <summary>
/// Single-pass snapshot of all active world objects carrying Signage join-sync state.
/// </summary>
internal sealed class JoinStateSnapshot {
	/// <summary>Active signs and strip labels.</summary>
	internal readonly List<(long id, SignController controller)> Signs = new();

	/// <summary>Active tape strips and tape rolls with custom colour channels.</summary>
	internal readonly List<(long id, ITapeColourChannels tape)> Tapes = new();

	/// <summary>Active picture frames and decals.</summary>
	internal readonly List<(long id, PictureFrameController frame)> Frames = new();

	/// <summary>Active Signage circuitboards.</summary>
	internal readonly List<(long id, CircuitboardBase board)> Boards = new();

	/// <summary>Active two-sided door label states.</summary>
	internal readonly List<(long id, DoorLabelState state)> Doors = new();

	/// <summary>Active door hazard tape overlay states.</summary>
	internal readonly List<(long id, DoorHazardState state)> DoorHazards = new();

	/// <summary>Collects all active Signage targets in a single pass over world objects.</summary>
	internal static JoinStateSnapshot CollectActiveTargets() {
		var snapshot = new JoinStateSnapshot();
		foreach (Thing thing in OcclusionManager.AllThings.Active()) {
			if (!thing.IsAlive() || thing.ReferenceId <= 0 || thing.IsCursor) continue;
			snapshot.Classify(thing);
		}
		return snapshot;
	}

	private void Classify(Thing thing) {
		if (thing.TryGetComponent(out SignController signCtrl)) {
			Signs.Add((thing.ReferenceId, signCtrl));
		}
		if (thing.TryGetComponent(out ITapeColourChannels tapeChannels)) {
			Tapes.Add((thing.ReferenceId, tapeChannels));
		}
		if (thing is PictureFrame && thing.TryGetComponent(out PictureFrameController frameCtrl)) {
			Frames.Add((thing.ReferenceId, frameCtrl));
		}
		if (thing is Circuitboard && thing.TryGetComponent(out CircuitboardBase boardCtrl)) {
			Boards.Add((thing.ReferenceId, boardCtrl));
		}
		if (thing is Door door) {
			if (DoorLabelText.IsTwoSided(door)) {
				Doors.Add((door.ReferenceId, DoorSideLabels.Get(door)));
			}
			DoorHazardState hazard = DoorHazardOverlay.Get(door);
			if (!hazard.IsEmpty) {
				DoorHazards.Add((door.ReferenceId, hazard));
			}
		}
	}
}

/// <summary>
/// Per-category binary join-suffix readers and writers for tape channels, picture frames,
/// circuitboards, two-sided door labels, and door hazard tape overlays.
/// </summary>
internal static class JoinStateBlocks {
	private const int MaxBoardPayloadLength = 128 * 1024;

	/// <summary>Writes all active tape strip and tape roll colour/phosphor channels to the join stream.</summary>
	internal static void WriteTapes(RocketBinaryWriter writer, List<(long id, ITapeColourChannels tape)> tapes) {
		writer.WriteInt32(tapes.Count);
		for (int i = 0; i < tapes.Count; i++) {
			writer.WriteInt64(tapes[i].id);
			writer.WriteInt32(tapes[i].tape.SecondaryColorIndex);
			writer.WriteByte((byte)tapes[i].tape.PrimaryPhosphor);
			writer.WriteByte((byte)tapes[i].tape.SecondaryPhosphor);
		}
	}

	/// <summary>Reads and applies tape colour/phosphor channels from the join stream.</summary>
	internal static bool ReadTapes(RocketBinaryReader reader) {
		int count = reader.ReadInt32();
		if (count < 0 || count > SignageJoinStateSerializer.MaxJoinEntries) return false;
		for (int i = 0; i < count; i++) {
			long id = reader.ReadInt64();
			int secondaryColor = reader.ReadInt32();
			byte p1 = reader.ReadByte();
			byte p2 = reader.ReadByte();
			if (ThingLifetime.TryFindAlive(id, out Thing thing) && thing.TryGetComponent(out ITapeColourChannels target)) {
				TapePatches.ApplySavedChannels(target, secondaryColor, p1, p2);
			}
		}
		return true;
	}

	/// <summary>Writes all active picture frame and decal selections to the join stream.</summary>
	internal static void WriteFrames(RocketBinaryWriter writer, List<(long id, PictureFrameController frame)> frames) {
		writer.WriteInt32(frames.Count);
		for (int i = 0; i < frames.Count; i++) {
			writer.WriteInt64(frames[i].id);
			writer.WriteByte((byte)frames[i].frame.SourceKind);
			writer.WriteString(frames[i].frame.ImageHash ?? string.Empty);
			writer.WriteSingle(frames[i].frame.DecalScale);
		}
	}

	/// <summary>Reads and applies picture frame and decal selections from the join stream.</summary>
	internal static bool ReadFrames(RocketBinaryReader reader) {
		int count = reader.ReadInt32();
		if (count < 0 || count > SignageJoinStateSerializer.MaxJoinEntries) return false;
		for (int i = 0; i < count; i++) {
			long id = reader.ReadInt64();
			PictureSourceKind kind = PictureSanitiser.SanitizeSourceKind(reader.ReadByte());
			string hash = PictureFrameController.SanitizeImageHash(kind, reader.ReadString());
			float decalScale = reader.ReadSingle();
			if (ThingLifetime.TryFindAlive(id, out PictureFrame pf) && pf.TryGetComponent(out PictureFrameController controller)) {
				controller.SourceKind = kind;
				controller.ImageHash = hash;
				controller.DecalScale = controller.IsDecal ? PictureDecalVisuals.ClampScale(decalScale) : 1f;
				if (kind == PictureSourceKind.CustomBlob || kind == PictureSourceKind.ModArtwork || controller.IsDecal) {
					controller.ApplyCurrentPicture();
				}
			}
		}
		return true;
	}

	/// <summary>Writes all active Signage circuitboard payloads to the join stream.</summary>
	internal static void WriteBoards(RocketBinaryWriter writer, List<(long id, CircuitboardBase board)> boards) =>
		BoardJoinStateBlock.Write(writer, boards);

	/// <summary>Reads and applies Signage circuitboard payloads from the join stream.</summary>
	internal static bool ReadBoards(RocketBinaryReader reader) =>
		BoardJoinStateBlock.Read(reader, MaxBoardPayloadLength);

	/// <summary>Writes all two-sided door label states to the join stream.</summary>
	internal static void WriteDoors(RocketBinaryWriter writer, List<(long id, DoorLabelState state)> doors) {
		writer.WriteInt32(doors.Count);
		for (int i = 0; i < doors.Count; i++) {
			DoorLabelState state = doors[i].state;
			writer.WriteInt64(doors[i].id);
			writer.WriteString(state.Front ?? string.Empty);
			writer.WriteString(state.Back ?? string.Empty);
			writer.WriteByte((byte)state.FrontKind);
			writer.WriteByte((byte)state.BackKind);
			writer.WriteString(state.FrontIconKey ?? string.Empty);
			writer.WriteString(state.BackIconKey ?? string.Empty);
		}
	}

	/// <summary>Reads and applies two-sided door label states from the join stream.</summary>
	internal static bool ReadDoors(RocketBinaryReader reader) {
		int count = reader.ReadInt32();
		if (count < 0 || count > SignageJoinStateSerializer.MaxJoinEntries) return false;
		for (int i = 0; i < count; i++) {
			long id = reader.ReadInt64();
			DoorLabelState state = new() {
				Front = reader.ReadString(),
				Back = reader.ReadString(),
				FrontKind = (DoorLabelKind)reader.ReadByte(),
				BackKind = (DoorLabelKind)reader.ReadByte(),
				FrontIconKey = reader.ReadString(),
				BackIconKey = reader.ReadString()
			};
			if (ThingLifetime.TryFindAlive(id, out Door door) && DoorLabelText.IsTwoSided(door)) {
				DoorSideLabels.Set(door, state, broadcast: false);
			}
		}
		return true;
	}

	/// <summary>Writes active door Hazard Tape overlay states to the join stream.</summary>
	internal static void WriteDoorHazards(RocketBinaryWriter writer, List<(long id, DoorHazardState state)> hazards) {
		var pairs = new List<KeyValuePair<long, DoorHazardState>>(hazards.Count);
		for (int i = 0; i < hazards.Count; i++) {
			pairs.Add(new KeyValuePair<long, DoorHazardState>(hazards[i].id, hazards[i].state));
		}
		BinaryIoHelper.WriteIdStringPairs(writer, pairs, static s => s.Encode());
	}

	/// <summary>Reads and applies door Hazard Tape overlay states from the join stream.</summary>
	internal static void ReadDoorHazards(RocketBinaryReader reader) {
		BinaryIoHelper.ReadIdStringPairs(reader, maxAllowed: 32768, static (id, encoded) => {
			if (ThingLifetime.TryFindAlive(id, out Door door)
				&& DoorHazardOverlay.IsSupported(door)
				&& DoorHazardState.TryDecode(encoded, out DoorHazardState state)) {
				DoorHazardOverlay.Set(door, state, broadcast: false);
			}
		});
	}
}

/// <summary>Serialises and restores Signage circuitboard join-state blocks.</summary>
internal static class BoardJoinStateBlock {
	internal static void Write(RocketBinaryWriter writer, List<(long id, CircuitboardBase board)> boards) {
		BinaryIoHelper.WriteBoundedList(writer, boards, SignageJoinStateSerializer.MaxJoinEntries, static (w, entry) => {
			w.WriteInt64(entry.id);
			w.WriteString(entry.board.SerializePayload() ?? string.Empty);
		});
	}

	internal static bool Read(RocketBinaryReader reader, int maxPayloadLength) {
		return BinaryIoHelper.ReadIdStringPairs(reader, SignageJoinStateSerializer.MaxJoinEntries, (id, payload) => {
			if (payload.Length > maxPayloadLength) return;
			if (ThingLifetime.TryFindAlive(id, out Circuitboard cb) && cb.TryGetComponent(out CircuitboardBase board)) {
				board.DeserializePayload(payload);
				if (!GameManager.IsBatchMode) {
					board.RefreshAfterExternalUpdate();
				}
			}
		});
	}
}
