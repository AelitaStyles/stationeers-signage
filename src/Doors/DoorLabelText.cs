// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Assets.Scripts.Objects.Structures;
using UnityEngine;

namespace Signage.Doors;

/// <summary>
/// Text rules and label layout for two-sided doors. The front label is the door's name; the back
/// label is stored separately in <see cref="DoorSideLabels"/>.
/// </summary>
public static class DoorLabelText {
	/// <summary>Maximum characters per side, matching the vanilla Labeller limit.</summary>
	public const int MaxSideLength = 32;

	/// <summary>Separator used by Creative Freedom to pack both sides into one name.</summary>
	private const string LegacySeparator = "@@";

	private static readonly Regex RichTextTag = new("<.*?>", RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

	/// <summary>Returns <c>true</c> if <paramref name="thing"/> is a door with a label on each side.</summary>
	public static bool IsTwoSided(object thing) => thing is Door door && door.DoorLabels != null && door.DoorLabels.Count >= 2;

	/// <summary>Removes rich text tags and surrounding whitespace, then trims to <see cref="MaxSideLength"/>.</summary>
	public static string Clean(string text) {
		text = RichTextTag.Replace(text ?? string.Empty, string.Empty).Trim();
		return text.Length > MaxSideLength ? text.Substring(0, MaxSideLength) : text;
	}

	/// <summary>
	/// Moves a <c>Front@@Back</c> name from Creative Freedom onto the door's own front and back labels.
	/// An empty side becomes a blank label, and a back that repeats the front is stored as "same as front".
	/// </summary>
	public static void MigrateLegacyName(Door door) {
		if (!IsTwoSided(door) || door.CustomName == null) {
			return;
		}
		string[] parts = door.CustomName.Split(new[] { LegacySeparator }, 3, System.StringSplitOptions.None);
		if (parts.Length < 2) {
			return;
		}

		string front = Clean(parts[0]);
		string back = Clean(parts[1]);
		door.CustomName = front;
		DoorSideLabels.Set(door, new DoorLabelState {
			Back = back == front ? string.Empty : back,
			FrontKind = front.Length == 0 ? DoorLabelKind.Blank : DoorLabelKind.Text,
			BackKind = back.Length == 0 ? DoorLabelKind.Blank : DoorLabelKind.Text
		}, broadcast: false);
	}

	/// <summary>Writes the front and back text or icons to the two label meshes.</summary>
	public static void ApplyLabels(Door door) {
		if (door == null || door.DoorLabels == null) {
			return;
		}
		DoorLabelState state = DoorSideLabels.Get(door);

		for (int i = 0; i < door.DoorLabels.Count; i++) {
			TextMesh mesh = door.DoorLabels[i];
			if (mesh == null) {
				continue;
			}
			bool isBack = i > 0;
			DoorLabelKind kind = state.KindOf(isBack);
			if (kind == DoorLabelKind.Icon) {
				mesh.text = string.Empty;
				DoorLabelIcon.Show(mesh, state.IconKeyOf(isBack));
			} else if (kind == DoorLabelKind.Blank) {
				mesh.text = string.Empty;
				DoorLabelIcon.Hide(mesh);
			} else {
				DoorLabelIcon.Hide(mesh);
				string text = isBack && !string.IsNullOrEmpty(state.Back) ? state.Back : door.DisplayName;
				mesh.richText = true;
				mesh.text = Layout(door, text);
			}
		}
	}

	/// <summary>
	/// Lays out one side the way vanilla does: upper case, long words broken up, about ten characters
	/// per line, and a short first line enlarged.
	/// </summary>
	private static string Layout(Door door, string text) {
		string[] words = SplitWords(door, text);
		List<string> lines = WrapWordsIntoLines(words);
		return FormatWrappedLines(lines);
	}

	private static List<string> WrapWordsIntoLines(string[] words) {
		List<string> lines = new();
		StringBuilder current = new();
		int count = 0;

		for (int i = 0; i < words.Length; i++) {
			if (i == 1 && i + 1 == words.Length) {
				lines.Add(current.ToString());
				lines.Add(words[i]);
				current.Clear();
				break;
			}
			if (count != 0) {
				current.Append(' ');
			}
			count += words[i].Length;
			current.Append(words[i]);
			if (count >= 10) {
				count = 0;
				lines.Add(current.ToString());
				current.Clear();
			}
		}
		if (current.Length > 0) {
			lines.Add(current.ToString());
		}
		return lines;
	}

	private static string FormatWrappedLines(List<string> lines) {
		bool enlarged = false;
		StringBuilder result = new();
		for (int i = 0; i < lines.Count; i++) {
			if (i > 0) {
				result.Append('\n');
			}
			if (!enlarged && lines[i].Length <= 7) {
				result.Append("<size=90>").Append(lines[i]).Append("</size>");
				enlarged = true;
			} else {
				result.Append(lines[i]);
			}
		}
		return result.ToString();
	}

	private static string[] SplitWords(Door door, string text) {
		text ??= string.Empty;
		int maxLen = door.MaxLabelLength > 0 ? door.MaxLabelLength : text.Length;
		int maxWord = door.MaxWordLength;
		string upper = text.Substring(0, Mathf.Min(text.Length, maxLen)).ToUpperInvariant();
		List<string> words = new();
		foreach (string word in upper.Split(' ')) {
			string rest = word;
			if (maxWord > 0) {
				while (rest.Length > maxWord) {
					words.Add(rest.Substring(0, maxWord));
					rest = rest.Substring(maxWord);
				}
			}
			words.Add(rest);
		}
		return words.ToArray();
	}
}
