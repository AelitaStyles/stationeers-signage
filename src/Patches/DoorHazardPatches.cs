// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using HarmonyLib;
using Signage.Doors;
using Signage.Tape;
using Signage.Utilities;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Allows players to apply Signage Hazard Tape to supported doors (Composite, Windowless Composite,
/// Airlock, AirlockWide, BlastDoor, and AirlockGate) and remove it with Hazard Tape or a Crowbar.
/// </summary>
[HarmonyPatch]
public static class DoorHazardPatches {
	private const string SaveStatePrefix = "Signage.DoorHazard:";

	/// <summary>Intercepts Hazard Tape and Crowbar attacks on completed supported doors.</summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.AttackWith))]
	private static bool ThingAttackWithDoorHazardPrefix(
		Thing __instance,
		Attack attack,
		bool doAction,
		ref Thing.DelayedActionInstance __result
	) {
		if (__instance is not Door door || !door.IsStructureCompleted || !DoorHazardOverlay.IsSupported(door)) {
			return true;
		}

#pragma warning disable Harmony003
		if (attack.SourceItem == null) return true;

		TapeRoll roll = attack.SourceItem.GetComponent<TapeRoll>();
		bool isHazardTape = roll != null && roll.RollStyle == TapeStyle.HazardStripe;
		bool isCrowbar = attack.SourceItem is Crowbar;
		if (!isHazardTape && !isCrowbar) return true;

		bool isBack = AttackInteractionHelper.IsFacingBackSide(door.transform, AttackInteractionHelper.ResolveAttackerPosition(attack));
		DoorHazardState current = DoorHazardOverlay.Get(door);
		DoorHazardSideState currentSide = current.OfSide(isBack);

		if (isCrowbar) {
			return HandleCrowbarRemove(door, current, currentSide, isBack, doAction, ref __result);
		}

		__result = HandleHazardTapeApply(door, attack.SourceItem as Stackable, roll, current, currentSide, isBack, doAction);
		return false;
#pragma warning restore Harmony003
	}

	/// <summary>Persists door hazard tape state inside the door's save states.</summary>
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Door), nameof(Door.SerializeSave))]
	private static void DoorSerializeSavePostfix(Door __instance, ThingSaveData __result) {
		if (__result == null || __instance == null || __instance.IsCursor) return;
		DoorHazardState state = DoorHazardOverlay.Get(__instance);
		if (!state.IsEmpty) {
			ThingStatePersistence.Write(__result, SaveStatePrefix, state.Encode());
		}
	}

	/// <summary>Restores door hazard tape state when a supported door loads from save data.</summary>
	[HarmonyPostfix]
	[HarmonyPatch(typeof(Door), nameof(Door.DeserializeSave))]
	private static void DoorDeserializeSavePostfix(Door __instance, ThingSaveData savedData) {
		if (!DoorHazardOverlay.IsSupported(__instance) || savedData == null) return;
		if (ThingStatePersistence.TryRead(savedData, SaveStatePrefix, out string encoded)
			&& DoorHazardState.TryDecode(encoded, out DoorHazardState state)) {
			DoorHazardOverlay.Set(__instance, state, broadcast: false);
		}
	}

	private static bool HandleCrowbarRemove(
		Door door,
		in DoorHazardState current,
		in DoorHazardSideState currentSide,
		bool isBack,
		bool doAction,
		ref Thing.DelayedActionInstance result
	) {
		if (!currentSide.Enabled) return true;

		Thing.DelayedActionInstance action = new() {
			Duration = 0.4f,
			ActionMessage = ActionStrings.Remove
		};
		if (doAction && GameManager.RunSimulation) {
			DoorHazardOverlay.Set(door, current.WithSide(isBack, DoorHazardSideState.None), broadcast: true);
		}
		result = action;
		return false;
	}

	private static Thing.DelayedActionInstance HandleHazardTapeApply(
		Door door,
		Stackable stack,
		TapeRoll roll,
		in DoorHazardState current,
		in DoorHazardSideState currentSide,
		bool isBack,
		bool doAction
	) {
		DoorHazardSideState desired = BuildDesiredSideState(stack, roll);
		bool removing = currentSide.Enabled && currentSide.Equals(desired);
		if (!removing && !HasTape(stack)) {
			return InteractionHelper.DelayedActionFailure(ActionStrings.Add, "Out of tape.", duration: 0.4f);
		}

		Thing.DelayedActionInstance action = new() {
			Duration = 0.4f,
			ActionMessage = removing ? ActionStrings.Remove : ActionStrings.Add
		};
		if (doAction && GameManager.RunSimulation) {
			ApplyTapeToggle(door, stack, current, desired, isBack, removing);
		}
		return action;
	}

	private static DoorHazardSideState BuildDesiredSideState(Stackable stack, TapeRoll roll) => new() {
		Enabled = true,
		PrimaryColor = TextureUtility.GetCustomColorIndex(stack),
		SecondaryColor = roll.SecondaryColorIndex,
		PrimaryPhosphor = roll.PrimaryPhosphor,
		SecondaryPhosphor = roll.SecondaryPhosphor
	};

	private static bool HasTape(Stackable stack) => stack != null && stack.Quantity >= 1;

	private static void ApplyTapeToggle(
		Door door,
		Stackable stack,
		in DoorHazardState current,
		in DoorHazardSideState desired,
		bool isBack,
		bool removing
	) {
		DoorHazardSideState next = removing ? DoorHazardSideState.None : desired;
		if (next.Enabled) {
			AttackInteractionHelper.ConsumeStackUnit(stack);
		}
		DoorHazardOverlay.Set(door, current.WithSide(isBack, next), broadcast: true);
	}
}
