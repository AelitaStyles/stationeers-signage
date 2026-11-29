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
	[XmlElement]
	public int SecondaryColorIndex = -1;

	[XmlElement]
	public int PrimaryPhosphor;

	[XmlElement]
	public int SecondaryPhosphor;
}
