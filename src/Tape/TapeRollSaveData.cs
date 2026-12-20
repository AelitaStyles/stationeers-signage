// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Xml.Serialization;
using Assets.Scripts.Objects.Items;

namespace Signage.Tape;

/// <summary>
/// Persisted XML save data for a painted or phosphor-coated <see cref="TapeRoll"/> kit item.
/// Extends <see cref="StackableSaveData"/> so stack quantity and vanilla item state are preserved.
/// </summary>
[XmlInclude(typeof(StackableSaveData))]
public class TapeRollSaveData : StackableSaveData {
	/// <summary>Secondary paint colour index (-1 for default).</summary>
	[XmlElement]
	public int SecondaryColorIndex { get; set; } = -1;

	/// <summary>Primary photoluminescent paint variant.</summary>
	[XmlElement]
	public int PrimaryPhosphor { get; set; }

	/// <summary>Secondary photoluminescent paint variant.</summary>
	[XmlElement]
	public int SecondaryPhosphor { get; set; }
}
