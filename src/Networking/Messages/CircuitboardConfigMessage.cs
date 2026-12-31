// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Items;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;
using Stationeers.ModKit;
using Stationeers.ModKit.Networking;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a Signage Console Circuitboard's serialised configuration/snapshot payload.
/// </summary>
public sealed class CircuitboardConfigMessage : BoardPayloadMessageBase<CircuitboardBase> {
	internal const int MaxBoardPayloadLength = 128 * 1024;

	/// <summary>Reference ID of the target circuitboard.</summary>
	public long ThingId {
		get => ReferenceId;
		set => ReferenceId = value;
	}

	/// <inheritdoc />
	protected override int MaxPayloadLength => MaxBoardPayloadLength;

	/// <inheritdoc />
	protected override bool IsFeatureEnabled => true;

	/// <inheritdoc />
	protected override void OnRejected(long clientId, int payloadLength) {
		if (!NetworkManager.IsServer) {
			return;
		}
		if (ThingLifetime.TryFindAlive(ReferenceId, out Circuitboard cb)
			&& cb.TryGetComponent(out CircuitboardBase board)) {
			Payload = board.SerializePayload() ?? string.Empty;
			this.SendToClientId(clientId);
		}
	}

	/// <inheritdoc />
	protected override void ApplyToBoard(CircuitboardBase board, string payload, long clientId) {
		string incoming = payload ?? string.Empty;
		if (NetworkManager.IsServer) {
			board.DeserializeClientPayload(incoming, clientId);
		} else {
			board.DeserializePayload(incoming);
		}

		if (!GameManager.IsBatchMode) {
			board.RefreshAfterExternalUpdate();
		}

		if (!NetworkManager.IsServer) {
			return;
		}
		string authoritative = board.SerializePayload() ?? string.Empty;
		Payload = authoritative;
		this.SendAll(authoritative == incoming ? clientId : -1);
	}
}
