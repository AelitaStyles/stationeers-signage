// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using LaunchPadBooster.Networking;
using Signage.Doors;

namespace Signage.Networking.Messages;

/// <summary>Network message carrying the back label, per-side display kinds, and icon keys of a two-sided door.</summary>
public sealed class DoorLabelsMessage : INetworkMessage {
	public long ThingId;
	public string Back = string.Empty;
	public byte FrontKind;
	public byte BackKind;
	public string FrontIconKey = string.Empty;
	public string BackIconKey = string.Empty;

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteString(Back ?? string.Empty);
		writer.WriteByte(FrontKind);
		writer.WriteByte(BackKind);
		writer.WriteString(FrontIconKey ?? string.Empty);
		writer.WriteString(BackIconKey ?? string.Empty);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		Back = reader.ReadString() ?? string.Empty;
		FrontKind = reader.ReadByte();
		BackKind = reader.ReadByte();
		FrontIconKey = reader.ReadString() ?? string.Empty;
		BackIconKey = reader.ReadString() ?? string.Empty;
	}

	/// <inheritdoc />
	public void Process(long hostId) {
		Door door = Thing.Find<Door>(ThingId);
		if (!DoorLabelText.IsTwoSided(door)) {
			return;
		}

		DoorSideLabels.Set(door, new DoorLabelState {
			Back = Back,
			FrontKind = (DoorLabelKind)FrontKind,
			BackKind = (DoorLabelKind)BackKind,
			FrontIconKey = FrontIconKey,
			BackIconKey = BackIconKey
		}, broadcast: false);
		if (NetworkManager.IsServer) {
			SignageNetwork.SendDoorLabels(door, exceptHostId: hostId);
		}
	}
}
