// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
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
	StripLabel = 7,
	TextDecal = 8,
	IconArrowDecal = 9,
	IconDecal = 10,
	Banner = 11
}

/// <summary>
/// Aspect ratio preset (height x width) for flush-mounted sign decals.
/// </summary>
public enum SignDecalAspect : byte {
	Ratio1x1 = 0,
	Ratio1x2 = 1,
	Ratio1x3 = 2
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
/// Vanilla Stationeers paint palette (matching <c>ColorType</c> indices 0-11) used by
/// Line Circle icons, Station nameplates, and Signage Console circuitboards.
/// </summary>
public static class TransitPalette {
	public static (string Name, Color Color)[] Swatches => Stationeers.UiKit.PaintPaletteHelper.VanillaSwatches;

	public const int DefaultIndex = Stationeers.UiKit.PaintPaletteHelper.DefaultIndex;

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

	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.Count"/>
	public static int Count => Stationeers.UiKit.PaintPaletteHelper.Count;
	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.HasMetallicPaintsDlc"/>
	public static bool HasMetallicPaintsDlc => Stationeers.UiKit.PaintPaletteHelper.HasMetallicPaintsDlc;
	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.SelectableCount"/>
	public static int SelectableCount => Stationeers.UiKit.PaintPaletteHelper.SelectableCount;
	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.IsValid(int)"/>
	public static bool IsValid(int index) => Stationeers.UiKit.PaintPaletteHelper.IsValid(index);
	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.GetSelectableColors()"/>
	public static Color[] GetSelectableColors() => Stationeers.UiKit.PaintPaletteHelper.GetSelectableColors();
	/// <inheritdoc cref="Stationeers.UiKit.PaintPaletteHelper.GetColor(int)"/>
	public static Color GetColor(int index) => Stationeers.UiKit.PaintPaletteHelper.GetColor(index);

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
	/// <summary>Picture source category for this face.</summary>
	public PictureSourceKind Source { get; set; }

	/// <summary>Built-in picture index when <see cref="Source"/> is <see cref="PictureSourceKind.Builtin"/>.</summary>
	public int BuiltinIndex { get; set; }

	/// <summary>Custom blob SHA-256 hash or mod artwork key.</summary>
	public string ImageHash { get; set; }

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
	/// <summary>Whether this face is rendered and editable.</summary>
	public bool Enabled { get; set; }

	/// <summary>Icon key resolved via <see cref="IconRegistry"/>.</summary>
	public string IconKey { get; set; }

	/// <summary>Directional arrow overlay.</summary>
	public ArrowDirection Arrow { get; set; }

	/// <summary>Display text rendered on this face.</summary>
	public string Text { get; set; }

	/// <summary>Palette index for the line badge (-1 when disabled).</summary>
	public int BadgeColorIndex { get; set; }

	/// <summary>
	/// Short badge code (1-3 chars for Line Circle) or packed "circleCode|lineLabel" for Station signs.
	/// </summary>
	public string BadgeCode { get; set; }

	/// <summary>Optional tape border style around the face perimeter.</summary>
	public SignBorderStyle BorderStyle { get; set; }

	public bool HasIcon => !string.IsNullOrEmpty(IconKey);
	public bool IsCircleIcon => string.Equals(IconKey, IconRegistry.CircleKey, StringComparison.Ordinal);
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
		IconKey = string.Empty,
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
		IconKey = IconKey ?? string.Empty,
		Arrow = IconRegistry.MirrorHorizontal(Arrow),
		Text = Text,
		BadgeColorIndex = BadgeColorIndex,
		BadgeCode = BadgeCode,
		BorderStyle = BorderStyle
	};
}
