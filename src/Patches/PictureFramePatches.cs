using System;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using HarmonyLib;
using Signage.Pictures;
using UnityEngine;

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
				controller.SourceKind = data.SourceKind >= 0 && data.SourceKind <= byte.MaxValue
					&& Enum.IsDefined(typeof(PictureSourceKind), (byte)data.SourceKind)
					? (PictureSourceKind)data.SourceKind
					: PictureSourceKind.Builtin;
				controller.ImageHash = data.ImageHash ?? string.Empty;
				controller.DecalScale = ClampDecalScale(data.DecalScale);
				if (controller.SourceKind == PictureSourceKind.CustomBlob || controller.IsDecal) {
					controller.ApplyCurrentPicture();
				}
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SerializeOnJoin))]
	private static void SerializeOnJoinPostfix(Thing __instance, RocketBinaryWriter writer) {
		if (__instance is PictureFrame pf) {
			PictureFrameController controller = pf.GetComponent<PictureFrameController>();
			writer.WriteByte(controller != null ? (byte)controller.SourceKind : (byte)0);
			writer.WriteString(controller?.ImageHash ?? string.Empty);
			writer.WriteSingle(controller != null ? controller.DecalScale : 1f);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.DeserializeOnJoin))]
	private static void DeserializeOnJoinPostfix(Thing __instance, RocketBinaryReader reader) {
		if (__instance is PictureFrame pf) {
			byte rawKind = reader.ReadByte();
			PictureSourceKind kind = Enum.IsDefined(typeof(PictureSourceKind), rawKind)
				? (PictureSourceKind)rawKind
				: PictureSourceKind.Builtin;
			string hash = reader.ReadString() ?? string.Empty;
			float decalScale = reader.ReadSingle();
			PictureFrameController controller = pf.GetComponent<PictureFrameController>();
			if (controller != null) {
				controller.SourceKind = kind;
				controller.ImageHash = hash;
				controller.DecalScale = ClampDecalScale(decalScale);
				if (kind == PictureSourceKind.CustomBlob || controller.IsDecal) {
					controller.ApplyCurrentPicture();
				}
			}
		}
	}

	private static float ClampDecalScale(float raw) =>
		(!float.IsNaN(raw) && !float.IsInfinity(raw) && raw > 0f)
			? Mathf.Clamp(raw, PictureFrameController.MinDecalScale, PictureFrameController.MaxDecalScale)
			: 1f;
}
