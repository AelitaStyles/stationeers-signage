using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Signage.Signs;
using Signage.UI;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Intercepts Labeller interactions on Signage signs, strip labels, picture frames, and decals
/// to open the appropriate picker modal instead of the plain text rename dialog.
/// </summary>
[HarmonyPatch]
public static class ToolInteractionPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(Labeller), nameof(Labeller.Rename))]
	private static bool LabellerRenamePrefix(Labeller __instance, Thing thing) {
		if (thing is Device device) {
			SignController sign = device.GetComponent<SignController>();
			if (sign != null) {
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
			}
		}

		if (thing is PictureFrame frame) {
			PicturePickerUI.OpenForFrame(frame);
			return false;
		}

		return true;
	}
}
