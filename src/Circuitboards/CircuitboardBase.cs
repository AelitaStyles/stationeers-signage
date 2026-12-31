// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Signage.Networking;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;

namespace Signage.Circuitboards;

/// <summary>
/// Shared base MonoBehaviour for Signage Console circuitboards, extending
/// <see cref="ManagedCircuitboardHost"/> with Signage payload serialisation, multiplayer broadcast,
/// and linked sensor hooks.
/// </summary>
public abstract class CircuitboardBase : ManagedCircuitboardHost {
	/// <summary>
	/// Thread-safe lookup for background logic, sensor, and thread-update callbacks that must not call GetComponent.
	/// </summary>
	public static bool TryGetForMotherboard(Motherboard motherboard, out CircuitboardBase board) =>
		TryGetForMotherboard<CircuitboardBase>(motherboard, out board);

	internal bool IsConfigScreenWide => IsConfigWide;

	/// <inheritdoc />
	public override ThingSaveData CreateSaveData() => new SignageCircuitboardSaveData();

	/// <inheritdoc />
	public override void WriteSavePayload(ThingSaveData savedData) {
		if (savedData is SignageCircuitboardSaveData data) {
			data.SignagePayload = SerializePayload() ?? string.Empty;
		}
	}

	/// <inheritdoc />
	public override void ReadSavePayload(ThingSaveData saveData) {
		if (saveData is SignageCircuitboardSaveData data) {
			DeserializePayload(data.SignagePayload);
			if (!GameManager.IsBatchMode) {
				RefreshAfterExternalUpdate();
			}
		}
	}

	/// <summary>Broadcasts this circuitboard's serialised configuration to connected multiplayer peers.</summary>
	protected void BroadcastConfig() {
		if (Board != null) {
			SignageNetwork.SendCircuitboardConfig(this);
		}
	}

	/// <summary>
	/// Serialises this circuitboard's configuration and snapshot state into a compact payload string.
	/// </summary>
	public abstract string SerializePayload();

	/// <summary>
	/// Restores this circuitboard's state from a payload string produced by <see cref="SerializePayload"/>.
	/// </summary>
	public abstract void DeserializePayload(string payload);

	/// <summary>
	/// Applies a configuration payload received from a multiplayer client on the server.
	/// Override to preserve server-authoritative runtime state (such as IC10 logic overrides).
	/// </summary>
	public virtual void DeserializeClientPayload(string payload, long senderHostId = -1) => DeserializePayload(payload);

	/// <summary>
	/// Refreshes live and config UI after state changes from save loading or multiplayer sync.
	/// </summary>
	public virtual void RefreshAfterExternalUpdate() { }

	/// <summary>
	/// Invoked when an <see cref="OccupancySensor"/> on the same data network changes trigger state.
	/// </summary>
	public virtual void OnLinkedSensorTriggered(OccupancySensor sensor, bool isTriggered) { }

	/// <summary>
	/// Rounds an IC10 logic <see cref="double"/> and clamps it into the signed 32-bit integer range
	/// without overflowing on extreme values.
	/// </summary>
	protected static int ClampLogicToInt(double value) => LogicValueHelper.ClampToInt(value);
}
