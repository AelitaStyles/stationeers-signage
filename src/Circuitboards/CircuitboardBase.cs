// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Signage.Networking;
using Stationeers.ModKit;
using Stationeers.UiKit;

namespace Signage.Circuitboards;

/// <summary>
/// Shared base MonoBehaviour for Signage Console circuitboards, extending
/// <see cref="CircuitboardScreenHost"/> with Signage payload serialisation, multiplayer broadcast,
/// and IC10/sensor hooks.
/// </summary>
public abstract class CircuitboardBase : CircuitboardScreenHost {
	/// <summary>
	/// Thread-safe lookup for background logic, sensor, and thread-update callbacks that must not call GetComponent.
	/// </summary>
	public static bool TryGetForMotherboard(Motherboard motherboard, out CircuitboardBase board) =>
		TryGetForMotherboard<CircuitboardBase>(motherboard, out board);

	internal bool IsConfigScreenWide => IsConfigWide;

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
	/// Optional IC10 logic read capability override for the hosting Console.
	/// </summary>
	public virtual bool CanLogicRead(LogicType logicType) => false;

	/// <summary>
	/// Optional IC10 logic write capability override for the hosting Console.
	/// </summary>
	public virtual bool CanLogicWrite(LogicType logicType) => false;

	/// <summary>
	/// Reads a custom IC10 logic value from this circuitboard when <see cref="CanLogicRead"/> returns true.
	/// </summary>
	public virtual double GetLogicValue(LogicType logicType) => 0.0;

	/// <summary>
	/// Writes a custom IC10 logic value to this circuitboard, returning true if handled.
	/// </summary>
	public virtual bool SetLogicValue(LogicType logicType, double value) => false;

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
