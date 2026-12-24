// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Signage.Compat;
using Signage.Paint;
using Signage.Patches;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Target surface resolved when spraying a Signage sign.
/// </summary>
internal enum SignPaintRegion {
	FrontFace,
	BackFace,
	Frame
}

/// <summary>
/// Handles independent front-face, back-face, and casing/frame spray painting for
/// Flag signs and Backlit signs (via bracket aim or Sprayer MkII's modifier key).
/// </summary>
internal static class SignPaintHandler {
	private const string PhosphorFrameMessage = "Only works on sign faces.";

	/// <summary>Resolved primary and secondary paint/phosphor channels requested for a sign face.</summary>
	private readonly struct DesiredFacePaint {
		public readonly PhosphorColorId P1;
		public readonly PhosphorColorId P2;
		public readonly int PrimarySwatch;
		public readonly int SecondarySwatch;
		public readonly bool SupportsSecondary;

		public DesiredFacePaint(
			SprayCan primaryCan,
			SprayCan secondaryCan,
			PhosphorSprayCan primaryPhosphor,
			PhosphorSprayCan secondaryPhosphor,
			bool supportsSecondary
		) {
			SupportsSecondary = supportsSecondary;
			P1 = ResolveDesiredPhosphor(primaryCan, primaryPhosphor);
			P2 = supportsSecondary ? ResolveDesiredPhosphor(secondaryCan, secondaryPhosphor) : PhosphorColorId.None;
			PrimarySwatch = P1 == PhosphorColorId.None ? PhosphorPaintPatches.GetCanSwatchIndex(primaryCan) : -1;
			SecondarySwatch = supportsSecondary && P2 == PhosphorColorId.None ? PhosphorPaintPatches.GetCanSwatchIndex(secondaryCan) : -1;
		}

		private static PhosphorColorId ResolveDesiredPhosphor(SprayCan can, PhosphorSprayCan phosphor) =>
			phosphor != null && can != null && !can.IsEmpty ? phosphor.PhosphorId : PhosphorColorId.None;
	}

	/// <summary>
	/// Intercepts spray actions targeting a Flag sign face or any custom-atlas sign frame.
	/// </summary>
	internal static bool TryHandle(
		Thing target,
		SignController sign,
		Attack attack,
		ISprayer sprayer,
		SprayCan primaryCan,
		SprayCan secondaryCan,
		PhosphorSprayCan primaryPhosphorCan,
		PhosphorSprayCan secondaryPhosphorCan,
		bool supportsSecondary,
		bool doAction,
		out Thing.DelayedActionInstance result
	) {
		result = null;
		if (sign == null) return false;

		SignPaintRegion region = SignPaintTargetResolver.ResolveRegion(sign, attack);
		if (region != SignPaintRegion.Frame && (!sign.IsFlagSign || sign.IsPictureSign)) {
			return false;
		}

#pragma warning disable Harmony003
		DynamicThing sourceItem = attack.SourceItem;
#pragma warning restore Harmony003

		if (region == SignPaintRegion.Frame) {
			result = ExecuteFramePaint(target, sign, sourceItem, sprayer, primaryCan, primaryPhosphorCan, secondaryPhosphorCan, doAction);
			return true;
		}

		DesiredFacePaint desired = new(primaryCan, secondaryCan, primaryPhosphorCan, secondaryPhosphorCan, supportsSecondary);
		result = region == SignPaintRegion.BackFace
			? ExecuteBackFacePaint(target, sign, sourceItem, sprayer, secondaryCan, desired, doAction)
			: ExecuteFrontFacePaint(target, sign, sourceItem, sprayer, secondaryCan, desired, doAction);
		return true;
	}

	private static Thing.DelayedActionInstance ExecuteFramePaint(
		Thing target,
		SignController sign,
		DynamicThing sourceItem,
		ISprayer sprayer,
		SprayCan primaryCan,
		PhosphorSprayCan primaryPhosphorCan,
		PhosphorSprayCan secondaryPhosphorCan,
		bool doAction
	) {
		Thing.DelayedActionInstance action = CreateAction(sprayer, "Paint Frame");
		if (PhosphorPaintPatches.TryFailBasicChecks(action, sourceItem, sprayer)) return action;

		if (primaryPhosphorCan != null || secondaryPhosphorCan != null) {
			return action.Fail(PhosphorFrameMessage);
		}

		int desiredSwatch = PhosphorPaintPatches.GetCanSwatchIndex(primaryCan);
		if (desiredSwatch < 0) return action.Fail(GameStrings.NotEnoughSprayPaint, sprayer.ToTooltip());
		if (SignRuntime.ResolveFrameColorIndex(sign) == desiredSwatch) return action.Fail(GameStrings.CantPaintSameColour);

		if (doAction && GameManager.RunSimulation) {
			sprayer.OnUseItem(sprayer.GetUseAmount(), target);
			sign.FrameColorIndex = desiredSwatch;
			sign.ApplyAndSyncConfig();
		}
		return action;
	}

	private static Thing.DelayedActionInstance ExecuteBackFacePaint(
		Thing target,
		SignController sign,
		DynamicThing sourceItem,
		ISprayer sprayer,
		SprayCan secondaryCan,
		in DesiredFacePaint desired,
		bool doAction
	) {
		Thing.DelayedActionInstance action = CreateAction(sprayer, "Paint Back");
		if (PhosphorPaintPatches.TryFailBasicChecks(action, sourceItem, sprayer)) return action;
		if (desired.P1 == PhosphorColorId.None && desired.PrimarySwatch < 0) {
			return action.Fail(GameStrings.NotEnoughSprayPaint, sprayer.ToTooltip());
		}

		int currentPrimary = SignRuntime.ResolveFacePrimarySwatchIndex(sign, isBackFace: true);
		int currentSecondary = sign.HasIndependentBackPaint ? sign.BackSecondaryColorIndex : sign.SecondaryColorIndex;
		bool primaryMatches = PhosphorPaintPatches.MatchesChannel(desired.P1, desired.PrimarySwatch, sign.ResolveBackPrimaryPhosphor(), currentPrimary);
		bool secondaryMatches = !desired.SupportsSecondary || PhosphorPaintPatches.MatchesChannel(desired.P2, desired.SecondarySwatch, sign.ResolveBackSecondaryPhosphor(), currentSecondary);
		if (primaryMatches && secondaryMatches) return action.Fail(GameStrings.CantPaintSameColour);

		if (doAction && GameManager.RunSimulation) {
			PhosphorPaintPatches.ConsumeDualPaintCans(target, sourceItem as SprayGun, sprayer, secondaryCan, desired.SupportsSecondary, primaryMatches, secondaryMatches);
			ApplyBackFaceState(sign, desired);
		}
		return action;
	}

	private static Thing.DelayedActionInstance ExecuteFrontFacePaint(
		Thing target,
		SignController sign,
		DynamicThing sourceItem,
		ISprayer sprayer,
		SprayCan secondaryCan,
		in DesiredFacePaint desired,
		bool doAction
	) {
		Thing.DelayedActionInstance action = CreateAction(sprayer, "Paint Front");
		if (PhosphorPaintPatches.TryFailBasicChecks(action, sourceItem, sprayer)) return action;
		if (desired.P1 == PhosphorColorId.None && desired.PrimarySwatch < 0) {
			return action.Fail(GameStrings.NotEnoughSprayPaint, sprayer.ToTooltip());
		}

		int currentPrimary = PrefabTextureHelper.GetCustomColorIndex(target);
		bool primaryMatches = PhosphorPaintPatches.MatchesChannel(desired.P1, desired.PrimarySwatch, sign.PrimaryPhosphor, currentPrimary);
		bool secondaryMatches = !desired.SupportsSecondary || PhosphorPaintPatches.MatchesChannel(desired.P2, desired.SecondarySwatch, sign.SecondaryPhosphor, sign.SecondaryColorIndex);
		if (primaryMatches && secondaryMatches) return action.Fail(GameStrings.CantPaintSameColour);

		if (doAction && GameManager.RunSimulation) {
			SnapshotIndependentChannelsIfInheriting(sign, currentPrimary);
			PhosphorPaintPatches.ConsumeDualPaintCans(target, sourceItem as SprayGun, sprayer, secondaryCan, desired.SupportsSecondary, primaryMatches, secondaryMatches);
			ApplyFrontFaceState(target, sign, currentPrimary, desired);
		}
		return action;
	}

	private static void ApplyBackFaceState(SignController sign, in DesiredFacePaint desired) {
		sign.BackPrimaryColorIndex = desired.PrimarySwatch;
		sign.BackSecondaryColorIndex = desired.SupportsSecondary ? desired.SecondarySwatch : -1;
		sign.BackPrimaryPhosphor = desired.P1;
		sign.BackSecondaryPhosphor = desired.SupportsSecondary ? desired.P2 : PhosphorColorId.None;
		sign.ApplyAndSyncConfig();
	}

	private static void ApplyFrontFaceState(Thing target, SignController sign, int currentPrimary, in DesiredFacePaint desired) {
		if (desired.P1 == PhosphorColorId.None && desired.PrimarySwatch >= 0 && currentPrimary != desired.PrimarySwatch) {
			OnServer.SetCustomColor(target, desired.PrimarySwatch);
		}
		sign.SecondaryColorIndex = desired.SupportsSecondary ? desired.SecondarySwatch : -1;
		sign.PrimaryPhosphor = desired.P1;
		sign.SecondaryPhosphor = desired.SupportsSecondary ? desired.P2 : PhosphorColorId.None;
		sign.ApplyAndSyncConfig();
	}

	private static void SnapshotIndependentChannelsIfInheriting(SignController sign, int currentFrontPrimary) {
		if (!sign.IsFlagSign) return;
		if (!sign.HasIndependentBackPaint) {
			sign.BackPrimaryColorIndex = currentFrontPrimary;
			sign.BackSecondaryColorIndex = sign.SecondaryColorIndex;
			sign.BackPrimaryPhosphor = sign.PrimaryPhosphor;
			sign.BackSecondaryPhosphor = sign.SecondaryPhosphor;
		}
		if (sign.FrameColorIndex == SignController.InheritColorIndex) {
			sign.FrameColorIndex = currentFrontPrimary;
		}
	}

	private static Thing.DelayedActionInstance CreateAction(ISprayer sprayer, string label) => new() {
		Duration = sprayer.TimeToUse(),
		ActionMessage = label
	};
}

/// <summary>
/// Resolves whether a spray attack targets a sign's front face, back face, or outer casing/frame.
/// </summary>
internal static class SignPaintTargetResolver {
	/// <summary>Determines which paintable region of <paramref name="sign"/> is targeted by <paramref name="attack"/>.</summary>
	internal static SignPaintRegion ResolveRegion(SignController sign, Attack attack) {
		if (sign == null) return SignPaintRegion.FrontFace;

		bool isLocal = AttackInteractionHelper.IsLocalAttacker(attack);
		if (sign.UsesCustomAtlas && SprayerMkIICompat.IsSinglePaintModifierHeld(isLocal)) {
			return SignPaintRegion.Frame;
		}
		if (sign.IsFlagSign && IsAimingAtBracket(sign, isLocal)) {
			return SignPaintRegion.Frame;
		}
		Vector3 viewerPos = isLocal && Camera.main != null
			? Camera.main.transform.position
			: AttackInteractionHelper.ResolveAttackerPosition(attack);
		if (sign.IsFlagSign && sign.IsLookingAtBackFace(viewerPos)) {
			return SignPaintRegion.BackFace;
		}
		return SignPaintRegion.FrontFace;
	}

	private static bool IsAimingAtBracket(SignController sign, bool isLocal) {
		// CursorHit.point is not sent in vanilla AttackWithMessage, so restrict bracket-aim detection
		// to singleplayer and listen-server host attacks where client preview and server execution agree.
		if (!isLocal || NetworkManager.IsClient || sign.FrontFaceRenderer == null) return false;

		RaycastHit hit = CursorManager.CursorHit;
		if (hit.collider == null || !hit.collider.transform.IsChildOf(sign.transform)) {
			return false;
		}
		MeshFilter mf = sign.FrontFaceRenderer.GetComponent<MeshFilter>();
		if (mf == null || mf.sharedMesh == null) return false;

		Vector3 localHit = sign.FrontFaceRenderer.transform.InverseTransformPoint(hit.point);
		// GlbDataParser negates X on import, placing the wall-mounting bracket on the -X side of the face bounds.
		return localHit.x < mf.sharedMesh.bounds.min.x;
	}
}
