// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;
using Stationeers.ModKit;
using Stationeers.ModKit.Networking;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a Signage Console Circuitboard's serialised configuration/snapshot payload.
/// </summary>
public sealed class CircuitboardConfigMessage : INetworkMessage {
	internal const int MaxPayloadLength = 128 * 1024;
	private bool _rejected;

	/// <summary>Reference ID of the target circuitboard.</summary>
	public long ThingId { get; set; }

	/// <summary>Serialised board configuration payload.</summary>
	public string Payload { get; set; }

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteString(Payload ?? string.Empty);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		string raw = reader.ReadString() ?? string.Empty;
		if (raw.Length > MaxPayloadLength) {
			_rejected = true;
			Payload = string.Empty;
		} else {
			_rejected = false;
			Payload = raw;
		}
	}

	/// <inheritdoc />
	public void Process(long clientId) {
		if (!ThingLifetime.TryFindAlive(ThingId, out Circuitboard cb)
			|| !cb.TryGetComponent(out CircuitboardBase board)) {
			return;
		}

		if (_rejected) {
			RollbackRejectedOnServer(board, clientId);
			return;
		}

		ApplyAndBroadcast(board, Payload ?? string.Empty, clientId);
	}

	private void RollbackRejectedOnServer(CircuitboardBase board, long clientId) {
		if (!NetworkManager.IsServer) return;
		Payload = board.SerializePayload() ?? string.Empty;
		this.SendToClientId(clientId);
	}

	private void ApplyAndBroadcast(CircuitboardBase board, string incoming, long clientId) {
		if (NetworkManager.IsServer) {
			board.DeserializeClientPayload(incoming, clientId);
		} else {
			board.DeserializePayload(incoming);
		}

		if (!GameManager.IsBatchMode) {
			board.RefreshAfterExternalUpdate();
		}

		if (!NetworkManager.IsServer) return;
		string authoritative = board.SerializePayload() ?? string.Empty;
		Payload = authoritative;
		// If server-authoritative fields (e.g. IC10 overrides) differed from the client's payload,
		// echo back to the sender as well so all peers stay in lockstep.
		this.SendAll(authoritative == incoming ? clientId : -1);
	}
}
