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
using Stationeers.ScreenKit;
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
	[HarmonyPriority(Priority.High)]
	[HarmonyPatch(typeof(Labeller), nameof(Labeller.Rename))]
	private static bool LabellerRenamePrefix(Labeller __instance, Thing thing, bool __runOriginal) {
		if (!__runOriginal || ModalWindowBase.IsAnyModalOpen) {
			return false;
		}
		return !TryHandleSignageRename(__instance, thing, CanOpenLabellerUi(__instance));
	}

	private static bool TryHandleSignageRename(Labeller labeller, Thing thing, bool canOpenUi) {
		if (thing is Structure && thing.TryGetComponent(out SignController sign)) {
			if (canOpenUi) OpenSignEditor(sign);
			return true;
		}
		if (thing is Door door && DoorLabelText.IsTwoSided(door)) {
			if (canOpenUi) DoorLabelUI.Open(door, labeller);
			return true;
		}
		if (thing is PictureFrame frame) {
			if (canOpenUi) PicturePickerUI.OpenForFrame(frame);
			return true;
		}
		return false;
	}

	private static bool CanOpenLabellerUi(Labeller labeller) =>
		!GameManager.IsBatchMode
		&& labeller != null
		&& labeller.ParentSlot != null
		&& labeller.ParentSlot.Parent != null
		&& labeller.ParentSlot.Parent.HasAuthority;

	/// <summary>Opens Signage's appropriate editor modal for a registered third-party structure or sign.</summary>
	internal static bool TryOpenExternalEditor(Component target) {
		if (GameManager.IsBatchMode || ModalWindowBase.IsAnyModalOpen || target == null) {
			return false;
		}
		Structure structure = target as Structure ?? target.GetComponent<Structure>();
		if (!structure.IsAlive()) {
			return false;
		}
		SignController sign = Signage.Networking.SignageJoinStateSerializer.ResolveOrAttachSignController(structure);
		if (sign == null) {
			return false;
		}
		OpenSignEditor(sign);
		return true;
	}

	private static void OpenSignEditor(SignController sign) {
		bool backFace = sign.IsFlagSign && Camera.main != null
			&& sign.IsLookingAtBackFace(Camera.main.transform.position);

		if (sign.HasActivePicture) {
			PicturePickerUI.OpenForSign(sign, backFace);
			return;
		}
		SignPickerUI.Open(sign, backFace);
	}
}

/// <summary>Synchronises a sign structure's <c>CustomName</c> to a stripped plain-text summary.</summary>
internal static class PlainSignTextPrompt {
	/// <summary>Sets <paramref name="structure"/>'s <c>CustomName</c> to a stripped plain-text summary of <paramref name="rawText"/>.</summary>
	internal static void RenameThingStripped(Structure structure, string rawText) {
		if (!structure.IsAlive()) return;
		string stripped = SignMarkdown.StripToPlainName(rawText);
		string fallback = structure.SourcePrefab != null ? structure.SourcePrefab.DisplayName : structure.PrefabName;
		string name = stripped.Length > 0 ? stripped : (fallback ?? string.Empty);
		if (string.Equals(structure.DisplayName, name, System.StringComparison.Ordinal)) return;

		if (GameManager.RunSimulation) {
			Thing.RenameThing(structure.ReferenceId, name);
		} else {
			NetworkClient.RenameThing(structure.ReferenceId, name);
		}
	}
}
