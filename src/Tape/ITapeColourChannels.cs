// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Paint;

namespace Signage.Tape;

/// <summary>
/// Shared paint and phosphor channel contract implemented by both placed tape strips and tape rolls.
/// </summary>
public interface ITapeColourChannels {
	int SecondaryColorIndex { get; set; }
	PhosphorColorId PrimaryPhosphor { get; set; }
	PhosphorColorId SecondaryPhosphor { get; set; }
	bool SupportsSecondary { get; }
	void RefreshColors();
}
