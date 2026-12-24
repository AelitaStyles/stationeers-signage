// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using HarmonyLib;
using Signage.Pictures;

namespace Signage.Patches;

/// <summary>
/// Routes vanilla PictureFrame lifecycle, save/load, and join-sync hooks to <see cref="PictureFrameController"/>.
/// </summary>
[HarmonyPatch(typeof(PictureFrame))]
public static class PictureFramePatches {
	[HarmonyPostfix]
	[HarmonyPatch(nameof(PictureFrame.Awake))]
	private static void AwakePostfix(PictureFrame __instance) {
		PictureFrameController controller = __instance.GetComponent<PictureFrameController>();
		if (controller != null && controller.IsDecal) {
			controller.BindDecalMaterialToFrame();
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PictureFrame.Start))]
	private static void StartPostfix(PictureFrame __instance) {
		BuiltinPictureRegistry.AppendModPicturesToFrame(__instance);
		PictureFrameController controller = __instance.GetComponent<PictureFrameController>();
		if (controller != null) {
			controller.ApplyCurrentPicture();
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(PictureFrame.SerializeSave))]
	private static bool SerializeSavePrefix(PictureFrame __instance, ref ThingSaveData __result) {
		ThingSaveData savedData = new SignagePictureSaveData();
		__instance.InitialiseSaveData(ref savedData);
		__result = savedData;
		return false;
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PictureFrame.InitialiseSaveData))]
	private static void InitialiseSaveDataPostfix(PictureFrame __instance, ref ThingSaveData savedData) {
		if (savedData is SignagePictureSaveData data) {
			PictureFrameController controller = __instance.GetComponent<PictureFrameController>();
			if (controller != null) {
				data.SourceKind = (int)controller.SourceKind;
				data.ImageHash = controller.ImageHash ?? string.Empty;
				data.DecalScale = controller.DecalScale;
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PictureFrame.DeserializeSave))]
	private static void DeserializeSavePostfix(PictureFrame __instance, ThingSaveData savedData) {
		if (savedData is SignagePictureSaveData data) {
			PictureFrameController controller = __instance.GetComponent<PictureFrameController>();
			if (controller != null) {
				PictureSourceKind kind = PictureSanitizer.SanitizeSourceKind(data.SourceKind);
				controller.SourceKind = kind;
				controller.ImageHash = PictureFrameController.SanitizeImageHash(kind, data.ImageHash);
				controller.DecalScale = controller.IsDecal ? PictureDecalVisuals.ClampScale(data.DecalScale) : 1f;
				if (controller.SourceKind == PictureSourceKind.CustomBlob
					|| controller.SourceKind == PictureSourceKind.ModArtwork
					|| controller.IsDecal) {
					controller.ApplyCurrentPicture();
				}
			}
		}
	}
}
