// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using HarmonyLib;
using Signage.Doors;
using Signage.Signs;
using Signage.UI;
using Stationeers.ModKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Intercepts Labeller interactions on Signage signs, strip labels, picture frames, and decals
/// to open the appropriate UIKit picker or text prompt modal instead of vanilla InputWindow.
/// </summary>
[HarmonyPatch]
public static class ToolInteractionPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.AttackWith))]
	private static bool PictureFrameAttackWithPrefix(
		Structure __instance,
		Attack attack,
		bool doAction,
		ref Thing.DelayedActionInstance __result
	) {
		if (__instance is not PictureFrame frame) {
			return true;
		}
#pragma warning disable Harmony003
		DynamicThing sourceItem = attack.SourceItem;
#pragma warning restore Harmony003
		if (sourceItem is not Labeller labeller) {
			return true;
		}

		Thing.DelayedActionInstance action = new() {
			Duration = 0f,
			ActionMessage = "Edit Picture"
		};
		if (!labeller.OnOff) {
			__result = action.Fail(GameStrings.DeviceNotOn);
			return false;
		}
		if (!labeller.IsOperable) {
			__result = action.Fail(GameStrings.DeviceNoPower);
			return false;
		}
		if (doAction) {
			labeller.Rename(frame);
		}
		__result = action;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Labeller), nameof(Labeller.Rename))]
	private static bool LabellerRenamePrefix(Labeller __instance, Thing thing) {
		bool canOpenUi = CanOpenLabellerUi(__instance);

		if (thing is Structure structure && structure.TryGetComponent(out SignController sign)) {
			if (canOpenUi) OpenSignEditor(__instance, structure, sign);
			return false;
		}
		if (thing is Door door && DoorLabelText.IsTwoSided(door)) {
			if (canOpenUi) DoorLabelUI.Open(door, __instance);
			return false;
		}
		if (thing is PictureFrame frame) {
			if (canOpenUi) PicturePickerUI.OpenForFrame(frame);
			return false;
		}
		return true;
	}

	private static bool CanOpenLabellerUi(Labeller labeller) =>
		!GameManager.IsBatchMode
		&& labeller != null
		&& labeller.ParentSlot != null
		&& labeller.ParentSlot.Parent != null
		&& labeller.ParentSlot.Parent.HasAuthority;

	private static void OpenSignEditor(Labeller labeller, Structure structure, SignController sign) {
		bool backFace = sign.IsFlagSign && Camera.main != null
			&& sign.IsLookingAtBackFace(Camera.main.transform.position);

		if (sign.IsPictureSign) {
			PicturePickerUI.OpenForSign(sign, backFace);
			return;
		}
		if (sign.IsIconSign || sign.IsFlagSign || sign.IsStationSign || sign.IsStripLabel || sign.IsDecal) {
			SignPickerUI.Open(sign, backFace);
			return;
		}

		PlainSignTextPrompt.Show(labeller, structure);
	}
}

/// <summary>Opens UIKit's multi-line text prompt modal for plain 1x1 and 1x2 text signs.</summary>
internal static class PlainSignTextPrompt {
	/// <summary>Opens the multi-line text prompt modal for renaming a plain 1x1 or 1x2 text sign.</summary>
	internal static void Show(Labeller labeller, Structure structure) {
		TextPromptModal.Show(
			"Sign Text",
			structure.DisplayName ?? string.Empty,
			submitted => {
				if (!structure.IsAlive()) return;
				if (GameManager.RunSimulation) {
					Thing.RenameThing(structure.ReferenceId, submitted);
				} else {
					NetworkClient.RenameThing(structure.ReferenceId, submitted);
				}
				if (labeller.IsAlive()) {
					labeller.PlaySound(Labeller.LabelConfirmHash);
				}
			},
			placeholder: "Enter sign text...",
			multiLine: true,
			characterLimit: 128,
			owner: structure);
	}
}
