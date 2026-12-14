// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a Signage Console Circuitboard's serialised configuration/snapshot payload.
/// </summary>
public sealed class CircuitboardConfigMessage : INetworkMessage {
	private const int MaxPayloadLength = 128 * 1024;

	public long ThingId;
	public string Payload;

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteString(Payload ?? string.Empty);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		string raw = reader.ReadString() ?? string.Empty;
		Payload = raw.Length > MaxPayloadLength ? raw.Substring(0, MaxPayloadLength) : raw;
	}

	/// <inheritdoc />
	public void Process(long hostId) {
		Circuitboard cb = Thing.Find<Circuitboard>(ThingId);
		CircuitboardBase board = cb != null ? cb.GetComponent<CircuitboardBase>() : null;
		if (board == null) return;

		string incoming = Payload ?? string.Empty;
		if (NetworkManager.IsServer) {
			board.DeserializeClientPayload(incoming, hostId);
		} else {
			board.DeserializePayload(incoming);
		}

		if (!GameManager.IsBatchMode) {
			board.RefreshAfterExternalUpdate();
		}

		if (NetworkManager.IsServer) {
			string authoritative = board.SerializePayload() ?? string.Empty;
			Payload = authoritative;
			// If server-authoritative fields (e.g. IC10 overrides) differed from the client's payload,
			// echo back to the sender as well so all peers stay in lockstep.
			this.SendAll(authoritative == incoming ? hostId : -1);
		}
	}
}
