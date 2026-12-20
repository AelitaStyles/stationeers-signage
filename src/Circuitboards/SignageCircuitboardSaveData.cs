// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Xml.Serialization;
using Assets.Scripts.Objects.Items;

namespace Signage.Circuitboards;

/// <summary>
/// Persisted XML save data for all Signage Console Circuitboards.
/// Stores board-specific configuration and snapshots in a compact versioned payload string.
/// </summary>
[XmlInclude(typeof(CircuitboardSaveData))]
public class SignageCircuitboardSaveData : CircuitboardSaveData {
	[XmlElement]
	public string SignagePayload { get; set; } = string.Empty;
}
