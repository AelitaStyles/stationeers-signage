// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Stationeers.ScreenKit;
using Stationeers.UiKit;

namespace Signage.Signs;

/// <summary>
/// Signage Markdown normalisation, heading detection, and 32-character <c>CustomName</c>
/// stripping facade backed by <see cref="UiTextFormatter"/>.
/// </summary>
public static partial class SignMarkdown {
	/// <summary>Maximum plain-text length written to <c>Thing.CustomName</c>, matching vanilla Labeller.</summary>
	public const int MaxCustomNameLength = 32;

	/// <summary>Normalises CR/CRLF line endings and literal <c>\n</c> escapes to <c>\n</c>.</summary>
	public static string NormalizeNewlines(string text) => UiTextFormatter.NormalizeNewlines(text);

	/// <summary>Returns <c>true</c> if <paramref name="normalized"/> contains any Markdown heading line.</summary>
	public static bool HasHeading(string normalized) => UiTextFormatter.HasMarkdownHeading(normalized);

	/// <summary>
	/// Strips Markdown syntax, rich-text tags, and newlines into a single-line plain summary
	/// clamped to <paramref name="maxLength"/>, suitable for <c>Thing.CustomName</c>.
	/// </summary>
	public static string StripToPlainName(string raw, int maxLength = MaxCustomNameLength) =>
		UiTextFormatter.StripMarkdown(raw, maxLength);
}
