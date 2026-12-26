// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Xml.Serialization;
using Assets.Scripts.Objects;

namespace Signage.Signs;

/// <summary>
/// Persisted XML save data for signs, backlit signs, picture signs, pipe labels, and cable labels.
/// </summary>
[XmlInclude(typeof(StructureSaveData))]
public class SignSaveData : StructureSaveData {
	/// <summary>Whether the front sign face is enabled.</summary>
	[XmlElement]
	public bool FrontEnabled { get; set; } = true;

	/// <summary>Legacy v1.x numeric icon ID; migrated to <see cref="FrontIconKey"/> on load.</summary>
	[XmlElement]
	public int FrontIconId { get; set; }

	/// <summary>Icon key displayed on the front face.</summary>
	[XmlElement]
	public string FrontIconKey { get; set; } = string.Empty;

	/// <summary>Arrow direction enum value on the front face.</summary>
	[XmlElement]
	public int FrontArrow { get; set; }

	/// <summary>Text string displayed on the front face.</summary>
	[XmlElement]
	public string FrontText { get; set; } = string.Empty;

	/// <summary>Palette colour index for the front badge.</summary>
	[XmlElement]
	public int FrontBadgeColor { get; set; } = -1;

	/// <summary>Short badge code or station line label on the front face.</summary>
	[XmlElement]
	public string FrontBadgeCode { get; set; } = string.Empty;

	/// <summary>Border style enum value on the front face.</summary>
	[XmlElement]
	public int FrontBorderStyle { get; set; }

	/// <summary>Whether the back sign face is enabled.</summary>
	[XmlElement]
	public bool BackEnabled { get; set; } = true;

	/// <summary>Legacy v1.x numeric icon ID; migrated to <see cref="BackIconKey"/> on load.</summary>
	[XmlElement]
	public int BackIconId { get; set; }

	/// <summary>Icon key displayed on the back face.</summary>
	[XmlElement]
	public string BackIconKey { get; set; } = string.Empty;

	/// <summary>Arrow direction enum value on the back face.</summary>
	[XmlElement]
	public int BackArrow { get; set; }

	/// <summary>Text string displayed on the back face.</summary>
	[XmlElement]
	public string BackText { get; set; } = string.Empty;

	/// <summary>Palette colour index for the back badge.</summary>
	[XmlElement]
	public int BackBadgeColor { get; set; } = -1;

	/// <summary>Short badge code or station line label on the back face.</summary>
	[XmlElement]
	public string BackBadgeCode { get; set; } = string.Empty;

	/// <summary>Border style enum value on the back face.</summary>
	[XmlElement]
	public int BackBorderStyle { get; set; }

	/// <summary>Stored internal backup battery charge for backlit signs.</summary>
	[XmlElement]
	public float InternalBatteryCharge { get; set; }

	/// <summary>Secondary paint colour index (-1 for default).</summary>
	[XmlElement]
	public int SecondaryColorIndex { get; set; } = -1;

	/// <summary>Primary photoluminescent paint variant.</summary>
	[XmlElement]
	public int PrimaryPhosphor { get; set; }

	/// <summary>Secondary photoluminescent paint variant.</summary>
	[XmlElement]
	public int SecondaryPhosphor { get; set; }

	/// <summary>Picture source kind for the front face of a picture sign.</summary>
	[XmlElement]
	public int FrontPictureSource { get; set; }

	/// <summary>Built-in picture index for the front face.</summary>
	[XmlElement]
	public int FrontPictureIndex { get; set; }

	/// <summary>Custom blob SHA-256 hash or artwork key for the front face.</summary>
	[XmlElement]
	public string FrontPictureHash { get; set; } = string.Empty;

	/// <summary>Picture source kind for the back face of a picture sign.</summary>
	[XmlElement]
	public int BackPictureSource { get; set; }

	/// <summary>Built-in picture index for the back face.</summary>
	[XmlElement]
	public int BackPictureIndex { get; set; }

	/// <summary>Custom blob SHA-256 hash or artwork key for the back face.</summary>
	[XmlElement]
	public string BackPictureHash { get; set; } = string.Empty;

	/// <summary>
	/// 0 = v1.0.0 custom TransitPalette indices; 1 = vanilla Stationeers ColorType indices.
	/// </summary>
	[XmlElement]
	public int BadgePaletteVersion { get; set; }

	/// <summary>Optional independent casing/frame paint colour index (-2 = inherit front face).</summary>
	[XmlElement]
	public int FrameColorIndex { get; set; } = SignController.InheritColorIndex;

	/// <summary>Optional independent back-face primary paint colour index (-2 = inherit front face).</summary>
	[XmlElement]
	public int BackPrimaryColorIndex { get; set; } = SignController.InheritColorIndex;

	/// <summary>Optional independent back-face secondary paint colour index (-2 = inherit front face).</summary>
	[XmlElement]
	public int BackSecondaryColorIndex { get; set; } = SignController.InheritColorIndex;

	/// <summary>Optional independent back-face primary photoluminescent paint variant.</summary>
	[XmlElement]
	public int BackPrimaryPhosphor { get; set; }

	/// <summary>Optional independent back-face secondary photoluminescent paint variant.</summary>
	[XmlElement]
	public int BackSecondaryPhosphor { get; set; }

	/// <summary>Optional scale multiplier for flush-mounted sign decals (0.25 to 6.0; 1.0 default).</summary>
	[XmlElement]
	public float DecalScale { get; set; } = 1f;

	/// <summary>Optional aspect ratio preset for flush-mounted sign decals (-1 = layout default).</summary>
	[XmlElement]
	public int DecalAspect { get; set; } = -1;
}
