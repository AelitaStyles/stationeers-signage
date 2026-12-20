// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Threading;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Manages mains power draw and the sealed internal backup battery for Backlit signs.
/// All power callbacks may run on background worker threads, so visual updates and
/// networked interactable changes are marshalled back to the Unity main thread.
/// </summary>
public sealed class SignBacklitPower {
	public const float DefaultMaxBatteryCharge = 18000f; // 18 kJ (60 min at 5 W)
	public const float DefaultBatteryChargeRate = 50f;   // 50 W max recharge from mains (~6 min empty to full)

	public float MaxBatteryCharge { get; set; } = DefaultMaxBatteryCharge;
	public float BatteryChargeRate { get; set; } = DefaultBatteryChargeRate;
	public float InternalBatteryCharge { get; set; } = DefaultMaxBatteryCharge;

	private readonly object _powerLock = new();
	private uint _lastPoweredByCableOnTick;
	private uint _lastProcessedTick;
	private uint _receivedTick;
	private float _receivedPowerOnTick;
	private bool _hasPendingReceivedPower;

	private volatile bool _visualsDirty;
	private volatile int _pendingPoweredInteract = -1; // -1 = none, 0 = unpowered, 1 = powered

	public bool WasPoweredByCableLastTick => _lastPoweredByCableOnTick >= GameManager.GameTickCount;

	/// <summary>
	/// Returns true when the sign is receiving cable power or has remaining backup battery charge.
	/// </summary>
	public bool HasPower(Device owner) =>
		(WasPoweredByCableLastTick && owner != null && owner.PowerCableNetwork != null)
		|| InternalBatteryCharge > 0.01f;

	/// <summary>
	/// Returns true when the backlit sign should currently illuminate.
	/// </summary>
	public bool IsLit(Device owner) {
		if (owner == null || owner.IsCursor) {
			return false;
		}
		// Power ticks only run on the server; clients follow the replicated Powered interactable state.
		if (NetworkManager.IsClient && !NetworkManager.IsServer) {
			return owner.Powered;
		}
		return HasPower(owner);
	}

	/// <summary>
	/// Computes the LED indicator colour for backlit sign casings based on remaining battery charge.
	/// </summary>
	public BatteryLedState ComputeLedState(Device owner, bool isBacklit) {
		if (!isBacklit) return BatteryLedState.UnpoweredInset;
		if (!IsLit(owner)) return BatteryLedState.Off;
		if (InternalBatteryCharge <= 0.01f) {
			return NetworkManager.IsClient && !NetworkManager.IsServer
				? BatteryLedState.Blue
				: BatteryLedState.Off;
		}
		return MapBatteryPctToLed(MaxBatteryCharge > 0f ? InternalBatteryCharge / MaxBatteryCharge : 0f);
	}

	private static BatteryLedState MapBatteryPctToLed(float pct) {
		if (pct < 0.25f) return BatteryLedState.Red;
		if (pct < 0.60f) return BatteryLedState.Yellow;
		if (pct < 0.95f) return BatteryLedState.Green;
		return BatteryLedState.Blue;
	}

	/// <summary>
	/// Returns true once on the main thread when a background electricity tick changed lit or LED state.
	/// </summary>
	public bool ConsumeVisualsDirty() {
		if (!_visualsDirty) {
			return false;
		}
		_visualsDirty = false;
		return true;
	}

	/// <summary>
	/// Returns true once on the main thread when a background tick queued a Powered interactable update.
	/// </summary>
	public bool TryConsumePendingPowerInteract(out bool powered) {
		int pending = Interlocked.Exchange(ref _pendingPoweredInteract, -1);
		if (pending < 0) {
			powered = false;
			return false;
		}
		powered = pending != 0;
		return true;
	}

	/// <summary>
	/// Returns watts demanded from the connected power network (sign draw plus battery recharge).
	/// </summary>
	public float GetUsedPower(Device owner, CableNetwork cableNetwork) {
		if (owner == null || owner.PowerCableNetwork == null || cableNetwork != owner.PowerCableNetwork) {
			return 0f;
		}
		lock (_powerLock) {
			float total = owner.UsedPower;
			float missing = MaxBatteryCharge - InternalBatteryCharge;
			if (missing > 0.01f) {
				total += Mathf.Min(BatteryChargeRate, missing);
			}
			return total;
		}
	}

	/// <summary>
	/// Accumulates power received from each provider on the current cable tick.
	/// Reconciled once per tick in <see cref="OnPowerTick"/> so split multi-provider power never causes false drain.
	/// </summary>
	public void ReceivePower(Device owner, CableNetwork cableNetwork, float powerAdded, bool lastLit, BatteryLedState? lastLed) {
		if (owner == null || powerAdded <= 0f) return;

		uint tick = GameManager.GameTickCount;
		lock (_powerLock) {
			if (_hasPendingReceivedPower && _receivedTick != tick) {
				ReconcileReceivedPowerLocked(owner, _receivedTick);
			}
			_receivedTick = tick;
			_receivedPowerOnTick += powerAdded;
			_hasPendingReceivedPower = true;
			if (_receivedPowerOnTick >= owner.UsedPower) {
				_lastPoweredByCableOnTick = tick;
			}
		}
		CheckState(owner, lastLit, lastLed);
	}

	/// <summary>
	/// Reconciles accumulated mains power for the tick, recharging or draining the backup battery once per tick.
	/// </summary>
	public void OnPowerTick(Device owner, bool lastLit, BatteryLedState? lastLed) {
		if (owner == null || !GameManager.RunSimulation || owner.IsCursor || GameManager.GameState != GameState.Running) {
			return;
		}

		uint tick = GameManager.GameTickCount;
		float dt = Mathf.Clamp(GameManager.LastTickTimeSeconds, 0.05f, 2f);

		lock (_powerLock) {
			if (_lastProcessedTick == tick) {
				return;
			}
			_lastProcessedTick = tick;

			if (_hasPendingReceivedPower) {
				ReconcileReceivedPowerLocked(owner, tick, dt);
			} else if (!WasPoweredByCableLastTick && InternalBatteryCharge > 0f) {
				InternalBatteryCharge = Mathf.Max(0f, InternalBatteryCharge - owner.UsedPower * dt);
			}
		}
		CheckState(owner, lastLit, lastLed);
	}

	/// <summary>
	/// Checks whether visual state or networked Powered interactable state needs updating on the main thread.
	/// </summary>
	public void CheckState(Device owner, bool lastLit, BatteryLedState? lastLed) {
		if (owner == null) return;

		bool nowLit = IsLit(owner);
		if (nowLit != lastLit || ComputeLedState(owner, isBacklit: true) != lastLed) {
			_visualsDirty = true;
		}

		if ((NetworkManager.IsServer || !NetworkManager.IsClient) && owner.InteractPowered != null && owner.Powered != nowLit) {
			_pendingPoweredInteract = nowLit ? 1 : 0;
		}
	}

	private void ReconcileReceivedPowerLocked(Device owner, uint tick, float dt = 0.5f) {
		float deltaWatts = _receivedPowerOnTick - owner.UsedPower;
		if (deltaWatts >= 0f) {
			_lastPoweredByCableOnTick = tick;
			if (deltaWatts > 0f) {
				InternalBatteryCharge = Mathf.Min(MaxBatteryCharge, InternalBatteryCharge + deltaWatts * dt);
			}
		} else if (InternalBatteryCharge > 0f) {
			InternalBatteryCharge = Mathf.Max(0f, InternalBatteryCharge + deltaWatts * dt);
		}
		_receivedPowerOnTick = 0f;
		_hasPendingReceivedPower = false;
	}
}
