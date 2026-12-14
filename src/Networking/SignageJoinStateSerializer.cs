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

		foreach (Thing thing in OcclusionManager.AllThings.Active()) {
			if (!thing.IsAlive() || thing.ReferenceId <= 0 || thing.IsCursor) {
				continue;
			}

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

		writer.WriteByte(WireVersion);

		writer.WriteInt32(signs.Count);
		for (int i = 0; i < signs.Count; i++) {
			writer.WriteInt64(signs[i].id);
			SignSerialization.WriteJoinStream(signs[i].controller, writer);
		}

		writer.WriteInt32(tapes.Count);
		for (int i = 0; i < tapes.Count; i++) {
			writer.WriteInt64(tapes[i].id);
			writer.WriteInt32(tapes[i].tape.SecondaryColorIndex);
			writer.WriteByte((byte)tapes[i].tape.PrimaryPhosphor);
			writer.WriteByte((byte)tapes[i].tape.SecondaryPhosphor);
		}

		writer.WriteInt32(frames.Count);
		for (int i = 0; i < frames.Count; i++) {
			writer.WriteInt64(frames[i].id);
			writer.WriteByte((byte)frames[i].frame.SourceKind);
			writer.WriteString(frames[i].frame.ImageHash ?? string.Empty);
			writer.WriteSingle(frames[i].frame.DecalScale);
		}

		writer.WriteInt32(boards.Count);
		for (int i = 0; i < boards.Count; i++) {
			writer.WriteInt64(boards[i].id);
			writer.WriteString(boards[i].board.SerializePayload() ?? string.Empty);
		}

		writer.WriteInt32(doors.Count);
		for (int i = 0; i < doors.Count; i++) {
			DoorLabelState state = doors[i].state;
			writer.WriteInt64(doors[i].id);
			writer.WriteString(state.Back ?? string.Empty);
			writer.WriteByte((byte)state.FrontKind);
			writer.WriteByte((byte)state.BackKind);
			writer.WriteString(state.FrontIconKey ?? string.Empty);
			writer.WriteString(state.BackIconKey ?? string.Empty);
		}
	}

	/// <inheritdoc />
	public void DeserializeJoinSuffix(RocketBinaryReader reader) {
		byte version = reader.ReadByte();
		if (version != WireVersion) {
			SignagePlugin.Log?.LogWarning($"Unsupported Signage join-suffix wire version {version} (expected {WireVersion}).");
			return;
		}

		int signCount = reader.ReadInt32();
		for (int i = 0; i < signCount; i++) {
			long id = reader.ReadInt64();
			Thing thing = Thing.Find<Thing>(id);
			SignController controller = ResolveOrAttachSignController(thing);
			if (controller != null) {
				SignSerialization.ReadJoinStream(controller, reader);
				controller.RefreshVisuals();
			} else {
				SignSerialization.SkipJoinStream(reader);
			}
		}

		int tapeCount = reader.ReadInt32();
		for (int i = 0; i < tapeCount; i++) {
			long id = reader.ReadInt64();
			int secondaryColor = reader.ReadInt32();
			byte p1 = reader.ReadByte();
			byte p2 = reader.ReadByte();
			Thing thing = Thing.Find<Thing>(id);
			if (thing.IsAlive() && thing.TryGetComponent(out ITapeColorChannels target)) {
				TapePatches.ApplySavedChannels(target, secondaryColor, p1, p2);
			}
		}

		int frameCount = reader.ReadInt32();
		for (int i = 0; i < frameCount; i++) {
			long id = reader.ReadInt64();
			PictureSourceKind kind = PictureSanitizer.SanitizeSourceKind(reader.ReadByte());
			string hash = reader.ReadString() ?? string.Empty;
			float decalScale = reader.ReadSingle();
			PictureFrame pf = Thing.Find<PictureFrame>(id);
			if (pf.IsAlive() && pf.TryGetComponent(out PictureFrameController controller)) {
				controller.SourceKind = kind;
				controller.ImageHash = hash;
				controller.DecalScale = DecalVisuals.ClampScale(decalScale);
				if (kind == PictureSourceKind.CustomBlob
					|| kind == PictureSourceKind.ModArtwork
					|| controller.IsDecal) {
					controller.ApplyCurrentPicture();
				}
			}
		}

		int boardCount = reader.ReadInt32();
		for (int i = 0; i < boardCount; i++) {
			long id = reader.ReadInt64();
			string payload = reader.ReadString() ?? string.Empty;
			Circuitboard cb = Thing.Find<Circuitboard>(id);
			if (cb.IsAlive() && cb.TryGetComponent(out CircuitboardBase board)) {
				board.DeserializePayload(payload);
				if (!GameManager.IsBatchMode) {
					board.RefreshAfterExternalUpdate();
				}
			}
		}

		int doorCount = reader.ReadInt32();
		for (int i = 0; i < doorCount; i++) {
			long id = reader.ReadInt64();
			DoorLabelState state = new() {
				Back = reader.ReadString(),
				FrontKind = (DoorLabelKind)reader.ReadByte(),
				BackKind = (DoorLabelKind)reader.ReadByte(),
				FrontIconKey = reader.ReadString(),
				BackIconKey = reader.ReadString()
			};
			Door door = Thing.Find<Door>(id);
			if (door.IsAlive() && DoorLabelText.IsTwoSided(door)) {
				DoorSideLabels.Set(door, state, broadcast: false);
			}
		}
	}

	private static SignController ResolveOrAttachSignController(Thing thing) {
		if (!thing.IsAlive()) {
			return null;
		}
		if (thing.TryGetComponent(out SignController controller)) {
			return controller;
		}
		if (thing is Structure structure) {
			if (ModularConsoleCompat.IsModularLabel(structure)) {
				return SignPatches.AttachStripLabel(structure, ModularConsoleCompat.TextTextureField, force: true);
			}
			if (LabelSurfaceRegistry.IsRegistered(structure)
				|| structure is Label
				|| CableLabelsCompat.IsCableLabel(structure)) {
				return SignPatches.AttachStripLabel(structure, force: true);
			}
		}
		return null;
	}
}
