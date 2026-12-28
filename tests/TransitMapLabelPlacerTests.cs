// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Circuitboards;
using Xunit;

namespace Signage.Tests;

public sealed class TransitMapLabelPlacerTests {
	private const float StageW = 656f;
	private const float StageH = 606f;

	[Fact]
	public void PenumbraNetwork_FitterAndLabelPlacerAvoidTracksLegendAndLabelCollisions() {
		// Mirrors the 9-station Penumbra network on a 2x2 console (~700x700 viewport -> 656x606 stage).
		Dictionary<string, (int x, int y)> grid = CreatePenumbraGrid();
		List<(string a, string b)> edges = CreatePenumbraEdges();

		const float legendW = 318f;
		const float legendH = 126f;
		MapRect2D legendRect = new(0f, StageH - legendH - 6f, legendW + 8f, StageH);

		Dictionary<string, MapPoint2D> fitted = TransitMapViewportFitter.Fit(
			grid, edges, StageW, StageH, hasLegend: true, legendW / StageW, legendH / StageH);

		float fittedHeight = fitted["Science Hub"].Y - fitted["Security"].Y;
		Assert.True(fittedHeight > StageH * 0.70f, $"Expected taller map span reclaiming top-right space, got {fittedHeight:F1}px of {StageH:F1}px.");
		AssertNoNodeInsideRect(fitted, legendRect);

		List<(MapPoint2D a, MapPoint2D b)> segments = BuildSegments(edges, fitted);
		List<MapLabelInput> inputs = BuildInputs(fitted, edges);
		List<MapLabelPlacement> placements = TransitMapLabelPlacer.ComputePlacements(inputs, segments, StageW, StageH, legendRect);

		Assert.Equal(grid.Count, placements.Count);
		Dictionary<string, MapLabelPlacement> byKey = AssertPlacementsClean(placements, segments, legendRect);

		// Transit Hub has tracks on NW, N, NE, SW, S so its open sector is to the East/Right.
		Assert.Equal(MapLabelSide.Right, byKey["Transit Hub"].Side);
		// Hydroponics has a track heading straight North, so it must not be placed on Top.
		Assert.NotEqual(MapLabelSide.Top, byKey["Hydroponics"].Side);
		// Industrial Hub must not collide rightward into Spaceport.
		Assert.NotEqual(MapLabelSide.Right, byKey["Industrial Hub"].Side);
	}

	[Fact]
	public void ViewportFitter_ClearTopLeftCornerUsesFullStageHeight() {
		// Concept-art style layout: top-left corner is empty, highest stop sits on the top-right.
		Dictionary<string, (int x, int y)> grid = new(StringComparer.Ordinal) {
			["Spaceport"] = (0, 1),
			["Transit Hub"] = (1, 1),
			["Habitation"] = (2, 1),
			["Operations"] = (3, 1),
			["Security"] = (3, 2),
			["Prison"] = (3, 3),
			["Industry"] = (1, 0)
		};
		List<(string a, string b)> edges = new() {
			("Spaceport", "Transit Hub"),
			("Transit Hub", "Habitation"),
			("Habitation", "Operations"),
			("Operations", "Security"),
			("Security", "Prison"),
			("Transit Hub", "Industry")
		};

		Dictionary<string, MapPoint2D> fitted = TransitMapViewportFitter.Fit(
			grid, edges, StageW, StageH, hasLegend: true, 0.42f, 0.19f);

		// Prison (top-right) should rise right up near the top margin alongside the top-left legend.
		Assert.True(fitted["Prison"].Y > StageH * 0.85f, $"Expected top-right node to reclaim top margin, got Y={fitted["Prison"].Y:F1}.");
	}

	private static Dictionary<string, (int x, int y)> CreatePenumbraGrid() => new(StringComparer.Ordinal) {
		["Science Hub"] = (-1, 2),
		["Hydroponics"] = (-1, 1),
		["Industrial Hub"] = (0, 1),
		["Spaceport"] = (1, 1),
		["Transit Hub"] = (0, 0),
		["Facilities"] = (-1, -1),
		["Habitation"] = (0, -1),
		["Security"] = (-2, -2),
		["Operations"] = (-1, -2)
	};

	private static List<(string a, string b)> CreatePenumbraEdges() => new() {
		("Science Hub", "Hydroponics"),
		("Hydroponics", "Transit Hub"),
		("Industrial Hub", "Transit Hub"),
		("Spaceport", "Transit Hub"),
		("Transit Hub", "Facilities"),
		("Facilities", "Security"),
		("Transit Hub", "Habitation"),
		("Habitation", "Operations"),
		("Security", "Operations")
	};

	private static void AssertNoNodeInsideRect(Dictionary<string, MapPoint2D> fitted, MapRect2D rect) {
		foreach (var kv in fitted) {
			bool inside = kv.Value.X < rect.MaxX && kv.Value.Y > rect.MinY;
			Assert.False(inside, $"Node '{kv.Key}' overlapped top-left legend card.");
		}
	}

	private static List<(MapPoint2D a, MapPoint2D b)> BuildSegments(
		List<(string a, string b)> edges,
		Dictionary<string, MapPoint2D> fitted
	) {
		List<(MapPoint2D a, MapPoint2D b)> segments = new(edges.Count);
		foreach (var (a, b) in edges) {
			segments.Add((fitted[a], fitted[b]));
		}
		return segments;
	}

	private static List<MapLabelInput> BuildInputs(
		Dictionary<string, MapPoint2D> fitted,
		List<(string a, string b)> edges
	) {
		Dictionary<string, int> degrees = new(StringComparer.Ordinal);
		foreach (var (a, b) in edges) {
			degrees[a] = degrees.TryGetValue(a, out int da) ? da + 1 : 1;
			degrees[b] = degrees.TryGetValue(b, out int db) ? db + 1 : 1;
		}

		List<MapLabelInput> inputs = new(fitted.Count);
		foreach (var kv in fitted) {
			bool isCurrent = kv.Key == "Facilities";
			bool isHub = kv.Key == "Transit Hub" || kv.Key == "Security" || kv.Key == "Operations";
			var (w, h) = TransitMapLabelPlacer.EstimateLabelSize(kv.Key, isCurrent);
			inputs.Add(new MapLabelInput(kv.Key, kv.Value.X, kv.Value.Y, isHub ? 19f : 16f, w, h, degrees[kv.Key], isCurrent));
		}
		return inputs;
	}

	private static Dictionary<string, MapLabelPlacement> AssertPlacementsClean(
		List<MapLabelPlacement> placements,
		List<(MapPoint2D a, MapPoint2D b)> segments,
		MapRect2D legendRect
	) {
		Dictionary<string, MapLabelPlacement> byKey = new(StringComparer.Ordinal);
		for (int i = 0; i < placements.Count; i++) {
			MapLabelPlacement p = placements[i];
			byKey[p.Key] = p;
			AssertSinglePlacement(p, placements, i + 1, segments, legendRect);
		}
		return byKey;
	}

	private static void AssertSinglePlacement(
		MapLabelPlacement p,
		List<MapLabelPlacement> all,
		int nextIndex,
		List<(MapPoint2D a, MapPoint2D b)> segments,
		MapRect2D legendRect
	) {
		Assert.True(p.Bounds.MinX >= 0f && p.Bounds.MaxX <= StageW, $"Label '{p.Key}' clipped horizontally.");
		Assert.True(p.Bounds.MinY >= 0f && p.Bounds.MaxY <= StageH, $"Label '{p.Key}' clipped vertically.");
		Assert.False(p.Bounds.Overlaps(legendRect), $"Label '{p.Key}' overlapped the legend card.");

		for (int j = nextIndex; j < all.Count; j++) {
			Assert.False(p.Bounds.Overlaps(all[j].Bounds), $"Labels '{p.Key}' and '{all[j].Key}' overlapped.");
		}
		for (int s = 0; s < segments.Count; s++) {
			Assert.False(
				TransitMapGeometry.SegmentIntersectsRect(segments[s].a, segments[s].b, p.Bounds),
				$"Label '{p.Key}' crossed track segment {s}.");
		}
	}
}
