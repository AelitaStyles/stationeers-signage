// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Signage.Paint;
using Signage.Tape;
using Stationeers.ModKit;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising secondary stripe colour and phosphor channels on tape strips and rolls.
/// </summary>
public sealed class TapeColorMessage : INetworkMessage {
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
		if (!ThingLifetime.TryFindAlive(ThingId, out Thing thing)
			|| !thing.TryGetComponent(out ITapeColorChannels target)) {
			return;
		}

		int secIdx = target.SupportsSecondary ? SecondaryColorIndex : -1;
		PhosphorColorId p1 = PhosphorPalette.Sanitize(PrimaryPhosphor);
		PhosphorColorId p2 = target.SupportsSecondary ? PhosphorPalette.Sanitize(SecondaryPhosphor) : PhosphorColorId.None;

		target.SecondaryColorIndex = secIdx;
		target.PrimaryPhosphor = p1;
		target.SecondaryPhosphor = p2;
		target.RefreshColors();

		if (NetworkManager.IsServer) {
			SecondaryColorIndex = secIdx;
			PrimaryPhosphor = (byte)p1;
			SecondaryPhosphor = (byte)p2;
			this.SendAll(clientId);
		}
	}
}
