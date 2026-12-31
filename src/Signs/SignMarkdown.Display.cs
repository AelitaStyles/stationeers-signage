// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;

namespace Signage.Signs;

public static partial class SignMarkdown {
	/// <summary>
	/// Resolves effective sign alignment, switching centred multi-line/structured Markdown blocks
	/// to <see cref="TextAlignmentOptions.MidlineLeft"/> while keeping short plaques centred.
	/// </summary>
	public static TextAlignmentOptions ResolveDisplayAlignment(string raw, TextAlignmentOptions baseAlignment) =>
		UiTextFormatter.ResolveDisplayAlignment(raw, baseAlignment);

	/// <summary>
	/// Formats Markdown-lite text into TextMeshPro rich text for display, adding heading spacing
	/// and left-aligning bullets when centred.
	/// </summary>
	public static string FormatForDisplay(string raw, TextAlignmentOptions baseAlignment) =>
		UiTextFormatter.FormatMarkdownForDisplay(raw, baseAlignment);
}
