// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Xml.Serialization;
using Assets.Scripts.Objects;

namespace Signage.Tape;

/// <summary>
/// Persisted XML save data for placed Marking, Hazard, and Chevron tape strips.
/// </summary>
[XmlInclude(typeof(StructureSaveData))]
public class TapeStripSaveData : StructureSaveData {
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
