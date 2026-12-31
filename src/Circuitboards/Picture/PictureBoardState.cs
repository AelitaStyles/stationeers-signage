// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Signage.Pictures;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;

namespace Signage.Circuitboards;

/// <summary>
/// Single slide entry stored by a <see cref="PictureCircuitboard"/>.
/// </summary>
public struct PictureSlide : IEquatable<PictureSlide> {
	/// <summary>Source category of this slide.</summary>
	public PictureSourceKind Source { get; set; }

	/// <summary>Zero-based built-in picture index when <see cref="Source"/> is <see cref="PictureSourceKind.Builtin"/>.</summary>
	public int BuiltinIndex { get; set; }

	/// <summary>Artwork key or SHA-256 hash when <see cref="Source"/> is not built-in.</summary>
	public string Key { get; set; }

	/// <summary>Creates a built-in slide referencing <paramref name="index"/>.</summary>
	public static PictureSlide FromBuiltin(int index) => new() {
		Source = PictureSourceKind.Builtin,
		BuiltinIndex = Math.Max(0, index),
		Key = string.Empty
	};

	/// <summary>Creates a mod-artwork slide referencing <paramref name="artworkKey"/>.</summary>
	public static PictureSlide FromModArtwork(string artworkKey) => new() {
		Source = PictureSourceKind.ModArtwork,
		BuiltinIndex = 0,
		Key = artworkKey ?? string.Empty
	};

	/// <summary>Creates a custom uploaded blob slide referencing <paramref name="sha256Hex"/>.</summary>
	public static PictureSlide FromCustomBlob(string sha256Hex) => new() {
		Source = PictureSourceKind.CustomBlob,
		BuiltinIndex = 0,
		Key = sha256Hex ?? string.Empty
	};

	/// <summary>
	/// Returns a concise human-readable label for the config screen slide list.
	/// </summary>
	public string GetDisplayLabel(int oneBasedNumber) {
		return Source switch {
			PictureSourceKind.CustomBlob => FormatCustomLabel(oneBasedNumber, Key),
			PictureSourceKind.ModArtwork => FormatModArtworkLabel(oneBasedNumber, Key),
			_ => $"{oneBasedNumber}. Built-in #{BuiltinIndex + 1}"
		};
	}

	private static string FormatCustomLabel(int oneBasedNumber, string key) {
		string value = key ?? string.Empty;
		string shortHash = value.Length > 8 ? value.Substring(0, 8) : value;
		return $"{oneBasedNumber}. Custom ({shortHash})";
	}

	private static string FormatModArtworkLabel(int oneBasedNumber, string key) {
		string name = key ?? string.Empty;
		int colon = name.IndexOf(':');
		if (colon >= 0 && colon + 1 < name.Length) {
			name = name.Substring(colon + 1);
		}
		name = name.Replace('_', ' ').Trim();
		return string.IsNullOrEmpty(name) ? $"{oneBasedNumber}. Artwork" : $"{oneBasedNumber}. {name}";
	}

	/// <inheritdoc />
	public bool Equals(PictureSlide other) =>
		Source == other.Source
		&& BuiltinIndex == other.BuiltinIndex
		&& string.Equals(Key ?? string.Empty, other.Key ?? string.Empty, StringComparison.Ordinal);

	/// <inheritdoc />
	public override bool Equals(object obj) => obj is PictureSlide other && Equals(other);

	/// <inheritdoc />
	public override int GetHashCode() {
		unchecked {
			int h = (int)Source * 397 ^ BuiltinIndex;
			return (h * 397) ^ StringComparer.Ordinal.GetHashCode(Key ?? string.Empty);
		}
	}
}

/// <summary>
/// Pure C# state, Cover UV calculation, and payload serialisation for <see cref="PictureCircuitboard"/>
/// so it can be unit-tested directly.
/// </summary>
public static class PictureBoardState {
	public const int MaxSlides = 16;
	public const int DefaultIntervalIndex = 2; // 10 s
	public const float CrossfadeDurationSeconds = 0.6f;

	public static readonly int[] IntervalPresetsSeconds = { 3, 5, 10, 15, 30, 60 };
	public static readonly string[] IntervalPresetLabels = { "3 s", "5 s", "10 s", "15 s", "30 s", "60 s" };
	public static readonly string[] TransitionLabels = { "Crossfade", "Cut" };
	public static readonly string[] PlaybackModeLabels = { "Auto", "Hold", "Shuffle" };

	/// <summary>
	/// Computes a normalised UV rectangle that fills the viewport completely (Cover scaling)
	/// without distortion or letterbox bars, cropping excess width or height symmetrically.
	/// </summary>
	public static (float x, float y, float w, float h) ComputeCoverUv(float viewAspect, float texAspect) =>
		ScreenAspectClassifier.ComputeCoverUv(viewAspect, texAspect);

	/// <summary>
	/// Serialises Picture circuitboard configuration and IC10 overrides into a <c>PIC1</c> payload string.
	/// </summary>
	public static string SerializePayload(
		IReadOnlyList<PictureSlide> slides,
		int intervalIndex,
		int transitionMode,
		int playbackMode,
		int logicModeOverride,
		int logicSlideOverride
	) {
		int clampedInterval = Clamp(intervalIndex, 0, IntervalPresetsSeconds.Length - 1);
		int clampedTransition = Clamp(transitionMode, 0, TransitionLabels.Length - 1);
		int clampedPlayback = Clamp(playbackMode, 0, PlaybackModeLabels.Length - 1);
		int count = slides == null ? 0 : Math.Min(slides.Count, MaxSlides);

		StringBuilder sb = new(128);
		sb.Append("PIC1|")
			.Append(clampedInterval).Append('|')
			.Append(clampedTransition).Append('|')
			.Append(clampedPlayback).Append('|')
			.Append(logicModeOverride).Append('|')
			.Append(logicSlideOverride).Append('|')
			.Append(count);

		for (int i = 0; i < count; i++) {
			PictureSlide s = slides[i];
			sb.Append('|')
				.Append((int)s.Source).Append('~')
				.Append(Math.Max(0, s.BuiltinIndex)).Append('~')
				.Append(PayloadEncoding.Encode(s.Key));
		}

		return sb.ToString();
	}

	/// <summary>
	/// Parses a <c>PIC1</c> payload into the target slide list and configuration fields.
	/// Returns <c>false</c> if the payload header is missing or malformed.
	/// </summary>
	public static bool TryDeserializePayload(
		string payload,
		List<PictureSlide> slides,
		ref int intervalIndex,
		ref int transitionMode,
		ref int playbackMode,
		ref int logicModeOverride,
		ref int logicSlideOverride
	) {
		if (string.IsNullOrEmpty(payload) || slides == null) return false;
		string[] parts = payload.Split('|');
		if (parts.Length < 7 || parts[0] != "PIC1") return false;

		ParseClampedInt(parts[1], 0, IntervalPresetsSeconds.Length - 1, ref intervalIndex);
		ParseClampedInt(parts[2], 0, TransitionLabels.Length - 1, ref transitionMode);
		ParseClampedInt(parts[3], 0, PlaybackModeLabels.Length - 1, ref playbackMode);
		ParseOptionalOverride(parts[4], PlaybackModeLabels.Length - 1, ref logicModeOverride);
		ParseOptionalOverride(parts[5], MaxSlides - 1, ref logicSlideOverride);
		ParseSlideEntries(parts, slides);
		return true;
	}

	private static void ParseClampedInt(string token, int min, int max, ref int target) {
		if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) {
			target = Clamp(value, min, max);
		}
	}

	private static void ParseOptionalOverride(string token, int max, ref int target) {
		if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) {
			target = value < 0 ? -1 : Clamp(value, 0, max);
		}
	}

	private static void ParseSlideEntries(string[] parts, List<PictureSlide> slides) {
		slides.Clear();
		if (!int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int expectedCount) || expectedCount <= 0) {
			return;
		}
		int maxToRead = Math.Min(expectedCount, MaxSlides);
		for (int i = 0; i < maxToRead && 7 + i < parts.Length; i++) {
			if (TryParseSlide(parts[7 + i], out PictureSlide slide)) {
				slides.Add(slide);
			}
		}
	}

	private static bool TryParseSlide(string token, out PictureSlide slide) {
		slide = default;
		if (string.IsNullOrEmpty(token)) return false;

		string[] fields = token.Split('~');
		if (fields.Length < 3 || !TryParseSourceKind(fields[0], out PictureSourceKind src)) {
			return false;
		}

		string key = PayloadEncoding.Decode(fields[2]);
		if (!IsValidSlideKey(src, key)) return false;

		int builtinIdx = int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ? Math.Max(0, idx) : 0;
		slide = new PictureSlide {
			Source = src,
			BuiltinIndex = src == PictureSourceKind.Builtin ? builtinIdx : 0,
			Key = src == PictureSourceKind.Builtin ? string.Empty : key
		};
		return true;
	}

	private static bool TryParseSourceKind(string token, out PictureSourceKind source) {
		source = default;
		if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int raw)
			|| raw < 0 || raw > byte.MaxValue
			|| !Enum.IsDefined(typeof(PictureSourceKind), (byte)raw)) {
			return false;
		}
		source = (PictureSourceKind)(byte)raw;
		return true;
	}

	private static bool IsValidSlideKey(PictureSourceKind source, string key) {
		if (source == PictureSourceKind.CustomBlob) return PictureSanitiser.IsValidHash(key);
		if (source == PictureSourceKind.ModArtwork) return !string.IsNullOrEmpty(key);
		return true;
	}

	/// <summary>
	/// Collects all existing custom-blob SHA-256 hashes currently present in <paramref name="slides"/>.
	/// </summary>
	public static HashSet<string> CollectCustomBlobHashes(IReadOnlyList<PictureSlide> slides) {
		HashSet<string> hashes = new(StringComparer.Ordinal);
		if (slides == null) return hashes;
		for (int i = 0; i < slides.Count; i++) {
			if (slides[i].Source == PictureSourceKind.CustomBlob && !string.IsNullOrEmpty(slides[i].Key)) {
				hashes.Add(slides[i].Key);
			}
		}
		return hashes;
	}

	/// <summary>
	/// Removes newly introduced custom-blob slides that are disallowed for the sender or missing from
	/// server cache, while preserving custom blobs already present in <paramref name="existingCustomHashes"/>.
	/// </summary>
	public static void StripDisallowedNewCustomSlides(
		List<PictureSlide> slides,
		HashSet<string> existingCustomHashes,
		bool uploadsAllowed,
		Func<string, bool> hasCachedBlob
	) {
		if (slides == null) return;
		for (int i = slides.Count - 1; i >= 0; i--) {
			PictureSlide s = slides[i];
			if (s.Source != PictureSourceKind.CustomBlob) continue;
			if (existingCustomHashes != null && existingCustomHashes.Contains(s.Key)) continue;
			if (!uploadsAllowed || hasCachedBlob == null || !hasCachedBlob(s.Key)) {
				slides.RemoveAt(i);
			}
		}
	}

	private static int Clamp(int value, int min, int max) {
		if (value < min) return min;
		if (value > max) return max;
		return value;
	}
}
