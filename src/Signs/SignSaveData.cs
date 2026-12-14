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
	[XmlElement]
	public bool FrontEnabled = true;

	/// <summary>Legacy v1.x numeric icon ID; migrated to <see cref="FrontIconKey"/> on load.</summary>
	[XmlElement]
	public int FrontIconId;

	[XmlElement]
	public string FrontIconKey = string.Empty;

	[XmlElement]
	public int FrontArrow;

	[XmlElement]
	public string FrontText = string.Empty;

	[XmlElement]
	public int FrontBadgeColor = -1;

	[XmlElement]
	public string FrontBadgeCode = string.Empty;

	[XmlElement]
	public int FrontBorderStyle;

	[XmlElement]
	public bool BackEnabled = true;

	/// <summary>Legacy v1.x numeric icon ID; migrated to <see cref="BackIconKey"/> on load.</summary>
	[XmlElement]
	public int BackIconId;

	[XmlElement]
	public string BackIconKey = string.Empty;

	[XmlElement]
	public int BackArrow;

	[XmlElement]
	public string BackText = string.Empty;

	[XmlElement]
	public int BackBadgeColor = -1;

	[XmlElement]
	public string BackBadgeCode = string.Empty;

	[XmlElement]
	public int BackBorderStyle;

	[XmlElement]
	public float InternalBatteryCharge;

	[XmlElement]
	public int SecondaryColorIndex = -1;

	[XmlElement]
	public int PrimaryPhosphor;

	[XmlElement]
	public int SecondaryPhosphor;

	[XmlElement]
	public int FrontPictureSource;

	[XmlElement]
	public int FrontPictureIndex;

	[XmlElement]
	public string FrontPictureHash = string.Empty;

	[XmlElement]
	public int BackPictureSource;

	[XmlElement]
	public int BackPictureIndex;

	[XmlElement]
	public string BackPictureHash = string.Empty;

	/// <summary>
	/// 0 = v1.0.0 custom TransitPalette indices; 1 = vanilla Stationeers ColorType indices.
	/// </summary>
	[XmlElement]
	public int BadgePaletteVersion;
}
