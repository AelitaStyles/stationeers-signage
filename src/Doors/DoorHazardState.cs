// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using Signage.Paint;

namespace Signage.Doors;

/// <summary>
/// Hazard tape configuration for one side (front or back) of a supported door.
/// </summary>
public struct DoorHazardSideState : IEquatable<DoorHazardSideState> {
	/// <summary>Upper bound for valid paint swatch indices.</summary>
	public const int MaxColorIndex = 64;

	/// <summary>Whether hazard tape is applied on this side.</summary>
	public bool Enabled { get; set; }

	/// <summary>Primary stripe paint swatch index (<c>-1</c> for default yellow).</summary>
	public int PrimaryColor { get; set; }

	/// <summary>Secondary stripe paint swatch index (<c>-1</c> for default black).</summary>
	public int SecondaryColor { get; set; }

	/// <summary>Primary stripe photoluminescent variant.</summary>
	public PhosphorColorId PrimaryPhosphor { get; set; }

	/// <summary>Secondary stripe photoluminescent variant.</summary>
	public PhosphorColorId SecondaryPhosphor { get; set; }

	/// <summary>Disabled default state with unpainted colours and no phosphor.</summary>
	public static DoorHazardSideState None => new() {
		Enabled = false,
		PrimaryColor = -1,
		SecondaryColor = -1,
		PrimaryPhosphor = PhosphorColorId.None,
		SecondaryPhosphor = PhosphorColorId.None
	};

	/// <summary>Clamps a colour swatch index to valid bounds (<c>-1</c>..64), mapping invalid values to <c>-1</c>.</summary>
	public static int SanitiseColorIndex(int value) => value >= -1 && value <= MaxColorIndex ? value : -1;

	/// <inheritdoc />
	public readonly bool Equals(DoorHazardSideState other) =>
		Enabled == other.Enabled
		&& PrimaryColor == other.PrimaryColor
		&& SecondaryColor == other.SecondaryColor
		&& PrimaryPhosphor == other.PrimaryPhosphor
		&& SecondaryPhosphor == other.SecondaryPhosphor;

	/// <inheritdoc />
	public override readonly bool Equals(object obj) => obj is DoorHazardSideState other && Equals(other);

	/// <inheritdoc />
	public override readonly int GetHashCode() {
		unchecked {
			int hash = Enabled ? 1 : 0;
			hash = (hash * 397) ^ PrimaryColor;
			hash = (hash * 397) ^ SecondaryColor;
			hash = (hash * 397) ^ (int)PrimaryPhosphor;
			return (hash * 397) ^ (int)SecondaryPhosphor;
		}
	}

	/// <summary>Returns <c>true</c> when both side states match.</summary>
	public static bool operator ==(DoorHazardSideState left, DoorHazardSideState right) => left.Equals(right);

	/// <summary>Returns <c>true</c> when either side state differs.</summary>
	public static bool operator !=(DoorHazardSideState left, DoorHazardSideState right) => !left.Equals(right);
}

/// <summary>
/// Per-side hazard tape state for a door.
/// </summary>
public struct DoorHazardState : IEquatable<DoorHazardState> {
	/// <summary>Hazard tape state for the front (<c>+Z</c>) face.</summary>
	public DoorHazardSideState Front { get; set; }

	/// <summary>Hazard tape state for the back (<c>-Z</c>) face.</summary>
	public DoorHazardSideState Back { get; set; }

	/// <summary>Empty state with hazard tape disabled on both sides.</summary>
	public static DoorHazardState None => new() {
		Front = DoorHazardSideState.None,
		Back = DoorHazardSideState.None
	};

	/// <summary>Returns <c>true</c> when neither side has hazard tape enabled.</summary>
	public readonly bool IsEmpty => !Front.Enabled && !Back.Enabled;

	/// <summary>Returns the state for the requested side.</summary>
	public readonly DoorHazardSideState OfSide(bool isBack) => isBack ? Back : Front;

	/// <summary>Returns a copy with the requested side replaced by <paramref name="side"/>.</summary>
	public readonly DoorHazardState WithSide(bool isBack, DoorHazardSideState side) =>
		isBack
			? new DoorHazardState { Front = Front, Back = side }
			: new DoorHazardState { Front = side, Back = Back };

	/// <summary>Serialises both sides into a compact pipe-and-comma string for save/join persistence.</summary>
	public readonly string Encode() =>
		string.Format(
			CultureInfo.InvariantCulture,
			"{0},{1},{2},{3},{4}|{5},{6},{7},{8},{9}",
			Front.Enabled ? 1 : 0, Front.PrimaryColor, Front.SecondaryColor, (int)Front.PrimaryPhosphor, (int)Front.SecondaryPhosphor,
			Back.Enabled ? 1 : 0, Back.PrimaryColor, Back.SecondaryColor, (int)Back.PrimaryPhosphor, (int)Back.SecondaryPhosphor
		);

	/// <summary>Parses a compact string produced by <see cref="Encode"/>.</summary>
	public static bool TryDecode(string encoded, out DoorHazardState state) {
		state = None;
		if (string.IsNullOrWhiteSpace(encoded)) return false;
		string[] sides = encoded.Split('|');
		if (sides.Length != 2
			|| !TryDecodeSide(sides[0], out DoorHazardSideState front)
			|| !TryDecodeSide(sides[1], out DoorHazardSideState back)) {
			return false;
		}
		state = new DoorHazardState { Front = front, Back = back };
		return true;
	}

	private static bool TryDecodeSide(string raw, out DoorHazardSideState side) {
		side = DoorHazardSideState.None;
		string[] parts = raw.Split(',');
		if (parts.Length != 5
			|| !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int enabled)
			|| !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c1)
			|| !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c2)
			|| !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int p1)
			|| !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int p2)) {
			return false;
		}

		side = new DoorHazardSideState {
			Enabled = enabled != 0,
			PrimaryColor = DoorHazardSideState.SanitiseColorIndex(c1),
			SecondaryColor = DoorHazardSideState.SanitiseColorIndex(c2),
			PrimaryPhosphor = PhosphorPalette.Sanitize(p1),
			SecondaryPhosphor = PhosphorPalette.Sanitize(p2)
		};
		return true;
	}

	/// <inheritdoc />
	public readonly bool Equals(DoorHazardState other) => Front.Equals(other.Front) && Back.Equals(other.Back);

	/// <inheritdoc />
	public override readonly bool Equals(object obj) => obj is DoorHazardState other && Equals(other);

	/// <inheritdoc />
	public override readonly int GetHashCode() {
		unchecked {
			return (Front.GetHashCode() * 397) ^ Back.GetHashCode();
		}
	}

	/// <summary>Returns <c>true</c> when both front and back states match.</summary>
	public static bool operator ==(DoorHazardState left, DoorHazardState right) => left.Equals(right);

	/// <summary>Returns <c>true</c> when either side state differs.</summary>
	public static bool operator !=(DoorHazardState left, DoorHazardState right) => !left.Equals(right);
}
