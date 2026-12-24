// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Signage.Paint;
using Signage.Patches;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Optional zero-dependency bridge to <c>SprayerMkII.SprayerMkIIApi</c> via cached delegates.
/// Falls back cleanly to vanilla <see cref="SprayGun"/> slot inspection and efficiency scaling
/// when Sprayer MkII is not installed.
/// </summary>
internal static class SprayerMkIICompat {
	internal const string SprayerMkIIGuid = "stationeers-sprayer-mkii";
	private const string ApiTypeName = "SprayerMkII.SprayerMkIIApi";
	private const string PhosphorValidatorId = "signage:phosphor";

	private delegate bool TryGetSprayCansDelegate(DynamicThing sourceItem, out SprayCan primaryCan, out SprayCan secondaryCan);

	private static readonly AssemblyProbe Probe = new();
	private static bool _available;
	private static bool _validatorRegistered;
	private static TryGetSprayCansDelegate _tryGetSprayCans;
	private static Func<SprayGun, SprayCan, Thing, bool> _tryConsumeSprayCan;
	private static Func<bool> _isSinglePaintModifierHeld;
	private static Func<string, Func<SprayCan, Thing, string>, bool> _registerCanValidator;
	private static Func<string, bool> _unregisterCanValidator;

	/// <summary>
	/// Resolves <c>SprayerMkIIApi</c> if present and registers Signage's phosphor can validator
	/// so network spraying respects phosphor target restrictions regardless of Harmony patch order.
	/// </summary>
	internal static void TryInitialize() {
		EnsureResolved();
		RegisterValidatorIfNeeded();
	}

	private static void RegisterValidatorIfNeeded() {
		if (!_available || _validatorRegistered || _registerCanValidator == null) {
			return;
		}

		try {
			_validatorRegistered = _registerCanValidator(PhosphorValidatorId, ValidatePhosphorCan);
			if (_validatorRegistered) {
				SignagePlugin.Log?.LogInfo("Registered phosphor can validator with SprayerMkIIApi.");
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to register phosphor can validator with SprayerMkIIApi: {ex.Message}");
		}
	}

	/// <summary>
	/// Unregisters Signage's can validator from <c>SprayerMkIIApi</c> on plugin shutdown.
	/// </summary>
	internal static void Shutdown() {
		if (_validatorRegistered && _unregisterCanValidator != null) {
			try {
				_unregisterCanValidator(PhosphorValidatorId);
			} catch (Exception ex) {
				SignagePlugin.Log?.LogWarning($"Failed to unregister phosphor can validator from SprayerMkIIApi: {ex.Message}");
			}
		}

		_validatorRegistered = false;
		_available = false;
		_tryGetSprayCans = null;
		_tryConsumeSprayCan = null;
		_isSinglePaintModifierHeld = null;
		_registerCanValidator = null;
		_unregisterCanValidator = null;
		Probe.Dispose();
	}

	/// <summary>
	/// Resolves primary and optional distinct secondary <see cref="SprayCan"/>s from a spray gun
	/// or hand-held spray can, delegating to <c>SprayerMkIIApi</c> when installed.
	/// </summary>
	internal static bool TryGetSprayCans(DynamicThing sourceItem, out SprayCan primaryCan, out SprayCan secondaryCan) {
		EnsureResolved();
		if (_available && _tryGetSprayCans != null) {
			return _tryGetSprayCans(sourceItem, out primaryCan, out secondaryCan);
		}

		primaryCan = null;
		secondaryCan = null;
		if (sourceItem is SprayGun gun) {
			primaryCan = gun.SprayCan;
			if (gun.Slots != null) {
				foreach (Slot slot in gun.Slots) {
					if (slot?.Get() is SprayCan can && can != primaryCan) {
						secondaryCan = can;
						break;
					}
				}
			}
			return true;
		}

		if (sourceItem is SprayCan directCan) {
			primaryCan = directCan;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Consumes one spray action from <paramref name="can"/> against <paramref name="target"/>,
	/// scaled by <paramref name="gun"/>'s effective efficiency via <c>SprayerMkIIApi</c> when installed.
	/// </summary>
	internal static bool TryConsumeSprayCan(SprayGun gun, SprayCan can, Thing target) {
		if (can == null || can.IsEmpty) {
			return false;
		}

		EnsureResolved();
		if (_available && _tryConsumeSprayCan != null) {
			return _tryConsumeSprayCan(gun, can, target);
		}

		float efficiency = gun != null ? Mathf.Max(1f, gun.Efficiency) : 1f;
		return can.OnUseItem(can.UseAmount / efficiency, target);
	}

	/// <summary>
	/// Returns <c>true</c> when Sprayer MkII's modifier key is held (or synced on a remote attack).
	/// Falls back to <see cref="KeyCode.LeftShift"/> in singleplayer or on a listen-server host
	/// for local attacks when Sprayer MkII is not installed.
	/// </summary>
	internal static bool IsSinglePaintModifierHeld(bool isLocalAttacker) {
		EnsureResolved();
		if (_available && _isSinglePaintModifierHeld != null) {
			return _isSinglePaintModifierHeld();
		}
		// Without Sprayer MkII's AttackWithMessage sync, a remote client's Shift state cannot reach the server,
		// and the host's local Shift key must not bleed onto remote players' attacks.
		return isLocalAttacker
			&& !Assets.Scripts.GameManager.IsBatchMode
			&& !Assets.Scripts.Networking.NetworkManager.IsClient
			&& Input.GetKey(KeyCode.LeftShift);
	}

	private static string ValidatePhosphorCan(SprayCan can, Thing target) {
		if (can == null || target == null) {
			return null;
		}

		if (can.GetComponent<PhosphorSprayCan>() == null) {
			return null;
		}

		return PhosphorPaintPatches.SupportsPhosphorTarget(target)
			? null
			: PhosphorPaintPatches.PhosphorUnsupportedMessage;
	}

	private static void EnsureResolved() {
		if (_available || !Probe.ShouldProbe()) {
			return;
		}

		if (!SoftModCompat.TryFindType(ApiTypeName, out Type apiType)) {
			return;
		}

		try {
			LaunchPadBooster.Utils.CompatUtils.TryMakeDelegate(apiType, "TryGetSprayCans", out _tryGetSprayCans);
			LaunchPadBooster.Utils.CompatUtils.TryMakeDelegate(apiType, "TryConsumeSprayCan", out _tryConsumeSprayCan);
			LaunchPadBooster.Utils.CompatUtils.TryMakeDelegate(apiType, "IsSinglePaintModifierHeld", out _isSinglePaintModifierHeld);
			LaunchPadBooster.Utils.CompatUtils.TryMakeDelegate(apiType, "RegisterCanValidator", out _registerCanValidator);
			LaunchPadBooster.Utils.CompatUtils.TryMakeDelegate(apiType, "UnregisterCanValidator", out _unregisterCanValidator);

			_available = _tryGetSprayCans != null || _tryConsumeSprayCan != null || _registerCanValidator != null;
			RegisterValidatorIfNeeded();
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Failed to bind {ApiTypeName}: {ex.Message}");
			_available = false;
		}
	}
}
