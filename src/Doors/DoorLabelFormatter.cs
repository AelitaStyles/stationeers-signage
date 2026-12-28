// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Signs;

namespace Signage.Doors;

/// <summary>
/// Pure text sanitisation and plain-name helpers for two-sided Composite Door labels.
/// Rich Markdown is stored separately in <see cref="DoorLabelState"/> while a stripped
/// 32-character summary is written to <c>Door.CustomName</c>.
/// </summary>
public static class DoorLabelFormatter {
	/// <summary>Maximum plain-text length written to <c>Door.CustomName</c>, matching vanilla Labeller.</summary>
	public const int MaxCustomNameLength = SignMarkdown.MaxCustomNameLength;

	/// <summary>Safety cap for persisted/networked per-side door label text (effectively unlimited in UI).</summary>
	public const int MaxLabelLength = 1024;

	/// <summary>Normalises CR/CRLF line endings and literal <c>\n</c> escapes to <c>\n</c>.</summary>
	public static string NormalizeNewlines(string text) => SignMarkdown.NormalizeNewlines(text);

	/// <summary>
	/// Normalises newlines, trims surrounding whitespace, and clamps to <see cref="MaxLabelLength"/>
	/// while preserving Markdown formatting.
	/// </summary>
	public static string Clean(string text) {
		string normalized = SignMarkdown.NormalizeNewlines(text).Trim();
		return normalized.Length > MaxLabelLength ? normalized.Substring(0, MaxLabelLength) : normalized;
	}

	/// <summary>
	/// Produces a clean, single-line plain-text name (at most <see cref="MaxCustomNameLength"/> characters)
	/// for <c>Door.CustomName</c>, falling back to <paramref name="fallback"/> when empty.
	/// </summary>
	public static string ToCustomName(string rawText, string fallback) {
		string stripped = SignMarkdown.StripToPlainName(rawText, MaxCustomNameLength);
		return stripped.Length > 0 ? stripped : (fallback ?? string.Empty);
	}
}
