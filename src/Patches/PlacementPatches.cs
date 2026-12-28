// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Util;
using HarmonyLib;
using Signage.Pictures;
using Signage.Signs;
using Signage.TankLabels;
using Signage.Tape;
using UnityEngine;

namespace Signage.Patches;

/// <summary>
/// Fixes the vanilla FaceMount placement bug where Sign and PictureFrame kits start upside down
/// or flip 180 degrees vertically when aiming across opposite walls or moving from floor/ceiling to a wall,
/// and aligns SmallGrid tape pieces flush onto the aimed wall, floor, or ceiling face with safe C-key rotation.
/// </summary>
[HarmonyPatch]
public static class PlacementPatches {
	private static float _userRollDegrees;
	private static bool _tapeManualOverride;
	private static Vector3 _lastTapeSurfaceNormal;
	private static int _tapeRollSteps;

	/// <summary>
	/// Resets placement rotation tracking when leaving a world.
	/// </summary>
	internal static void ClearSessionState() {
		_userRollDegrees = 0f;
		_tapeManualOverride = false;
		_lastTapeSurfaceNormal = Vector3.zero;
		_tapeRollSteps = 0;
	}

	private static bool IsUprightSignOrPicture(Structure structure) {
		if (structure == null) return false;
		if (structure is PictureFrame) return true;
		return structure is Sign
			&& structure.GetComponent<TapeStrip>() == null
			&& structure.GetComponent<TankLabel>() == null;
	}

	private static bool IsTapeStrip(Structure structure) =>
		structure != null && structure.GetComponent<TapeStrip>() != null;

	private static bool IsTankLabel(Structure structure) =>
		structure != null && structure.GetComponent<TankLabel>() != null;

	private static void AlignTankLabelCursor(Structure cursor) {
		TankLabel tankLabel = cursor != null ? cursor.GetComponent<TankLabel>() : null;
		if (tankLabel == null || cursor.ThingTransform == null) return;

		RaycastHit hit = CursorManager.CursorHit;
		Structure aimedTank = hit.collider != null ? hit.collider.GetComponentInParent<Structure>() : null;
		if (TankLabel.IsSupportedTank(aimedTank)) {
			Transform tankTf = aimedTank.ThingTransform != null ? aimedTank.ThingTransform : aimedTank.transform;
			Vector3 outward = TankLabel.SnapCardinalOutward(tankTf, hit.point);
			Quaternion rot = Quaternion.LookRotation(outward, tankTf.up);
			cursor.ThingTransform.rotation = rot;
			InventoryManager.CurrentRotation = rot;
			tankLabel.FitToTank(aimedTank);
		} else {
			tankLabel.FitToTank(null);
		}
	}

	private static Vector3 SnapToCardinalAxis(float x, float y, float z) {
		float ax = Mathf.Abs(x);
		float ay = Mathf.Abs(y);
		float az = Mathf.Abs(z);
		if (ay >= ax && ay >= az) {
			return y >= 0f ? Vector3.up : Vector3.down;
		}
		if (ax >= az) {
			return x >= 0f ? Vector3.right : Vector3.left;
		}
		return z >= 0f ? Vector3.forward : Vector3.back;
	}

	private static bool TryGetAimedSurfaceNormal(out Vector3 cardinalNormal) {
		RaycastHit hit = CursorManager.CursorHit;
		if (hit.collider != null && hit.normal.sqrMagnitude > 0.25f) {
			Vector3 n = hit.normal;
			cardinalNormal = SnapToCardinalAxis(n.x, n.y, n.z);
			return true;
		}
		cardinalNormal = Vector3.up;
		return false;
	}

	private static void ApplyTapeSurfaceAlignment(Structure cursor, Vector3 surfaceNormal) {
		Transform t = cursor.ThingTransform;
		if (t == null) return;

		Vector3 up = Mathf.Abs(Vector3.Dot(surfaceNormal, Vector3.up)) < 0.9f
			? Vector3.up
			: Vector3.forward;
		Quaternion rot = Quaternion.LookRotation(surfaceNormal, up) * Quaternion.AngleAxis(_tapeRollSteps * 90f, Vector3.forward);
		t.rotation = rot;
		InventoryManager.CurrentRotation = rot;
		_lastTapeSurfaceNormal = surfaceNormal;
	}

	[HarmonyPatch(typeof(SmartRotate), "_GetNext")]
	[HarmonyPrefix]
	private static bool SmartRotateGetNextPrefix(ISmartRotatable rotatable, bool isForward) {
		if (rotatable is not Structure structure || !IsTapeStrip(structure)) {
			return true;
		}

		// Tape pieces clone Sign (2D FaceMount permutation) with Grid placement, which overflows vanilla's
		// 6-element 3D OpenEndsPermutation. Rotate 90 deg in the tape's surface plane instead.
		Transform t = structure.ThingTransform;
		if (t != null) {
			float delta = isForward ? 90f : -90f;
			_tapeRollSteps = (_tapeRollSteps + (isForward ? 1 : 3)) & 3;
			t.Rotate(Vector3.forward, delta, Space.Self);
			InventoryManager.CurrentRotation = t.rotation;
			UIAudioManager.Play(SmartRotate.RotateBlueprintHash);
		}
		return false;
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
		if (IsTankLabel(cursor)) {
			AlignTankLabelCursor(cursor);
			return;
		}
		if (IsTapeStrip(cursor)) {
			if (!IsTapeStrip(__state)) {
				_tapeManualOverride = false;
				_lastTapeSurfaceNormal = Vector3.zero;
				_tapeRollSteps = 0;
			}
			if (!_tapeManualOverride) {
				Vector3 normal = TryGetAimedSurfaceNormal(out Vector3 hitNormal) ? hitNormal : Vector3.up;
				ApplyTapeSurfaceAlignment(cursor, normal);
			}
			return;
		}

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
		if (IsTankLabel(cursor)) {
			AlignTankLabelCursor(cursor);
			return;
		}
		if (IsTapeStrip(cursor)) {
			UpdateTapePlacementMode(cursor);
			return;
		}
		UpdateSignPlacementMode(cursor);
	}

	private static void UpdateTapePlacementMode(Structure cursor) {
		if (!KeyManager.GetButton(KeyMap.QuantityModifier) && WasAnyManualRotateKeyReleased()) {
			_tapeManualOverride = true;
		}
		if (!_tapeManualOverride && TryGetAimedSurfaceNormal(out Vector3 surfaceNormal) && surfaceNormal != _lastTapeSurfaceNormal) {
			ApplyTapeSurfaceAlignment(cursor, surfaceNormal);
		}
	}

	private static bool WasAnyManualRotateKeyReleased() =>
		KeyManager.GetButtonUp(KeyMap.RotateLeft)
		|| KeyManager.GetButtonUp(KeyMap.RotateRight)
		|| KeyManager.GetButtonUp(KeyMap.RotateUp)
		|| KeyManager.GetButtonUp(KeyMap.RotateDown)
		|| KeyManager.GetButtonUp(KeyMap.RotateRollLeft)
		|| KeyManager.GetButtonUp(KeyMap.RotateRollRight);

	private static void UpdateSignPlacementMode(Structure cursor) {
		if (!IsUprightSignOrPicture(cursor)
			|| cursor.PlacementType != PlacementSnap.FaceMount
			|| KeyManager.GetButton(KeyMap.QuantityModifier)) {
			return;
		}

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

/// <summary>
/// Prevents non-blocking flush decals from clobbering <see cref="SmallCell.Device"/> or existing
/// <see cref="SmallCell.Other"/> entries when sharing a small-grid cell with wall internals.
/// </summary>
[HarmonyPatch(typeof(SmallCell))]
public static class DecalGridPatches {
	[HarmonyPrefix]
	[HarmonyPatch(nameof(SmallCell.Add))]
	private static bool AddPrefix(SmallCell __instance, SmallGrid smallGridObjectGrid) {
		if (!IsFlushDecal(smallGridObjectGrid)) return true;

		if (__instance.Other == null) {
			__instance.Other = smallGridObjectGrid;
		}
		return false;
	}

	private static bool IsFlushDecal(SmallGrid smallGrid) {
		if (smallGrid is Sign) {
			return smallGrid.TryGetComponent(out SignController sign) && sign.IsDecal;
		}
		if (smallGrid is PictureFrame) {
			return smallGrid.TryGetComponent(out PictureFrameController frame) && frame.IsDecal;
		}
		return false;
	}
}
