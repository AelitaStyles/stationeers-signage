// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace Signage.Doors;

/// <summary>
/// Text rules and label layout for two-sided doors. The front label is the door's name; the back
/// label is stored separately in <see cref="DoorSideLabels"/>.
/// </summary>
public static class DoorLabelText {
	/// <summary>Maximum plain-text length written to <c>Door.CustomName</c>.</summary>
	public const int MaxCustomNameLength = DoorLabelFormatter.MaxCustomNameLength;

	/// <summary>Separator used by Creative Freedom to pack both sides into one name.</summary>
	private const string LegacySeparator = "@@";

	/// <summary>Returns <c>true</c> if <paramref name="thing"/> is a door with a label on each side.</summary>
	public static bool IsTwoSided(object thing) => thing is Door door && door.DoorLabels != null && door.DoorLabels.Count >= 2;

	/// <summary>Normalises newlines, trims surrounding whitespace, and clamps to the door label safety limit.</summary>
	public static string Clean(string text) => DoorLabelFormatter.Clean(text);

	/// <summary>
	/// Moves a <c>Front@@Back</c> name from Creative Freedom onto the door's own front and back labels.
	/// An empty side becomes a blank label, and a back that repeats the front is stored as "same as front".
	/// </summary>
	public static void MigrateLegacyName(Door door) {
		if (!IsTwoSided(door) || door.CustomName == null) {
			return;
		}
		string[] parts = door.CustomName.Split(new[] { LegacySeparator }, 3, System.StringSplitOptions.None);
		if (parts.Length < 2) {
			return;
		}

		string front = Clean(parts[0]);
		string back = Clean(parts[1]);
		door.CustomName = DoorLabelFormatter.ToCustomName(front, door.SourcePrefab != null ? door.SourcePrefab.DisplayName : door.PrefabName);
		DoorSideLabels.Set(door, new DoorLabelState {
			Front = front,
			Back = back == front ? string.Empty : back,
			FrontKind = front.Length == 0 ? DoorLabelKind.Blank : DoorLabelKind.Text,
			BackKind = back.Length == 0 ? DoorLabelKind.Blank : DoorLabelKind.Text
		}, broadcast: false);
	}

	/// <summary>Writes the front and back text or icons to the two label meshes.</summary>
	public static void ApplyLabels(Door door) {
		if (door == null || door.DoorLabels == null) {
			return;
		}
		DoorLabelState state = DoorSideLabels.Get(door);
		string frontText = !string.IsNullOrEmpty(state.Front) ? state.Front : door.DisplayName;

		for (int i = 0; i < door.DoorLabels.Count; i++) {
			TextMesh mesh = door.DoorLabels[i];
			if (mesh == null) {
				continue;
			}
			bool isBack = i > 0;
			DoorLabelKind kind = state.KindOf(isBack);
			if (kind == DoorLabelKind.Icon) {
				mesh.text = string.Empty;
				DoorLabelTmpOverlay.Hide(mesh);
				DoorLabelIcon.Show(mesh, state.IconKeyOf(isBack));
			} else if (kind == DoorLabelKind.Blank) {
				mesh.text = string.Empty;
				DoorLabelTmpOverlay.Hide(mesh);
				DoorLabelIcon.Hide(mesh);
			} else {
				DoorLabelIcon.Hide(mesh);
				string text = isBack && !string.IsNullOrEmpty(state.Back) ? state.Back : frontText;
				DoorLabelTmpOverlay.Show(mesh, text);
			}
		}
	}
}
