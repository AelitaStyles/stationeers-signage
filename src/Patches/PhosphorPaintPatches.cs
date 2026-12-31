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
using Stationeers.ModKit;
using Stationeers.PrefabKit;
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

	/// <summary>Snapshot of current and desired paint/phosphor channels for a single spray-paint attack.</summary>
	private readonly struct PaintRequest {
		public readonly SignController Sign;
		public readonly ITapeColourChannels Tape;
		public readonly bool SupportsSecondary;
		public readonly SprayCan SecondaryCan;
		public readonly PhosphorColorId DesiredP1;
		public readonly PhosphorColorId DesiredP2;
		public readonly int DesiredPrimarySwatch;
		public readonly int DesiredSecondarySwatch;
		public readonly int CurrentPrimarySwatch;
		public readonly int CurrentSecondarySwatch;
		public readonly PhosphorColorId CurrentP1;
		public readonly PhosphorColorId CurrentP2;

		public PaintRequest(
			Thing target,
			SignController sign,
			ITapeColourChannels tape,
			bool supportsSecondary,
			SprayCan primaryCan,
			SprayCan secondaryCan,
			PhosphorSprayCan primaryPhosphorCan,
			PhosphorSprayCan secondaryPhosphorCan
		) {
			Sign = sign;
			Tape = tape;
			SupportsSecondary = supportsSecondary;
			SecondaryCan = secondaryCan;
			DesiredP1 = ResolveDesiredPhosphor(primaryCan, primaryPhosphorCan);
			DesiredP2 = supportsSecondary ? ResolveDesiredPhosphor(secondaryCan, secondaryPhosphorCan) : PhosphorColorId.None;
			DesiredPrimarySwatch = DesiredP1 == PhosphorColorId.None ? GetCanSwatchIndex(primaryCan) : -1;
			DesiredSecondarySwatch = supportsSecondary && DesiredP2 == PhosphorColorId.None ? GetCanSwatchIndex(secondaryCan) : -1;
			CurrentPrimarySwatch = PrefabTextureHelper.GetCustomColorIndex(target);
			CurrentSecondarySwatch = sign != null ? sign.SecondaryColorIndex : tape.SecondaryColorIndex;
			CurrentP1 = sign != null ? sign.PrimaryPhosphor : tape.PrimaryPhosphor;
			CurrentP2 = sign != null ? sign.SecondaryPhosphor : tape.SecondaryPhosphor;
		}

		private static PhosphorColorId ResolveDesiredPhosphor(SprayCan can, PhosphorSprayCan phosphor) =>
			phosphor != null && !can.IsEmpty ? phosphor.PhosphorId : PhosphorColorId.None;

		public bool CurrentlyHasPhosphor => CurrentP1 != PhosphorColorId.None || CurrentP2 != PhosphorColorId.None;

		public bool PrimaryMatches => MatchesChannel(DesiredP1, DesiredPrimarySwatch, CurrentP1, CurrentPrimarySwatch);

		public bool SecondaryMatches => !SupportsSecondary || MatchesChannel(DesiredP2, DesiredSecondarySwatch, CurrentP2, CurrentSecondarySwatch);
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
		if (attack.SourceItem is not ISprayer sprayer
			|| !SprayerMkIICompat.TryGetSprayCans(attack.SourceItem, out SprayCan primaryCan, out SprayCan secondaryCan)) {
			return true;
		}

		PhosphorSprayCan primaryPhosphorCan = GetPhosphorComponent(primaryCan);
		PhosphorSprayCan secondaryPhosphorCan = GetPhosphorComponent(secondaryCan);
		bool usesAnyPhosphorCan = primaryPhosphorCan != null || secondaryPhosphorCan != null;

		ResolvePaintTarget(__instance, out SignController sign, out ITapeColourChannels tape, out bool supportsPhosphor, out bool supportsSecondary);

		if (usesAnyPhosphorCan && !supportsPhosphor) {
			__result = CreateBlockedPhosphorAction(sprayer);
			__state = true;
			return false;
		}

		if (sign == null && tape == null) return true;

		if (SignPaintHandler.TryHandle(
			__instance, sign, attack, sprayer,
			primaryCan, secondaryCan, primaryPhosphorCan, secondaryPhosphorCan,
			supportsSecondary, doAction, out Thing.DelayedActionInstance directResult
		)) {
			__state = true;
			__result = directResult;
			return false;
		}

		PaintRequest req = new(__instance, sign, tape, supportsSecondary, primaryCan, secondaryCan, primaryPhosphorCan, secondaryPhosphorCan);
		if (!ShouldInterceptPaint(__instance, sprayer, usesAnyPhosphorCan, req)) return true;

		__state = true;
		__result = ExecuteInterceptedPaint(__instance, attack.SourceItem, sprayer, req, doAction);
		return false;
#pragma warning restore Harmony003
	}

	private static PhosphorSprayCan GetPhosphorComponent(SprayCan can) =>
		can != null ? can.GetComponent<PhosphorSprayCan>() : null;

	private static Thing.DelayedActionInstance CreateBlockedPhosphorAction(ISprayer sprayer) =>
		new Thing.DelayedActionInstance {
			Duration = sprayer.TimeToUse(),
			ActionMessage = ActionStrings.Paint
		}.Fail(PhosphorUnsupportedMessage);

	private static bool ShouldInterceptPaint(Thing target, ISprayer sprayer, bool usesAnyPhosphorCan, in PaintRequest req) {
		if (usesAnyPhosphorCan || req.CurrentlyHasPhosphor || req.Tape != null) return true;
		if (req.Sign != null && (req.Sign.IsStripLabel || req.Sign.IsDecal) && !target.IsPaintable) return true;
		return IsSameVanillaPrimary(target, sprayer) && req.SupportsSecondary && req.CurrentSecondarySwatch != req.DesiredSecondarySwatch;
	}

	private static bool IsSameVanillaPrimary(Thing target, ISprayer sprayer) {
		Material paintMat = sprayer.GetPaintMaterial();
		if (paintMat == null) return false;
		Material currentMat = target.CustomColor?.Normal != null ? target.CustomColor.Normal : target.PaintableMaterial;
		return currentMat == paintMat;
	}

	private static Thing.DelayedActionInstance ExecuteInterceptedPaint(
		Thing target,
		DynamicThing sourceItem,
		ISprayer sprayer,
		in PaintRequest req,
		bool doAction
	) {
		Thing.DelayedActionInstance action = new() {
			Duration = sprayer.TimeToUse(),
			ActionMessage = ActionStrings.Paint
		};

		if (TryFailBasicChecks(action, sourceItem, sprayer)) {
			return action;
		}

		bool primaryMatches = req.PrimaryMatches;
		bool secondaryMatches = req.SecondaryMatches;
		if (primaryMatches && secondaryMatches) {
			return action.Fail(GameStrings.CantPaintSameColour);
		}

		if (doAction && GameManager.RunSimulation) {
			ApplyInterceptedPaintOnServer(target, sourceItem as SprayGun, sprayer, req, primaryMatches, secondaryMatches);
		}
		return action;
	}

	private static void ApplyInterceptedPaintOnServer(
		Thing target,
		SprayGun gun,
		ISprayer sprayer,
		in PaintRequest req,
		bool primaryMatches,
		bool secondaryMatches
	) {
		ConsumeDualPaintCans(target, gun, sprayer, req.SecondaryCan, req.SupportsSecondary, primaryMatches, secondaryMatches);

		if (req.DesiredP1 == PhosphorColorId.None && req.DesiredPrimarySwatch >= 0 && req.CurrentPrimarySwatch != req.DesiredPrimarySwatch) {
			OnServer.SetCustomColor(target, req.DesiredPrimarySwatch);
		}

		ApplyPaintChannels(target, req.Sign, req.Tape, req.DesiredSecondarySwatch, req.DesiredP1, req.DesiredP2);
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
		if (!ShouldRunPaintPostfix(__state, doAction, __result)) return;

		ResolvePaintTarget(__instance, out SignController sign, out ITapeColourChannels tape, out _, out bool supportsSecondary);
		if (sign == null && tape == null) return;

#pragma warning disable Harmony003
		if (attack.SourceItem is SprayGun gun) {
			HandleSprayGunPostfix(__instance, gun, sign, tape, supportsSecondary);
		} else if (attack.SourceItem is SprayCan can && GetPhosphorComponent(can) == null) {
			ApplyPaintChannels(__instance, sign, tape, -1, PhosphorColorId.None, PhosphorColorId.None);
		}
#pragma warning restore Harmony003
	}

	private static bool ShouldRunPaintPostfix(bool handledInPrefix, bool doAction, Thing.DelayedActionInstance result) =>
		!handledInPrefix && doAction && GameManager.RunSimulation && result != null && !result.IsDisabled;

	private static void HandleSprayGunPostfix(
		Thing target,
		SprayGun gun,
		SignController sign,
		ITapeColourChannels tape,
		bool supportsSecondary
	) {
		SprayerMkIICompat.TryGetSprayCans(gun, out SprayCan primary, out SprayCan secondary);
		if (GetPhosphorComponent(primary) != null || GetPhosphorComponent(secondary) != null) {
			return; // Handled in Prefix
		}

		int newSecondary = supportsSecondary ? GetCanSwatchIndex(secondary) : -1;
		int currentSecondary = sign != null ? sign.SecondaryColorIndex : tape.SecondaryColorIndex;
		if (ShouldConsumeSecondaryCan(supportsSecondary, secondary, newSecondary, currentSecondary)) {
			SprayerMkIICompat.TryConsumeSprayCan(gun, secondary, target);
		}
		ApplyPaintChannels(target, sign, tape, newSecondary, PhosphorColorId.None, PhosphorColorId.None);
	}

	private static bool ShouldConsumeSecondaryCan(bool supportsSecondary, SprayCan secondary, int newSecondary, int currentSecondary) =>
		supportsSecondary && secondary != null && !secondary.IsEmpty && newSecondary >= 0 && newSecondary != currentSecondary;

	private static void ResolvePaintTarget(
		Thing thing,
		out SignController sign,
		out ITapeColourChannels tape,
		out bool supportsPhosphor,
		out bool supportsSecondary
	) {
		sign = thing is Structure ? thing.GetComponent<SignController>() : null;
		tape = sign == null ? thing.GetComponent<ITapeColourChannels>() : null;
		supportsPhosphor = (sign != null && !sign.IsBacklit && !sign.HasActivePicture) || tape != null;
		supportsSecondary = (sign != null && !sign.HasActivePicture && !sign.IsDecal) || (tape != null && tape.SupportsSecondary);
	}

	/// <summary>Returns the vanilla paint swatch index for <paramref name="can"/>, or <c>-1</c> if unavailable.</summary>
	internal static int GetCanSwatchIndex(SprayCan can) =>
		AttackInteractionHelper.GetCanSwatchIndex(can);

	/// <summary>Returns <c>true</c> when a target paint channel already matches the desired phosphor or swatch colour.</summary>
	internal static bool MatchesChannel(PhosphorColorId desiredP, int desiredSwatch, PhosphorColorId currentP, int currentSwatch) =>
		desiredP != PhosphorColorId.None
			? currentP == desiredP
			: currentP == PhosphorColorId.None && currentSwatch == desiredSwatch;

	/// <summary>Fails <paramref name="action"/> when the sprayer tool is powered off or out of paint.</summary>
	internal static bool TryFailBasicChecks(Thing.DelayedActionInstance action, DynamicThing sourceItem, ISprayer sprayer) {
		if (sourceItem is Tool { OnOff: false } tool) {
			action.Fail(GameStrings.CannotUseWhenNotOn, tool.ToTooltip());
			return true;
		}
		if (sprayer.IsEmpty) {
			action.Fail(GameStrings.NotEnoughSprayPaint, sprayer.ToTooltip());
			return true;
		}
		return false;
	}

	/// <summary>Consumes paint from the primary sprayer and/or secondary can for changed channels.</summary>
	internal static void ConsumeDualPaintCans(
		Thing target,
		SprayGun gun,
		ISprayer sprayer,
		SprayCan secondaryCan,
		bool supportsSecondary,
		bool primaryMatches,
		bool secondaryMatches
	) {
		if (!primaryMatches) {
			sprayer.OnUseItem(sprayer.GetUseAmount(), target);
		}
		if (supportsSecondary && !secondaryMatches && secondaryCan != null && !secondaryCan.IsEmpty) {
			SprayerMkIICompat.TryConsumeSprayCan(gun, secondaryCan, target);
		} else if (primaryMatches) {
			sprayer.OnUseItem(sprayer.GetUseAmount(), target);
		}
	}

	private static void ApplyPaintChannels(
		Thing owner,
		SignController sign,
		ITapeColourChannels tape,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		if (sign != null) {
			ApplySignPaintChannels(sign, secondaryColorIndex, primaryPhosphor, secondaryPhosphor);
		} else if (tape != null) {
			ApplyTapePaintChannels(owner, tape, secondaryColorIndex, primaryPhosphor, secondaryPhosphor);
		}
	}

	private static void ApplySignPaintChannels(
		SignController sign,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		if (sign.SecondaryColorIndex == secondaryColorIndex
			&& sign.PrimaryPhosphor == primaryPhosphor
			&& sign.SecondaryPhosphor == secondaryPhosphor) {
			return;
		}
		sign.SecondaryColorIndex = secondaryColorIndex;
		sign.PrimaryPhosphor = primaryPhosphor;
		sign.SecondaryPhosphor = secondaryPhosphor;
		sign.ApplyAndSyncConfig();
	}

	private static void ApplyTapePaintChannels(
		Thing owner,
		ITapeColourChannels tape,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		int secIdx = tape.SupportsSecondary ? secondaryColorIndex : -1;
		PhosphorColorId p2 = tape.SupportsSecondary ? secondaryPhosphor : PhosphorColorId.None;
		if (tape.SecondaryColorIndex == secIdx
			&& tape.PrimaryPhosphor == primaryPhosphor
			&& tape.SecondaryPhosphor == p2) {
			return;
		}
		tape.SecondaryColorIndex = secIdx;
		tape.PrimaryPhosphor = primaryPhosphor;
		tape.SecondaryPhosphor = p2;
		tape.RefreshColors();
		SignageNetwork.SendTapeColor(owner, secIdx, primaryPhosphor, p2);
	}
}
