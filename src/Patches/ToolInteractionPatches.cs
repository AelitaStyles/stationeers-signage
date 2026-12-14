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
		bool hasAuthority = __instance?.ParentSlot?.Parent != null && __instance.ParentSlot.Parent.HasAuthority;

		if (thing is Structure structure) {
			SignController sign = structure.GetComponent<SignController>();
			if (sign != null) {
				if (!hasAuthority || GameManager.IsBatchMode) {
					return false;
				}

				bool backFace = sign.IsFlagSign && Camera.main != null
					&& sign.IsLookingAtBackFace(Camera.main.transform.position);

				if (sign.IsPictureSign) {
					PicturePickerUI.OpenForSign(sign, backFace);
					return false;
				}
				if (sign.IsIconSign || sign.IsFlagSign || sign.IsStationSign || sign.IsStripLabel) {
					SignPickerUI.Open(sign, backFace);
					return false;
				}

				// Plain 1x1 / 1x2 text signs: open UIKit's multi-line TextPromptModal
				Labeller labeller = __instance;
				TextPromptModal.Show(
					"Sign Text",
					structure.DisplayName ?? string.Empty,
					submitted => {
						if (structure == null) return;
						if (GameManager.RunSimulation) {
							Thing.RenameThing(structure.ReferenceId, submitted);
						} else {
							NetworkClient.RenameThing(structure.ReferenceId, submitted);
						}
						if (labeller != null) {
							labeller.PlaySound(Labeller.LabelConfirmHash);
						}
					},
					placeholder: "Enter sign text...",
					multiLine: true,
					characterLimit: 128,
					owner: structure);
				return false;
			}
		}

		if (thing is Door door && DoorLabelText.IsTwoSided(door)) {
			if (!hasAuthority || GameManager.IsBatchMode) {
				return false;
			}
			DoorLabelUI.Open(door, __instance);
			return false;
		}

		if (thing is PictureFrame frame) {
			if (!hasAuthority || GameManager.IsBatchMode) {
				return false;
			}
			PicturePickerUI.OpenForFrame(frame);
			return false;
		}

		return true;
	}
}
