// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Util;
using HarmonyLib;
using Signage.Tape;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Fixes the vanilla FaceMount placement bug where Sign and PictureFrame kits start upside down
/// or flip 180 degrees vertically when aiming across opposite walls or moving from floor/ceiling to a wall.
/// </summary>
[HarmonyPatch]
public static class PlacementPatches {
	private static float _userRollDegrees;

	private static bool IsUprightSignOrPicture(Structure structure) {
		if (structure == null) return false;
		if (structure is PictureFrame) return true;
		return structure is Sign && structure.GetComponent<TapeStrip>() == null;
	}

	[HarmonyPatch(
		typeof(ExtensionMethods),
		nameof(ExtensionMethods.RotateOnto),
		typeof(Transform), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float)
	)]
	[HarmonyPrefix]
	private static bool RotateOntoPrefix(Transform transform, Vector3 forward, Vector3 target, Vector3 relativeTo) {
		Structure cursor = InventoryManager.ConstructionCursor;
		if (!IsUprightSignOrPicture(cursor) || transform != cursor.ThingTransform) return true;
		if (!RocketMath.Approximately(relativeTo, Vector3.zero)) return true;
		if (Vector3.Dot(forward, target) >= 0f) return true;

		// Vanilla rotates 180 deg around Cross(transform.up, forward) (= right), pitching the cursor upside down.
		// Yaw 180 deg around transform.up instead so signs and picture frames stay upright on opposite walls.
		Vector3 axis = transform.up;
		if (RocketMath.Approximately(Vector3.Cross(axis, forward), Vector3.zero)) {
			axis = transform.right;
		}
		transform.Rotate(axis, 180f, Space.World);
		return false;
	}

	[HarmonyPatch(typeof(InventoryManager), nameof(InventoryManager.UpdatePlacement), typeof(Structure))]
	[HarmonyPrefix]
	private static void UpdatePlacementPrefix(out Structure __state) {
		__state = InventoryManager.ConstructionCursor;
	}

	[HarmonyPatch(typeof(InventoryManager), nameof(InventoryManager.UpdatePlacement), typeof(Structure))]
	[HarmonyPostfix]
	private static void UpdatePlacementPostfix(Structure __state) {
		Structure cursor = InventoryManager.ConstructionCursor;
		if (!IsUprightSignOrPicture(cursor)) return;

		if (__state == null || !IsUprightSignOrPicture(__state)) {
			_userRollDegrees = 0f;
			if (cursor.ThingTransform != null) {
				cursor.ThingTransform.rotation = Quaternion.identity;
				InventoryManager.CurrentRotation = Quaternion.identity;
			}
		}
	}

	[HarmonyPatch(typeof(InventoryManager), "PlacementMode")]
	[HarmonyPostfix]
	private static void PlacementModePostfix() {
		Structure cursor = InventoryManager.ConstructionCursor;
		if (!IsUprightSignOrPicture(cursor)) return;
		if (cursor.PlacementType != PlacementSnap.FaceMount) return;
		if (KeyManager.GetButton(KeyMap.QuantityModifier)) return;

		if (KeyManager.GetButtonUp(KeyMap.RotateRollRight)) {
			_userRollDegrees = (_userRollDegrees + 90f) % 360f;
		}
		if (KeyManager.GetButtonUp(KeyMap.RotateRollLeft)) {
			_userRollDegrees = (_userRollDegrees - 90f) % 360f;
		}

		Transform t = cursor.ThingTransform;
		if (t == null) return;

		Vector3 forward = t.forward;
		bool onMountableWall = CursorManager.CursorThing is Structure target && target.AllowMounting;
		float maxUpDot = onMountableWall ? 0.5f : 0.99f;
		if (Mathf.Abs(Vector3.Dot(forward, Vector3.up)) < maxUpDot) {
			t.rotation = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.AngleAxis(_userRollDegrees, Vector3.forward);
		}
	}
}
