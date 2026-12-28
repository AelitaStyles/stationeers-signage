// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using Assets.Scripts.Objects.Structures;
using Signage.Icons;
using Signage.Networking;
using UnityEngine;

namespace Signage.Doors;

/// <summary>What one side of a two-sided door shows.</summary>
public enum DoorLabelKind : byte {
	/// <summary>The door's text.</summary>
	Text = 0,

	/// <summary>An icon from <see cref="IconRegistry"/>.</summary>
	Icon = 1,

	/// <summary>Nothing.</summary>
	Blank = 2
}

/// <summary>
/// Label settings of a two-sided door: independent front and back Markdown text, and
/// what each side shows.
/// </summary>
public struct DoorLabelState {
	/// <summary>Front Markdown text. Empty falls back to the door's <c>DisplayName</c>.</summary>
	public string Front { get; set; }

	/// <summary>Back Markdown text. Empty means the back repeats the front.</summary>
	public string Back { get; set; }

	/// <summary>What the front shows.</summary>
	public DoorLabelKind FrontKind { get; set; }

	/// <summary>What the back shows.</summary>
	public DoorLabelKind BackKind { get; set; }

	/// <summary>Icon key shown on the front when <see cref="FrontKind"/> is <see cref="DoorLabelKind.Icon"/>.</summary>
	public string FrontIconKey { get; set; }

	/// <summary>Icon key shown on the back when <see cref="BackKind"/> is <see cref="DoorLabelKind.Icon"/>.</summary>
	public string BackIconKey { get; set; }

	/// <summary>Returns <c>true</c> if every field is at its default.</summary>
	public readonly bool IsDefault =>
		string.IsNullOrEmpty(Front)
		&& string.IsNullOrEmpty(Back)
		&& FrontKind == DoorLabelKind.Text
		&& BackKind == DoorLabelKind.Text
		&& string.IsNullOrEmpty(FrontIconKey)
		&& string.IsNullOrEmpty(BackIconKey);

	/// <summary>Returns the kind of the given side.</summary>
	public readonly DoorLabelKind KindOf(bool back) => back ? BackKind : FrontKind;

	/// <summary>Returns the icon key of the given side.</summary>
	public readonly string IconKeyOf(bool back) => (back ? BackIconKey : FrontIconKey) ?? string.Empty;

	/// <summary>Replaces unknown kinds and malformed icon keys with defaults.</summary>
	public void Sanitise() {
		Front = DoorLabelText.Clean(Front);
		Back = DoorLabelText.Clean(Back);
		if (!Enum.IsDefined(typeof(DoorLabelKind), FrontKind)) FrontKind = DoorLabelKind.Text;
		if (!Enum.IsDefined(typeof(DoorLabelKind), BackKind)) BackKind = DoorLabelKind.Text;
		FrontIconKey = IconRegistry.SanitizeKey(FrontIconKey);
		BackIconKey = IconRegistry.SanitizeKey(BackIconKey);
	}

	/// <summary>Packs the state into a single string for saving (v2 length-prefixed front + back).</summary>
	public readonly string Encode() {
		string front = Front ?? string.Empty;
		string back = Back ?? string.Empty;
		string header = $"v2,{(int)FrontKind},{(int)BackKind},{FrontIconKey ?? string.Empty},{BackIconKey ?? string.Empty},{front.Length}";
		return Stationeers.ModKit.PayloadEncoding.Encode(header + "\n" + front + back);
	}

	/// <summary>Reads a string produced by <see cref="Encode"/> (v1 or v2). Returns <c>false</c> if malformed.</summary>
	public static bool TryDecode(string encoded, out DoorLabelState state) {
		state = default;
		if (!Stationeers.ModKit.PayloadEncoding.TryDecode(encoded, out string text)) {
			return false;
		}
		int split = text.IndexOf('\n');
		if (split < 0) {
			return false;
		}
		string[] parts = text.Substring(0, split).Split(',');
		string body = text.Substring(split + 1);
		if (parts.Length == 6 && parts[0] == "v2") {
			return TryDecodeV2(parts, body, out state);
		}
		if (parts.Length == 4) {
			return TryDecodeV1(parts, body, out state);
		}
		return false;
	}

	private static bool TryDecodeV1(string[] parts, string body, out DoorLabelState state) {
		state = default;
		if (!TryParseKind(parts[0], out DoorLabelKind frontKind)
			|| !TryParseKind(parts[1], out DoorLabelKind backKind)) {
			return false;
		}
		state = new DoorLabelState {
			Front = string.Empty,
			Back = body,
			FrontKind = frontKind,
			BackKind = backKind,
			FrontIconKey = parts[2],
			BackIconKey = parts[3]
		};
		state.Sanitise();
		return true;
	}

	private static bool TryDecodeV2(string[] parts, string body, out DoorLabelState state) {
		state = default;
		if (!TryParseKind(parts[1], out DoorLabelKind frontKind)
			|| !TryParseKind(parts[2], out DoorLabelKind backKind)
			|| !int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int frontLen)
			|| frontLen < 0 || frontLen > body.Length) {
			return false;
		}
		state = new DoorLabelState {
			Front = body.Substring(0, frontLen),
			Back = body.Substring(frontLen),
			FrontKind = frontKind,
			BackKind = backKind,
			FrontIconKey = parts[3],
			BackIconKey = parts[4]
		};
		state.Sanitise();
		return true;
	}

	private static bool TryParseKind(string raw, out DoorLabelKind kind) {
		kind = DoorLabelKind.Text;
		if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
			|| value < 0 || value > byte.MaxValue) {
			return false;
		}
		kind = (DoorLabelKind)(byte)value;
		return true;
	}
}

/// <summary>Component holding a two-sided door's <see cref="DoorLabelState"/>.</summary>
public sealed class DoorSideLabels : MonoBehaviour {
	private DoorLabelState _state;

	/// <summary>Returns the door's label state, or the default if it has none.</summary>
	public static DoorLabelState Get(Door door) =>
		door != null && door.TryGetComponent(out DoorSideLabels labels) ? labels._state : default;

	/// <summary>
	/// Sets the door's label state, refreshes its label meshes, and optionally sends the change to peers.
	/// </summary>
	public static void Set(Door door, DoorLabelState state, bool broadcast) {
		if (!DoorLabelText.IsTwoSided(door)) {
			return;
		}

		state.Sanitise();
		if (!door.TryGetComponent(out DoorSideLabels labels)) {
			if (state.IsDefault) {
				return;
			}
			labels = door.gameObject.AddComponent<DoorSideLabels>();
		}

		labels._state = state;
		door.SetDoorLabel();
		if (broadcast) {
			SignageNetwork.SendDoorLabels(door);
		}
	}
}
