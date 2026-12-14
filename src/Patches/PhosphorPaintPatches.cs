// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Compat;
using Signage.Networking;
using Signage.Paint;
using Signage.Signs;
using Signage.Tape;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Unified spray-painting patch for Signage signs, strip labels, tape strips, tape rolls,
/// and Photoluminescent Spray Cans (including Sprayer MkII dual-can painting).
/// </summary>
[HarmonyPatch]
public static class PhosphorPaintPatches {
	internal const string PhosphorUnsupportedMessage = "Only works on signs, labels, and tape.";

	/// <summary>Returns whether <paramref name="thing"/> can accept phosphor spray paint.</summary>
	internal static bool SupportsPhosphorTarget(Thing thing) {
		if (thing == null) return false;
		ResolvePaintTarget(thing, out _, out _, out bool supportsPhosphor, out _);
		return supportsPhosphor;
	}

	[HarmonyPrefix]
	[HarmonyBefore(SprayerMkIICompat.SprayerMkIIGuid)]
	[HarmonyPatch(typeof(Thing), nameof(Thing.AttackWith))]
	private static bool ThingAttackWithPaintPrefix(
		Thing __instance,
		Attack attack,
		bool doAction,
		ref Thing.DelayedActionInstance __result,
		out bool __state
	) {
		__state = false;
#pragma warning disable Harmony003
		if (attack.SourceItem is not ISprayer sprayer) {
			return true;
		}
		if (!SprayerMkIICompat.TryGetSprayCans(attack.SourceItem, out SprayCan primaryCan, out SprayCan secondaryCan)) {
			return true;
		}

		PhosphorSprayCan primaryPhosphorCan = primaryCan != null ? primaryCan.GetComponent<PhosphorSprayCan>() : null;
		PhosphorSprayCan secondaryPhosphorCan = secondaryCan != null ? secondaryCan.GetComponent<PhosphorSprayCan>() : null;
		bool usesAnyPhosphorCan = primaryPhosphorCan != null || secondaryPhosphorCan != null;

		ResolvePaintTarget(__instance, out SignController sign, out ITapeColorChannels tape, out bool supportsPhosphor, out bool supportsSecondary);

		if (usesAnyPhosphorCan && !supportsPhosphor) {
			Thing.DelayedActionInstance blocked = new() {
				Duration = sprayer.TimeToUse(),
				ActionMessage = ActionStrings.Paint
			};
			__result = blocked.Fail(PhosphorUnsupportedMessage);
			__state = true;
			return false;
		}

		if (sign == null && tape == null) {
			return true;
		}

		PhosphorColorId desiredP1 = (primaryPhosphorCan != null && !primaryCan.IsEmpty)
			? primaryPhosphorCan.PhosphorId
			: PhosphorColorId.None;
		PhosphorColorId desiredP2 = (supportsSecondary && secondaryPhosphorCan != null && !secondaryCan.IsEmpty)
			? secondaryPhosphorCan.PhosphorId
			: PhosphorColorId.None;

		int desiredPrimarySwatch = desiredP1 == PhosphorColorId.None ? GetCanSwatchIndex(primaryCan) : -1;
		int desiredSecondarySwatch = (supportsSecondary && desiredP2 == PhosphorColorId.None) ? GetCanSwatchIndex(secondaryCan) : -1;

		int currentPrimarySwatch = TextureUtility.GetCustomColorIndex(__instance);
		int currentSecondarySwatch = sign != null ? sign.SecondaryColorIndex : tape.SecondaryColorIndex;
		PhosphorColorId currentP1 = sign != null ? sign.PrimaryPhosphor : tape.PrimaryPhosphor;
		PhosphorColorId currentP2 = sign != null ? sign.SecondaryPhosphor : tape.SecondaryPhosphor;

		bool currentlyHasPhosphor = currentP1 != PhosphorColorId.None || currentP2 != PhosphorColorId.None;
		Material paintMat = sprayer.GetPaintMaterial();
		bool sameVanillaPrimary = paintMat != null && (
			(__instance.CustomColor?.Normal != null && __instance.CustomColor.Normal == paintMat)
			|| (__instance.CustomColor?.Normal == null && __instance.PaintableMaterial == paintMat)
		);

		bool mustIntercept = usesAnyPhosphorCan
			|| currentlyHasPhosphor
			|| tape != null
			|| (sign != null && sign.IsStripLabel && !__instance.IsPaintable)
			|| (sameVanillaPrimary && supportsSecondary && currentSecondarySwatch != desiredSecondarySwatch);

		if (!mustIntercept) {
			return true;
		}

		__state = true;

		Thing.DelayedActionInstance action = new() {
			Duration = sprayer.TimeToUse(),
			ActionMessage = ActionStrings.Paint
		};

		if (attack.SourceItem is Tool { OnOff: false } tool) {
			__result = action.Fail(GameStrings.CannotUseWhenNotOn, tool.ToTooltip());
			return false;
		}
		if (sprayer.IsEmpty) {
			__result = action.Fail(GameStrings.NotEnoughSprayPaint, sprayer.ToTooltip());
			return false;
		}

		bool primaryMatches = desiredP1 != PhosphorColorId.None
			? currentP1 == desiredP1
			: (currentP1 == PhosphorColorId.None && currentPrimarySwatch == desiredPrimarySwatch);
		bool secondaryMatches = !supportsSecondary || (
			desiredP2 != PhosphorColorId.None
				? currentP2 == desiredP2
				: (currentP2 == PhosphorColorId.None && currentSecondarySwatch == desiredSecondarySwatch)
		);

		if (primaryMatches && secondaryMatches) {
			__result = action.Fail(GameStrings.CantPaintSameColour);
			return false;
		}

		if (doAction && GameManager.RunSimulation) {
			SprayGun gun = attack.SourceItem as SprayGun;
			if (!primaryMatches) {
				sprayer.OnUseItem(sprayer.GetUseAmount(), __instance);
			}
			if (supportsSecondary && !secondaryMatches && secondaryCan != null && !secondaryCan.IsEmpty) {
				SprayerMkIICompat.TryConsumeSprayCan(gun, secondaryCan, __instance);
			} else if (primaryMatches) {
				sprayer.OnUseItem(sprayer.GetUseAmount(), __instance);
			}

			if (desiredP1 == PhosphorColorId.None && desiredPrimarySwatch >= 0 && currentPrimarySwatch != desiredPrimarySwatch) {
				OnServer.SetCustomColor(__instance, desiredPrimarySwatch);
			}

			ApplyPaintChannels(__instance, sign, tape, desiredSecondarySwatch, desiredP1, desiredP2);
		}

		__result = action;
		return false;
#pragma warning restore Harmony003
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.AttackWith))]
	private static void ThingAttackWithPaintPostfix(
		Thing __instance,
		Attack attack,
		bool doAction,
		Thing.DelayedActionInstance __result,
		bool __state
	) {
		if (__state || !doAction || !GameManager.RunSimulation) return;
		if (__result == null || __result.IsDisabled) return;

		ResolvePaintTarget(__instance, out SignController sign, out ITapeColorChannels tape, out _, out bool supportsSecondary);
		if (sign == null && tape == null) return;

#pragma warning disable Harmony003
		if (attack.SourceItem is SprayGun gun) {
			SprayerMkIICompat.TryGetSprayCans(gun, out SprayCan primary, out SprayCan secondary);
			if (primary?.GetComponent<PhosphorSprayCan>() != null || secondary?.GetComponent<PhosphorSprayCan>() != null) {
				return; // Handled in Prefix
			}

			int newSecondary = supportsSecondary ? GetCanSwatchIndex(secondary) : -1;
			int currentSecondary = sign != null ? sign.SecondaryColorIndex : tape.SecondaryColorIndex;
			if (supportsSecondary && secondary != null && !secondary.IsEmpty && newSecondary >= 0 && newSecondary != currentSecondary) {
				SprayerMkIICompat.TryConsumeSprayCan(gun, secondary, __instance);
			}
			ApplyPaintChannels(__instance, sign, tape, newSecondary, PhosphorColorId.None, PhosphorColorId.None);
		} else if (attack.SourceItem is SprayCan can) {
			if (can.GetComponent<PhosphorSprayCan>() != null) {
				return; // Handled in Prefix
			}
			ApplyPaintChannels(__instance, sign, tape, -1, PhosphorColorId.None, PhosphorColorId.None);
		}
#pragma warning restore Harmony003
	}

	private static void ResolvePaintTarget(
		Thing thing,
		out SignController sign,
		out ITapeColorChannels tape,
		out bool supportsPhosphor,
		out bool supportsSecondary
	) {
		sign = thing is Structure ? thing.GetComponent<SignController>() : null;
		tape = sign == null ? thing.GetComponent<ITapeColorChannels>() : null;
		supportsPhosphor = (sign != null && !sign.IsBacklit && !sign.IsPictureSign) || tape != null;
		supportsSecondary = (sign != null && !sign.IsPictureSign) || (tape != null && tape.SupportsSecondary);
	}

	private static int GetCanSwatchIndex(SprayCan can) {
		if (can == null || can.IsEmpty || can.PaintMaterial == null) return -1;
		ColorSwatch swatch = GameManager.GetColorSwatch(can.PaintMaterial);
		return swatch != null && swatch.IsSet ? swatch.Index : -1;
	}

	private static void ApplyPaintChannels(
		Thing owner,
		SignController sign,
		ITapeColorChannels tape,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		if (sign != null) {
			bool changed = sign.SecondaryColorIndex != secondaryColorIndex
				|| sign.PrimaryPhosphor != primaryPhosphor
				|| sign.SecondaryPhosphor != secondaryPhosphor;
			if (changed) {
				sign.SecondaryColorIndex = secondaryColorIndex;
				sign.PrimaryPhosphor = primaryPhosphor;
				sign.SecondaryPhosphor = secondaryPhosphor;
				sign.ApplyAndSyncConfig();
			}
		} else if (tape != null) {
			int secIdx = tape.SupportsSecondary ? secondaryColorIndex : -1;
			PhosphorColorId p2 = tape.SupportsSecondary ? secondaryPhosphor : PhosphorColorId.None;
			bool changed = tape.SecondaryColorIndex != secIdx
				|| tape.PrimaryPhosphor != primaryPhosphor
				|| tape.SecondaryPhosphor != p2;
			if (changed) {
				tape.SecondaryColorIndex = secIdx;
				tape.PrimaryPhosphor = primaryPhosphor;
				tape.SecondaryPhosphor = p2;
				tape.RefreshColors();
				SignageNetwork.SendTapeColor(owner, secIdx, primaryPhosphor, p2);
			}
		}
	}
}
