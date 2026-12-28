// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using LaunchPadBooster.Networking;
using Signage.Doors;
using Stationeers.ModKit;

namespace Signage.Networking.Messages;

/// <summary>Network message carrying the front/back Markdown text, per-side display kinds, and icon keys of a two-sided door.</summary>
public sealed class DoorLabelsMessage : INetworkMessage {
	/// <summary>Reference ID of the target door.</summary>
	public long ThingId { get; set; }

	/// <summary>Front-side Markdown text (empty falls back to <c>Door.DisplayName</c>).</summary>
	public string Front { get; set; } = string.Empty;

	/// <summary>Back-side text override (empty repeats the front).</summary>
	public string Back { get; set; } = string.Empty;

	/// <summary>Front-side <see cref="DoorLabelKind"/> value.</summary>
	public byte FrontKind { get; set; }

	/// <summary>Back-side <see cref="DoorLabelKind"/> value.</summary>
	public byte BackKind { get; set; }

	/// <summary>Front-side icon key when showing an icon.</summary>
	public string FrontIconKey { get; set; } = string.Empty;

	/// <summary>Back-side icon key when showing an icon.</summary>
	public string BackIconKey { get; set; } = string.Empty;

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteString(Front ?? string.Empty);
		writer.WriteString(Back ?? string.Empty);
		writer.WriteByte(FrontKind);
		writer.WriteByte(BackKind);
		writer.WriteString(FrontIconKey ?? string.Empty);
		writer.WriteString(BackIconKey ?? string.Empty);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		Front = reader.ReadString() ?? string.Empty;
		Back = reader.ReadString() ?? string.Empty;
		FrontKind = reader.ReadByte();
		BackKind = reader.ReadByte();
		FrontIconKey = reader.ReadString() ?? string.Empty;
		BackIconKey = reader.ReadString() ?? string.Empty;
	}

	/// <inheritdoc />
	public void Process(long clientId) {
		if (!ThingLifetime.TryFindAlive(ThingId, out Door door) || !DoorLabelText.IsTwoSided(door)) {
			return;
		}

		DoorSideLabels.Set(door, new DoorLabelState {
			Front = Front,
			Back = Back,
			FrontKind = (DoorLabelKind)FrontKind,
			BackKind = (DoorLabelKind)BackKind,
			FrontIconKey = FrontIconKey,
			BackIconKey = BackIconKey
		}, broadcast: false);
		if (NetworkManager.IsServer) {
			bool modified = !MatchesAppliedState(DoorSideLabels.Get(door));
			SignageNetwork.SendDoorLabels(door, exceptHostId: modified ? -1 : clientId);
		}
	}

	private bool MatchesAppliedState(DoorLabelState applied) =>
		(byte)applied.FrontKind == FrontKind
		&& (byte)applied.BackKind == BackKind
		&& Same(applied.Front, Front)
		&& Same(applied.Back, Back)
		&& Same(applied.FrontIconKey, FrontIconKey)
		&& Same(applied.BackIconKey, BackIconKey);

	private static bool Same(string a, string b) =>
		string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);
}
