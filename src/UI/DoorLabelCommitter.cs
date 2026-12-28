// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Signage.Doors;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.UI;

/// <summary>
/// Applies edited door label state to a <see cref="Door"/> across singleplayer and multiplayer,
/// and determines which side of a door the player camera is facing.
/// </summary>
internal static class DoorLabelCommitter {
	/// <summary>Returns the initial front text for editing, preferring stored Markdown over <c>DisplayName</c>.</summary>
	public static string ResolveInitialFront(Door door, DoorLabelState state) =>
		!string.IsNullOrEmpty(state.Front) ? state.Front : (door.DisplayName ?? string.Empty);

	/// <summary>Applies the edited front/back text and icon settings to <paramref name="door"/>.</summary>
	public static void Apply(
		Door door,
		Labeller labeller,
		string rawFront,
		string rawBack,
		DoorLabelKind frontKind,
		DoorLabelKind backKind,
		string frontIconKey,
		string backIconKey
	) {
		if (!door.IsAlive()) return;

		string front = DoorLabelText.Clean(rawFront);
		string back = DoorLabelText.Clean(rawBack);

		// A back that matches the front is stored as empty, so it keeps following the front.
		string fallbackName = door.SourcePrefab != null ? door.SourcePrefab.DisplayName : door.PrefabName;
		string customName = DoorLabelFormatter.ToCustomName(front, fallbackName);
		string backText = back == front ? string.Empty : back;

		if (GameManager.RunSimulation) {
			Thing.RenameThing(door.ReferenceId, customName);
		} else {
			NetworkClient.RenameThing(door.ReferenceId, customName);
		}

		DoorSideLabels.Set(door, new DoorLabelState {
			Front = front,
			Back = backText,
			FrontKind = frontKind,
			BackKind = backKind,
			FrontIconKey = frontIconKey,
			BackIconKey = backIconKey
		}, broadcast: true);
		if (labeller.IsAlive()) {
			labeller.PlaySound(Labeller.LabelConfirmHash);
		}
	}

	/// <summary>Returns <c>true</c> when the second label mesh is closer to the camera than the first.</summary>
	public static bool IsViewingBackLabel(Door door) {
		Camera cam = Camera.main;
		if (cam == null || door.DoorLabels.Count < 2 || door.DoorLabels[0] == null || door.DoorLabels[1] == null) {
			return false;
		}
		Vector3 eye = cam.transform.position;
		float front = (door.DoorLabels[0].transform.position - eye).sqrMagnitude;
		float back = (door.DoorLabels[1].transform.position - eye).sqrMagnitude;
		return back < front;
	}
}
