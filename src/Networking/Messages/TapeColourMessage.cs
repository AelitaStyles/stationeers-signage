// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Signage.Doors;
using Signage.Paint;
using Signage.Tape;
using Stationeers.ModKit;

namespace Signage.Networking.Messages;

/// <summary>
/// Server-to-client network message synchronising secondary stripe colour and phosphor channels on tape strips and rolls.
/// </summary>
public sealed class TapeColourMessage : INetworkMessage {
	/// <summary>Reference ID of the target tape strip or roll.</summary>
	public long ThingId { get; set; }

	/// <summary>Secondary paint colour index (-1 for default).</summary>
	public int SecondaryColorIndex { get; set; } = -1;

	/// <summary>Primary photoluminescent paint variant.</summary>
	public byte PrimaryPhosphor { get; set; }

	/// <summary>Secondary photoluminescent paint variant.</summary>
	public byte SecondaryPhosphor { get; set; }

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteInt32(SecondaryColorIndex);
		writer.WriteByte(PrimaryPhosphor);
		writer.WriteByte(SecondaryPhosphor);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		SecondaryColorIndex = reader.ReadInt32();
		PrimaryPhosphor = reader.ReadByte();
		SecondaryPhosphor = reader.ReadByte();
	}

	/// <inheritdoc />
	public void Process(long clientId) {
		// Spray-can painting and roll-to-strip transfer are server-authoritative; ignore client-originated packets.
		if (NetworkManager.IsServer) return;

		if (!ThingLifetime.TryFindAlive(ThingId, out Thing thing)
			|| !thing.TryGetComponent(out ITapeColourChannels target)) {
			return;
		}

		int secIdx = target.SupportsSecondary ? DoorHazardSideState.SanitiseColorIndex(SecondaryColorIndex) : -1;
		PhosphorColorId p1 = PhosphorPalette.Sanitize(PrimaryPhosphor);
		PhosphorColorId p2 = target.SupportsSecondary ? PhosphorPalette.Sanitize(SecondaryPhosphor) : PhosphorColorId.None;

		target.SecondaryColorIndex = secIdx;
		target.PrimaryPhosphor = p1;
		target.SecondaryPhosphor = p2;
		target.RefreshColors();
	}
}
