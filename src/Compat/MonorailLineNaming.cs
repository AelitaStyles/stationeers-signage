// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text;

namespace Signage.Compat;

/// <summary>
/// Detects <c>"Line Prefix - Station Name"</c> naming conventions on Mon-O-Rail stops,
/// groups stops into named transit lines (even across shared switched track), strips
/// prefixes for map display labels, and matches colour names to vanilla paint swatch indices.
/// </summary>
public static class MonorailLineNaming {
	private static readonly string[] PrefixSeparators = { " - ", " \u2013 ", " -", "- " };

	private static readonly Dictionary<string, int> ColorNameToSwatch = new(StringComparer.OrdinalIgnoreCase) {
		["blue"] = 0,
		["cyan"] = 0,
		["azure"] = 0,
		["navy"] = 0,
		["grey"] = 1,
		["gray"] = 1,
		["silver"] = 1,
		["green"] = 2,
		["emerald"] = 2,
		["lime"] = 2,
		["orange"] = 3,
		["amber"] = 3,
		["red"] = 4,
		["crimson"] = 4,
		["scarlet"] = 4,
		["yellow"] = 5,
		["gold"] = 5,
		["white"] = 6,
		["black"] = 7,
		["brown"] = 8,
		["khaki"] = 9,
		["tan"] = 9,
		["sand"] = 9,
		["pink"] = 10,
		["magenta"] = 10,
		["rose"] = 10,
		["purple"] = 11,
		["violet"] = 11,
		["indigo"] = 11
	};

	/// <summary>
	/// Splits a station name of the form <c>"Foo Line - Bar"</c> at the first space-bounded dash separator.
	/// Hyphenated words without adjacent spaces (e.g. <c>"Sub-Level"</c>) are never split.
	/// </summary>
	public static bool TrySplitLinePrefix(string rawName, out string linePrefix, out string stationName) {
		linePrefix = string.Empty;
		stationName = string.Empty;
		if (string.IsNullOrWhiteSpace(rawName)) {
			return false;
		}

		string trimmed = rawName.Trim();
		if (!TryFindSeparator(trimmed, out int idx, out int sepLen)) {
			return false;
		}

		string prefix = trimmed.Substring(0, idx).Trim();
		string station = trimmed.Substring(idx + sepLen).Trim();
		if (prefix.Length == 0 || station.Length == 0) {
			return false;
		}

		linePrefix = prefix;
		stationName = station;
		return true;
	}

	private static bool TryFindSeparator(string trimmed, out int index, out int length) {
		for (int i = 0; i < PrefixSeparators.Length; i++) {
			string sep = PrefixSeparators[i];
			int idx = trimmed.IndexOf(sep, StringComparison.Ordinal);
			if (idx > 0) {
				index = idx;
				length = sep.Length;
				return true;
			}
		}
		index = -1;
		length = 0;
		return false;
	}

	/// <summary>
	/// Strips the <c>"Prefix - "</c> portion from <paramref name="displayName"/> for rendered map labels
	/// when the line uses prefix naming or the parsed prefix matches <paramref name="lineName"/>.
	/// </summary>
	public static string FormatMapStationLabel(string displayName, string lineName, bool stripAnyPrefix) {
		if (string.IsNullOrWhiteSpace(displayName)) {
			return string.Empty;
		}
		if (!TrySplitLinePrefix(displayName, out string parsedPrefix, out string stationName)) {
			return displayName.Trim();
		}
		if (stripAnyPrefix
			|| (!string.IsNullOrWhiteSpace(lineName) && string.Equals(parsedPrefix, lineName.Trim(), StringComparison.OrdinalIgnoreCase))) {
			return stationName;
		}
		return displayName.Trim();
	}

	/// <summary>
	/// Alternates between the line prefix and station name every <paramref name="phaseSeconds"/>
	/// when <paramref name="rawName"/> uses the <c>"Prefix - Station"</c> convention, leaving
	/// plain station names unchanged.
	/// </summary>
	public static string FormatAlternatingTrainSign(string rawName, float elapsedSeconds, float phaseSeconds = 3f) {
		if (!TrySplitLinePrefix(rawName, out string linePrefix, out string stationName)) {
			return rawName ?? string.Empty;
		}
		float period = phaseSeconds > 0.1f ? phaseSeconds : 3f;
		int phase = (int)Math.Floor(Math.Max(0f, elapsedSeconds) / period);
		return (phase & 1) == 0 ? linePrefix : stationName;
	}

	/// <summary>
	/// Returns <c>true</c> when <paramref name="name"/> is empty or matches the auto-generated
	/// <c>"Line N"</c> placeholder pattern.
	/// </summary>
	public static bool IsDefaultLineName(string name) {
		if (string.IsNullOrWhiteSpace(name)) return true;
		string trimmed = name.Trim();
		if (!trimmed.StartsWith("Line ", StringComparison.OrdinalIgnoreCase) || trimmed.Length <= 5) {
			return false;
		}
		for (int i = 5; i < trimmed.Length; i++) {
			if (!char.IsDigit(trimmed[i])) return false;
		}
		return true;
	}

	/// <summary>
	/// Attempts to match a whole colour word inside <paramref name="lineName"/> (e.g. <c>"Orange Line"</c>)
	/// to a Stationeers vanilla paint swatch index (<c>0..11</c>).
	/// </summary>
	public static bool TryGuessColorIndex(string lineName, out int colorIndex) {
		colorIndex = -1;
		if (string.IsNullOrWhiteSpace(lineName)) {
			return false;
		}

		int start = -1;
		for (int i = 0; i <= lineName.Length; i++) {
			bool isLetter = i < lineName.Length && char.IsLetter(lineName[i]);
			if (isLetter && start < 0) {
				start = i;
			} else if (!isLetter && start >= 0) {
				string word = lineName.Substring(start, i - start);
				if (ColorNameToSwatch.TryGetValue(word, out colorIndex)) {
					return true;
				}
				start = -1;
			}
		}
		return false;
	}

	/// <summary>
	/// Computes a deterministic negative 64-bit route ID for a prefix-derived line so it stays
	/// stable across rail edits and switch changes without colliding with positive Thing ReferenceIds.
	/// </summary>
	public static long ComputePrefixRouteId(string prefix) {
		string key = (prefix ?? string.Empty).Trim().ToLowerInvariant();
		byte[] bytes = Encoding.UTF8.GetBytes(key);
		ulong hash = 14695981039346656037UL;
		for (int i = 0; i < bytes.Length; i++) {
			hash ^= bytes[i];
			hash *= 1099511628211UL;
		}
		long signed = unchecked((long)(hash | 0x8000000000000000UL));
		return signed != 0L ? signed : -1L;
	}

	/// <summary>
	/// Applies <c>"Prefix - Station"</c> line detection to physical rail islands. Islands with at least
	/// two prefixed stops are grouped into named prefix lines (merging same-prefix stops across islands
	/// and splitting multi-prefix shared track cleanly while preserving physical stop-to-stop edges).
	/// </summary>
	public static List<MonorailIsland> ApplyPrefixGrouping(
		IReadOnlyList<MonorailIsland> physicalIslands,
		IReadOnlyDictionary<long, string> stopNames
	) => MonorailPrefixLineGrouper.Group(physicalIslands, stopNames);
}

/// <summary>
/// Splits or merges physical <see cref="MonorailIsland"/>s into prefix-named lines when stops follow
/// the <c>"Prefix - Station"</c> convention.
/// </summary>
internal static class MonorailPrefixLineGrouper {
	private sealed class PrefixBucket {
		public string DisplayName;
		public readonly List<MonorailIsland> Slices = new();
	}

	internal static List<MonorailIsland> Group(
		IReadOnlyList<MonorailIsland> physicalIslands,
		IReadOnlyDictionary<long, string> stopNames
	) {
		List<MonorailIsland> passthrough = new();
		if (physicalIslands == null || physicalIslands.Count == 0) {
			return passthrough;
		}

		Dictionary<string, int> globalPrefixCounts = CountGlobalPrefixes(physicalIslands, stopNames);
		Dictionary<string, PrefixBucket> buckets = new(StringComparer.OrdinalIgnoreCase);
		List<string> bucketOrder = new();

		for (int i = 0; i < physicalIslands.Count; i++) {
			ProcessIsland(physicalIslands[i], stopNames, globalPrefixCounts, buckets, bucketOrder, passthrough);
		}

		List<MonorailIsland> results = new(buckets.Count + passthrough.Count);
		bucketOrder.Sort(StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < bucketOrder.Count; i++) {
			results.Add(MergePrefixBucket(buckets[bucketOrder[i]]));
		}
		results.AddRange(passthrough);
		return results;
	}

	private static Dictionary<string, int> CountGlobalPrefixes(
		IReadOnlyList<MonorailIsland> physicalIslands,
		IReadOnlyDictionary<long, string> stopNames
	) {
		Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
		if (stopNames == null) return counts;

		for (int i = 0; i < physicalIslands.Count; i++) {
			List<long> stops = physicalIslands[i].OrderedStopIds;
			for (int j = 0; j < stops.Count; j++) {
				if (stopNames.TryGetValue(stops[j], out string name)
					&& MonorailLineNaming.TrySplitLinePrefix(name, out string prefix, out _)) {
					counts[prefix] = counts.TryGetValue(prefix, out int c) ? c + 1 : 1;
				}
			}
		}
		return counts;
	}

	private static void ProcessIsland(
		MonorailIsland island,
		IReadOnlyDictionary<long, string> stopNames,
		Dictionary<string, int> globalPrefixCounts,
		Dictionary<string, PrefixBucket> buckets,
		List<string> bucketOrder,
		List<MonorailIsland> passthrough
	) {
		Dictionary<string, List<long>> byPrefix = new(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, string> displayByPrefix = new(StringComparer.OrdinalIgnoreCase);
		List<long> unprefixed = new();
		int prefixedCount = ClassifyIslandStops(island, stopNames, byPrefix, displayByPrefix, unprefixed);

		if (prefixedCount == 0 || (prefixedCount == 1 && !HasRecurringPrefix(byPrefix, globalPrefixCounts))) {
			passthrough.Add(island);
			return;
		}

		if (byPrefix.Count == 1) {
			AttachSinglePrefixIsland(island, byPrefix, displayByPrefix, buckets, bucketOrder);
			return;
		}

		SplitMultiPrefixIsland(island, byPrefix, displayByPrefix, unprefixed, buckets, bucketOrder, passthrough);
	}

	private static bool HasRecurringPrefix(
		Dictionary<string, List<long>> byPrefix,
		Dictionary<string, int> globalPrefixCounts
	) {
		foreach (string prefix in byPrefix.Keys) {
			if (globalPrefixCounts.TryGetValue(prefix, out int count) && count >= 2) {
				return true;
			}
		}
		return false;
	}

	private static int ClassifyIslandStops(
		MonorailIsland island,
		IReadOnlyDictionary<long, string> stopNames,
		Dictionary<string, List<long>> byPrefix,
		Dictionary<string, string> displayByPrefix,
		List<long> unprefixed
	) {
		int prefixedCount = 0;
		for (int i = 0; i < island.OrderedStopIds.Count; i++) {
			long stopId = island.OrderedStopIds[i];
			string name = stopNames != null && stopNames.TryGetValue(stopId, out string found) ? found : string.Empty;
			if (MonorailLineNaming.TrySplitLinePrefix(name, out string prefix, out _)) {
				prefixedCount++;
				if (!byPrefix.TryGetValue(prefix, out List<long> list)) {
					list = new List<long>();
					byPrefix[prefix] = list;
					displayByPrefix[prefix] = prefix;
				}
				list.Add(stopId);
			} else {
				unprefixed.Add(stopId);
			}
		}
		return prefixedCount;
	}

	private static void AttachSinglePrefixIsland(
		MonorailIsland island,
		Dictionary<string, List<long>> byPrefix,
		Dictionary<string, string> displayByPrefix,
		Dictionary<string, PrefixBucket> buckets,
		List<string> bucketOrder
	) {
		using Dictionary<string, List<long>>.KeyCollection.Enumerator e = byPrefix.Keys.GetEnumerator();
		if (!e.MoveNext()) return;
		AddSliceToBucket(buckets, bucketOrder, displayByPrefix[e.Current], island);
	}

	private static void SplitMultiPrefixIsland(
		MonorailIsland island,
		Dictionary<string, List<long>> byPrefix,
		Dictionary<string, string> displayByPrefix,
		List<long> unprefixed,
		Dictionary<string, PrefixBucket> buckets,
		List<string> bucketOrder,
		List<MonorailIsland> passthrough
	) {
		foreach (var kv in byPrefix) {
			MonorailIsland slice = ProjectSubIsland(island, kv.Value, displayByPrefix[kv.Key]);
			AddSliceToBucket(buckets, bucketOrder, displayByPrefix[kv.Key], slice);
		}
		if (unprefixed.Count > 0) {
			MonorailIsland remainder = ProjectSubIsland(island, unprefixed, string.Empty);
			remainder.RouteId = island.RouteId;
			passthrough.Add(remainder);
		}
	}

	private static void AddSliceToBucket(
		Dictionary<string, PrefixBucket> buckets,
		List<string> bucketOrder,
		string displayName,
		MonorailIsland slice
	) {
		if (!buckets.TryGetValue(displayName, out PrefixBucket bucket)) {
			bucket = new PrefixBucket { DisplayName = displayName };
			buckets[displayName] = bucket;
			bucketOrder.Add(displayName);
		}
		bucket.Slices.Add(slice);
	}

	private static MonorailIsland ProjectSubIsland(MonorailIsland source, List<long> subsetStopIds, string lineName) {
		Dictionary<long, string> keepMap = new(subsetStopIds.Count);
		Dictionary<string, long> keyToId = new(subsetStopIds.Count, StringComparer.Ordinal);
		for (int i = 0; i < subsetStopIds.Count; i++) {
			long id = subsetStopIds[i];
			string key = id.ToString();
			keepMap[id] = key;
			keyToId[key] = id;
		}

		ProjectedStopGraph projected = MonorailRailGraph.ProjectActiveStopGraph(source.OrderedStopIds, source.StopEdges, keepMap);
		MonorailIsland slice = new() {
			RouteId = !string.IsNullOrEmpty(lineName) ? MonorailLineNaming.ComputePrefixRouteId(lineName) : source.RouteId,
			LineName = lineName,
			HasPrefixName = !string.IsNullOrEmpty(lineName),
			Looping = projected.Looping
		};

		for (int i = 0; i < projected.NodeKeys.Count; i++) {
			slice.OrderedStopIds.Add(keyToId[projected.NodeKeys[i]]);
		}
		for (int i = 0; i < projected.Edges.Count; i++) {
			long a = keyToId[projected.Edges[i].a];
			long b = keyToId[projected.Edges[i].b];
			slice.StopEdges.Add(a < b ? (a, b) : (b, a));
		}
		for (int i = 0; i < subsetStopIds.Count; i++) {
			slice.RailIds.Add(subsetStopIds[i]);
		}
		return slice;
	}

	private static MonorailIsland MergePrefixBucket(PrefixBucket bucket) {
		MonorailIsland merged = new() {
			RouteId = MonorailLineNaming.ComputePrefixRouteId(bucket.DisplayName),
			LineName = bucket.DisplayName,
			HasPrefixName = true
		};

		HashSet<long> seenStops = new();
		HashSet<(long a, long b)> seenEdges = new();

		for (int s = 0; s < bucket.Slices.Count; s++) {
			MonorailIsland slice = bucket.Slices[s];
			if (slice.Looping) merged.Looping = true;
			AppendSliceData(slice, merged, seenStops, seenEdges);
		}
		return merged;
	}

	private static void AppendSliceData(
		MonorailIsland slice,
		MonorailIsland merged,
		HashSet<long> seenStops,
		HashSet<(long a, long b)> seenEdges
	) {
		for (int i = 0; i < slice.OrderedStopIds.Count; i++) {
			long id = slice.OrderedStopIds[i];
			if (seenStops.Add(id)) merged.OrderedStopIds.Add(id);
		}
		for (int i = 0; i < slice.StopEdges.Count; i++) {
			var edge = slice.StopEdges[i];
			var norm = edge.a < edge.b ? edge : (edge.b, edge.a);
			if (seenEdges.Add(norm)) merged.StopEdges.Add(norm);
		}
		foreach (long railId in slice.RailIds) {
			merged.RailIds.Add(railId);
		}
	}
}
