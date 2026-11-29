// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using Signage.Signs;
using Signage.Tape;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Allows players to apply or remove a Hazard Tape or solid Marking Tape border on signs, labels,
/// and station signs (consuming 1 tape on apply) or remove it with a Crowbar.
/// </summary>
[HarmonyPatch]
public static class HazardBorderPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.AttackWith))]
	private static bool ThingAttackWithHazardTapePrefix(
		Thing __instance,
		Attack attack,
		bool doAction,
		ref Thing.DelayedActionInstance __result
	) {
#pragma warning disable Harmony003
		if (__instance == null || attack.SourceItem == null) {
			return true;
		}

		SignController sign = __instance.GetComponent<SignController>();
		if (sign == null || sign.IsPictureSign) {
			return true;
		}

		TapeRoll roll = attack.SourceItem.GetComponent<TapeRoll>();
		SignBorderStyle requestedStyle = roll != null ? roll.RollStyle switch {
			TapeStyle.HazardStripe => SignBorderStyle.Hazard,
			TapeStyle.Solid => SignBorderStyle.Solid,
			_ => SignBorderStyle.None
		} : SignBorderStyle.None;
		bool isCrowbar = attack.SourceItem is Crowbar;
		if (requestedStyle == SignBorderStyle.None && !isCrowbar) {
			return true;
		}

		bool backFace = sign.IsFlagSign
			&& attack.SourceItem != null
			&& sign.IsLookingAtBackFace(attack.SourceItem.transform.position);

		SignBorderStyle currentStyle = backFace ? sign.BackFace.BorderStyle : sign.FrontFace.BorderStyle;

		if (isCrowbar) {
			if (currentStyle == SignBorderStyle.None) {
				return true; // Let vanilla Crowbar deconstruct/interact normally when no border is present
			}

			Thing.DelayedActionInstance removeAction = new() {
				Duration = 0.4f,
				ActionMessage = ActionStrings.Remove
			};
			if (doAction && GameManager.RunSimulation) {
				SetBorderStyle(sign, backFace, SignBorderStyle.None);
			}
			__result = removeAction;
			return false;
		}

		// Marking / Hazard Tape roll: toggle off if matching style is already applied, otherwise apply/replace
		bool removing = currentStyle == requestedStyle;
		Stackable stack = attack.SourceItem as Stackable;
		if (!removing && (stack == null || stack.Quantity < 1)) {
			Thing.DelayedActionInstance emptyAction = new() {
				Duration = 0.4f,
				ActionMessage = ActionStrings.Add
			};
			__result = emptyAction.Fail("Out of tape.");
			return false;
		}

		Thing.DelayedActionInstance tapeAction = new() {
			Duration = 0.4f,
			ActionMessage = removing ? ActionStrings.Remove : ActionStrings.Add
		};
		if (doAction && GameManager.RunSimulation) {
			SignBorderStyle nextStyle = removing ? SignBorderStyle.None : requestedStyle;
			if (nextStyle != SignBorderStyle.None && stack != null) {
				if (stack.Quantity <= 1) {
					OnServer.Destroy(stack);
				} else {
					stack.SetQuantity(stack.Quantity - 1);
				}
			}
			SetBorderStyle(sign, backFace, nextStyle);
		}
		__result = tapeAction;
		return false;
#pragma warning restore Harmony003
	}

	private static void SetBorderStyle(SignController sign, bool backFace, SignBorderStyle style) {
		if (backFace && sign.IsFlagSign) {
			SignFaceState back = sign.BackFace;
			back.BorderStyle = style;
			sign.BackFace = back;
		} else {
			SignFaceState front = sign.FrontFace;
			front.BorderStyle = style;
			sign.FrontFace = front;
		}
		sign.ApplyAndSyncConfig();
	}
}
