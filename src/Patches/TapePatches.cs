using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using Signage.Networking;
using Signage.Paint;
using Signage.Tape;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Allows tape strips to be placed non-blocking on SmallGrid cells, propagates painted/phosphor
/// channels from a tape roll onto every placed strip, refreshes dynamic roll thumbnails, and
/// handles save/load and join-sync for tape colour channels.
/// </summary>
[HarmonyPatch]
public static class TapePatches {
	private static int _pendingRollPrimaryColor = -1;
	private static int _pendingRollSecondaryColor = -1;
	private static PhosphorColorId _pendingRollPrimaryPhosphor = PhosphorColorId.None;
	private static PhosphorColorId _pendingRollSecondaryPhosphor = PhosphorColorId.None;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(SmallGrid), nameof(SmallGrid.CanConstruct))]
	private static bool SmallGridCanConstructPrefix(SmallGrid __instance, ref CanConstructInfo __result) {
		if (__instance.GetComponent<TapeStrip>() != null) {
			__result = CanConstructInfo.ValidPlacement;
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(int), typeof(bool) })]
	private static void TapeSetCustomColorIntPostfix(Thing __instance) =>
		__instance.GetComponent<ITapeColorChannels>()?.RefreshColors();

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(bool) })]
	private static void TapeSetCustomColorBoolPostfix(Thing __instance) =>
		__instance.GetComponent<ITapeColorChannels>()?.RefreshColors();

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SetCustomColor), new[] { typeof(ColorSwatch) })]
	private static void TapeSetCustomColorSwatchPostfix(Thing __instance) =>
		__instance.GetComponent<ITapeColorChannels>()?.RefreshColors();

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.GetThumbnail), new Type[0])]
	private static bool TapeRollGetThumbnailPrefix(Thing __instance, ref Sprite __result) {
		TapeRoll roll = __instance.GetComponent<TapeRoll>();
		if (roll != null) {
			Sprite thumb = roll.GetOrCreateRollThumbnail();
			if (thumb != null) {
				__result = thumb;
				return false;
			}
		}
		return true;
	}

	// --- Propagate TapeRoll colours & phosphor channels to newly placed TapeStrip pieces ---

	[HarmonyPrefix]
	[HarmonyPatch(typeof(MultiConstructor), nameof(MultiConstructor.Construct), new[] {
		typeof(Grid3), typeof(Quaternion), typeof(int), typeof(Item), typeof(bool), typeof(ulong), typeof(int)
	})]
	private static void MultiConstructorConstructPrefix(MultiConstructor __instance) {
		TapeRoll roll = __instance.GetComponent<TapeRoll>();
		if (roll != null) {
			_pendingRollPrimaryColor = TextureUtility.GetCustomColorIndex(__instance);
			_pendingRollSecondaryColor = roll.SupportsSecondary ? roll.SecondaryColorIndex : -1;
			_pendingRollPrimaryPhosphor = roll.PrimaryPhosphor;
			_pendingRollSecondaryPhosphor = roll.SupportsSecondary ? roll.SecondaryPhosphor : PhosphorColorId.None;
		} else {
			ClearPendingRollState();
		}
	}

	[HarmonyFinalizer]
	[HarmonyPatch(typeof(MultiConstructor), nameof(MultiConstructor.Construct), new[] {
		typeof(Grid3), typeof(Quaternion), typeof(int), typeof(Item), typeof(bool), typeof(ulong), typeof(int)
	})]
	private static void MultiConstructorConstructFinalizer() => ClearPendingRollState();

	private static void ClearPendingRollState() {
		_pendingRollPrimaryColor = -1;
		_pendingRollSecondaryColor = -1;
		_pendingRollPrimaryPhosphor = PhosphorColorId.None;
		_pendingRollSecondaryPhosphor = PhosphorColorId.None;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Constructor), nameof(Constructor.SpawnConstruct))]
	private static void ConstructorSpawnConstructPostfix(Structure __result) {
		if (__result == null || !GameManager.RunSimulation) return;
		bool hasExtra = _pendingRollPrimaryColor >= 0
			|| _pendingRollSecondaryColor >= 0
			|| _pendingRollPrimaryPhosphor != PhosphorColorId.None
			|| _pendingRollSecondaryPhosphor != PhosphorColorId.None;
		if (!hasExtra) return;

		TapeStrip strip = __result.GetComponent<TapeStrip>();
		if (strip == null) return;

		if (_pendingRollPrimaryColor >= 0) {
			OnServer.SetCustomColor(__result, _pendingRollPrimaryColor);
		}
		strip.SecondaryColorIndex = strip.SupportsSecondary ? _pendingRollSecondaryColor : -1;
		strip.PrimaryPhosphor = _pendingRollPrimaryPhosphor;
		strip.SecondaryPhosphor = strip.SupportsSecondary ? _pendingRollSecondaryPhosphor : PhosphorColorId.None;
		strip.RefreshColors();
		if (strip.SecondaryColorIndex >= 0 || strip.PrimaryPhosphor != PhosphorColorId.None || strip.SecondaryPhosphor != PhosphorColorId.None) {
			SignageNetwork.SendTapeColor(__result, strip.SecondaryColorIndex, strip.PrimaryPhosphor, strip.SecondaryPhosphor);
		}
	}

	// --- Save / Load & Multiplayer Join Sync ---

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.SerializeSave))]
	private static bool TapeStripSerializeSavePrefix(Structure __instance, ref ThingSaveData __result) {
		if (__instance.GetComponent<TapeStrip>() != null) {
			ThingSaveData savedData = new TapeStripSaveData();
			__instance.InitialiseSaveData(ref savedData);
			__result = savedData;
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.InitialiseSaveData))]
	private static void TapeStripInitialiseSaveDataPostfix(Structure __instance, ref ThingSaveData savedData) {
		if (savedData is TapeStripSaveData data) {
			TapeStrip strip = __instance.GetComponent<TapeStrip>();
			if (strip != null) {
				data.SecondaryColorIndex = strip.SecondaryColorIndex;
				data.PrimaryPhosphor = (int)strip.PrimaryPhosphor;
				data.SecondaryPhosphor = (int)strip.SecondaryPhosphor;
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Structure), nameof(Structure.DeserializeSave))]
	private static void TapeStripDeserializeSavePostfix(Structure __instance, ThingSaveData savedData) {
		if (savedData is TapeStripSaveData data) {
			ApplySavedChannels(__instance.GetComponent<TapeStrip>(), data.SecondaryColorIndex, data.PrimaryPhosphor, data.SecondaryPhosphor);
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Stackable), nameof(Stackable.SerializeSave))]
	private static bool TapeRollSerializeSavePrefix(Stackable __instance, ref ThingSaveData __result) {
		if (__instance.GetComponent<TapeRoll>() != null) {
			ThingSaveData savedData = new TapeRollSaveData();
			__instance.InitialiseSaveData(ref savedData);
			__result = savedData;
			return false;
		}
		return true;
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Stackable), nameof(Stackable.InitialiseSaveData))]
	private static void TapeRollInitialiseSaveDataPostfix(Stackable __instance, ref ThingSaveData savedData) {
		if (savedData is TapeRollSaveData data) {
			TapeRoll roll = __instance.GetComponent<TapeRoll>();
			if (roll != null) {
				data.SecondaryColorIndex = roll.SecondaryColorIndex;
				data.PrimaryPhosphor = (int)roll.PrimaryPhosphor;
				data.SecondaryPhosphor = (int)roll.SecondaryPhosphor;
			}
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Stackable), nameof(Stackable.DeserializeSave))]
	private static void TapeRollDeserializeSavePostfix(Stackable __instance, ThingSaveData saveData) {
		if (saveData is TapeRollSaveData data) {
			ApplySavedChannels(__instance.GetComponent<TapeRoll>(), data.SecondaryColorIndex, data.PrimaryPhosphor, data.SecondaryPhosphor);
		}
	}

	private static void ApplySavedChannels(ITapeColorChannels target, int secondaryColorIndex, int rawPrimary, int rawSecondary) {
		if (target == null) return;
		target.SecondaryColorIndex = secondaryColorIndex;
		target.PrimaryPhosphor = SanitizePhosphor(rawPrimary);
		target.SecondaryPhosphor = SanitizePhosphor(rawSecondary);
		target.RefreshColors();
	}

	private static PhosphorColorId SanitizePhosphor(int raw) =>
		raw >= 0 && raw <= byte.MaxValue && Enum.IsDefined(typeof(PhosphorColorId), (byte)raw)
			? (PhosphorColorId)raw
			: PhosphorColorId.None;

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.SerializeOnJoin))]
	private static void TapeSerializeOnJoinPostfix(Thing __instance, RocketBinaryWriter writer) {
		ITapeColorChannels target = __instance.GetComponent<ITapeColorChannels>();
		if (target == null) return;
		writer.WriteInt32(target.SecondaryColorIndex);
		writer.WriteByte((byte)target.PrimaryPhosphor);
		writer.WriteByte((byte)target.SecondaryPhosphor);
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(Thing), nameof(Thing.DeserializeOnJoin))]
	private static void TapeDeserializeOnJoinPostfix(Thing __instance, RocketBinaryReader reader) {
		ITapeColorChannels target = __instance.GetComponent<ITapeColorChannels>();
		if (target == null) return;
		int secondaryColor = reader.ReadInt32();
		byte p1 = reader.ReadByte();
		byte p2 = reader.ReadByte();
		ApplySavedChannels(target, secondaryColor, p1, p2);
	}
}
