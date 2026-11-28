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
/// Standard transit line badge colours used by Line Circle icons and Station nameplates.
/// </summary>
public static class TransitPalette {
	public static readonly (string Name, Color Color)[] Swatches = {
		("Red",    new Color(0.86f, 0.19f, 0.19f, 1f)),
		("Orange", new Color(0.95f, 0.47f, 0.08f, 1f)),
		("Yellow", new Color(0.96f, 0.80f, 0.14f, 1f)),
		("Green",  new Color(0.18f, 0.64f, 0.28f, 1f)),
		("Cyan",   new Color(0.05f, 0.67f, 0.76f, 1f)),
		("Blue",   new Color(0.12f, 0.47f, 0.88f, 1f)),
		("Indigo", new Color(0.28f, 0.34f, 0.78f, 1f)),
		("Purple", new Color(0.56f, 0.22f, 0.72f, 1f)),
		("Pink",   new Color(0.85f, 0.16f, 0.46f, 1f)),
		("Brown",  new Color(0.49f, 0.31f, 0.20f, 1f)),
		("Grey",   new Color(0.46f, 0.50f, 0.54f, 1f)),
		("White",  new Color(0.92f, 0.94f, 0.96f, 1f))
	};

	public const int DefaultIndex = 5;

	public static int Count => Swatches.Length;

	public static bool IsValid(int index) => index >= 0 && index < Swatches.Length;

	public static Color GetColor(int index) =>
		Swatches[IsValid(index) ? index : DefaultIndex].Color;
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
		BadgeCode = string.Empty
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
		BadgeCode = BadgeCode
	};
}
