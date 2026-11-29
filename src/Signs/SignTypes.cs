// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using DLC;
using Signage.Icons;
using Signage.Pictures;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Layout template determining texture dimensions and editable sections for a sign or strip label.
/// </summary>
public enum SignLayoutMode {
	Text1x1 = 0,
	Text2x1 = 1,
	Icon1x1 = 2,
	IconArrow2x1 = 3,
	Picture1x1 = 4,
	Picture2x1 = 5,
	Station2x1 = 6,
	StripLabel = 7
}

/// <summary>
/// Mounting style for a sign structure.
/// </summary>
public enum SignMountMode {
	Flat = 0,
	Flag = 1
}

/// <summary>
/// Lighting hardware variant for a sign structure.
/// </summary>
public enum SignLightingMode {
	Standard = 0,
	Backlit = 1
}

/// <summary>
/// Visual state of the backup-battery status LED strip on sign casings.
/// </summary>
public enum BatteryLedState : byte {
	UnpoweredInset = 0,
	Off = 1,
	Red = 2,
	Yellow = 3,
	Green = 4,
	Blue = 5
}

/// <summary>
/// Vanilla Stationeers paint palette (matching <c>ColorType</c> indices 0–11) used by
/// Line Circle icons, Station nameplates, and Signage Console circuitboards.
/// </summary>
public static class TransitPalette {
	// Ordered to match Assets.Scripts.Objects.Motherboards.ColorType (0..11).
	public static readonly (string Name, Color Color)[] Swatches = {
		("Blue",   new Color(0.12f, 0.45f, 0.85f, 1f)), // 0
		("Gray",   new Color(0.46f, 0.50f, 0.54f, 1f)), // 1
		("Green",  new Color(0.18f, 0.62f, 0.27f, 1f)), // 2
		("Orange", new Color(0.92f, 0.46f, 0.10f, 1f)), // 3
		("Red",    new Color(0.84f, 0.18f, 0.18f, 1f)), // 4
		("Yellow", new Color(0.94f, 0.78f, 0.14f, 1f)), // 5
		("White",  new Color(0.92f, 0.94f, 0.96f, 1f)), // 6
		("Black",  new Color(0.11f, 0.13f, 0.16f, 1f)), // 7
		("Brown",  new Color(0.48f, 0.30f, 0.18f, 1f)), // 8
		("Khaki",  new Color(0.72f, 0.66f, 0.44f, 1f)), // 9
		("Pink",   new Color(0.85f, 0.24f, 0.52f, 1f)), // 10
		("Purple", new Color(0.54f, 0.22f, 0.70f, 1f))  // 11
	};

	public const int DefaultIndex = 0; // ColorType.Blue

	// Maps v1.0.0 TransitPalette indices (Red..White) to their closest vanilla ColorType index.
	private static readonly int[] LegacyToVanillaMap = {
		4,  // 0: Red    -> Red (4)
		3,  // 1: Orange -> Orange (3)
		5,  // 2: Yellow -> Yellow (5)
		2,  // 3: Green  -> Green (2)
		0,  // 4: Cyan   -> Blue (0)
		0,  // 5: Blue   -> Blue (0)
		0,  // 6: Indigo -> Blue (0)
		11, // 7: Purple -> Purple (11)
		10, // 8: Pink   -> Pink (10)
		8,  // 9: Brown  -> Brown (8)
		1,  // 10: Grey  -> Gray (1)
		6   // 11: White -> White (6)
	};

	/// <summary>
	/// Total number of valid colour indices (including DLC swatches so multiplayer peers always render them).
	/// </summary>
	public static int Count => GameManager.Instance != null && GameManager.ColorCount >= Swatches.Length
		? GameManager.ColorCount
		: Swatches.Length;

	/// <summary>
	/// True when the local player owns the Metallic Paints DLC, unlocking extra DLC swatches in pickers.
	/// </summary>
	public static bool HasMetallicPaintsDlc => (DLCManager.GetOwnedDLC() & DLCType.MetallicPaints) != 0;

	/// <summary>
	/// Number of colour swatches selectable by the local player in UI pickers.
	/// </summary>
	public static int SelectableCount => HasMetallicPaintsDlc ? Count : Swatches.Length;

	/// <summary>
	/// Returns true when <paramref name="index"/> maps to a valid vanilla or DLC paint colour.
	/// </summary>
	public static bool IsValid(int index) => index >= 0 && index < Count;

	/// <summary>
	/// Returns all colour swatches selectable by the local player in UI pickers.
	/// </summary>
	public static Color[] GetSelectableColors() {
		int count = SelectableCount;
		Color[] colors = new Color[count];
		for (int i = 0; i < count; i++) {
			colors[i] = GetColor(i);
		}
		return colors;
	}

	/// <summary>
	/// Resolves a vanilla or DLC paint colour by index, falling back to <see cref="DefaultIndex"/> if out of range.
	/// </summary>
	public static Color GetColor(int index) {
		int idx = IsValid(index) ? index : DefaultIndex;
		if (GameManager.IsValidColor(idx)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(idx);
			if (swatch != null) {
				return swatch.Color;
			}
		}
		return Swatches[idx < Swatches.Length ? idx : DefaultIndex].Color;
	}

	/// <summary>
	/// Converts a v1.0.0 badge colour index to its closest vanilla <c>ColorType</c> index.
	/// </summary>
	public static int MigrateLegacyIndex(int legacyIndex) =>
		legacyIndex >= 0 && legacyIndex < LegacyToVanillaMap.Length
			? LegacyToVanillaMap[legacyIndex]
			: -1;
}

/// <summary>
/// Picture source configuration for a single face of a Picture Sign.
/// </summary>
public struct SignPictureFaceState {
	public PictureSourceKind Source;
	public int BuiltinIndex;
	public string ImageHash;

	public static SignPictureFaceState Default => new() {
		Source = PictureSourceKind.Builtin,
		BuiltinIndex = 0,
		ImageHash = string.Empty
	};
}

/// <summary>
/// Optional tape border style applied to a sign or strip label face.
/// </summary>
public enum SignBorderStyle : byte {
	None = 0,
	Hazard = 1,
	Solid = 2
}

/// <summary>
/// Editable content for a single face of a sign or strip label.
/// </summary>
public struct SignFaceState {
	public bool Enabled;
	public SignIconId Icon;
	public ArrowDirection Arrow;
	public string Text;
	public int BadgeColorIndex;

	/// <summary>
	/// Short badge code (1-3 chars for Line Circle) or packed "circleCode|lineLabel" for Station signs.
	/// </summary>
	public string BadgeCode;

	public SignBorderStyle BorderStyle;

	public bool HasBorder => BorderStyle != SignBorderStyle.None;
	public bool HasLineBadge => TransitPalette.IsValid(BadgeColorIndex);

	/// <summary>
	/// Splits a Station sign's packed BadgeCode ("circleCode|lineLabel") into its circle code and stripe label.
	/// </summary>
	public static void SplitStationBadgeCode(string raw, out string circleCode, out string lineLabel) {
		if (string.IsNullOrEmpty(raw)) {
			circleCode = string.Empty;
			lineLabel = string.Empty;
			return;
		}
		int sep = raw.IndexOf('|');
		if (sep < 0) {
			circleCode = string.Empty;
			lineLabel = raw;
			return;
		}
		circleCode = raw.Substring(0, sep);
		lineLabel = sep + 1 < raw.Length ? raw.Substring(sep + 1) : string.Empty;
	}

	/// <summary>
	/// Packs a Station sign's optional circle code and stripe label into a single BadgeCode string.
	/// </summary>
	public static string PackStationBadgeCode(string circleCode, string lineLabel) {
		string code = (circleCode ?? string.Empty).Replace("|", string.Empty);
		string label = (lineLabel ?? string.Empty).Replace("|", string.Empty);
		return string.IsNullOrEmpty(code) ? label : $"{code}|{label}";
	}

	/// <summary>
	/// Blank default face state used before layout-specific defaults are applied on Awake.
	/// </summary>
	public static SignFaceState Blank => new() {
		Enabled = true,
		Icon = SignIconId.None,
		Arrow = ArrowDirection.None,
		Text = string.Empty,
		BadgeColorIndex = -1,
		BadgeCode = string.Empty,
		BorderStyle = SignBorderStyle.None
	};

	/// <summary>
	/// Returns a copy with directional arrows mirrored horizontally for a projecting flag's reverse face.
	/// </summary>
	public SignFaceState Mirrored() => new() {
		Enabled = Enabled,
		Icon = Icon,
		Arrow = IconRegistry.MirrorHorizontal(Arrow),
		Text = Text,
		BadgeColorIndex = BadgeColorIndex,
		BadgeCode = BadgeCode,
		BorderStyle = BorderStyle
	};
}
