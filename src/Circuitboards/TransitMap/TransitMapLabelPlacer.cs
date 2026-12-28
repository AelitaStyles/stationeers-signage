// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace Signage.Circuitboards;

/// <summary>Lightweight 2D point for pure-C# transit map geometry calculations.</summary>
public readonly struct MapPoint2D {
	public readonly float X;
	public readonly float Y;

	public MapPoint2D(float x, float y) {
		X = x;
		Y = y;
	}
}

/// <summary>Axis-aligned 2D rectangle in virtual stage pixels (Y increasing upward).</summary>
public readonly struct MapRect2D {
	public readonly float MinX;
	public readonly float MinY;
	public readonly float MaxX;
	public readonly float MaxY;

	public MapRect2D(float minX, float minY, float maxX, float maxY) {
		MinX = minX;
		MinY = minY;
		MaxX = maxX;
		MaxY = maxY;
	}

	public bool IsEmpty => MaxX <= MinX || MaxY <= MinY;

	/// <summary>Returns a rectangle expanded outward by <paramref name="margin"/> on every side.</summary>
	public MapRect2D Expand(float margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);

	/// <summary>Returns <c>true</c> when this rectangle overlaps <paramref name="other"/>.</summary>
	public bool Overlaps(MapRect2D other) =>
		!IsEmpty && !other.IsEmpty
		&& MinX < other.MaxX && MaxX > other.MinX
		&& MinY < other.MaxY && MaxY > other.MinY;
}

/// <summary>Preferred compass side for anchoring a station label relative to its roundel.</summary>
public enum MapLabelSide {
	Right,
	Left,
	Top,
	Bottom,
	TopRight,
	TopLeft,
	BottomRight,
	BottomLeft
}

/// <summary>Pure-data input describing one station node for track-aware label placement.</summary>
public readonly struct MapLabelInput {
	public readonly string Key;
	public readonly float X;
	public readonly float Y;
	public readonly float NodeRadius;
	public readonly float Width;
	public readonly float Height;
	public readonly int Degree;
	public readonly bool IsCurrent;

	public MapLabelInput(
		string key,
		float x,
		float y,
		float nodeRadius,
		float width,
		float height,
		int degree,
		bool isCurrent
	) {
		Key = key;
		X = x;
		Y = y;
		NodeRadius = nodeRadius;
		Width = width;
		Height = height;
		Degree = degree;
		IsCurrent = isCurrent;
	}
}

/// <summary>Computed anchor offset, pivot, compass side, and pixel bounds for one station label.</summary>
public readonly struct MapLabelPlacement {
	public readonly string Key;
	public readonly MapLabelSide Side;
	public readonly float OffsetX;
	public readonly float OffsetY;
	public readonly float PivotX;
	public readonly float PivotY;
	public readonly MapRect2D Bounds;

	public MapLabelPlacement(
		string key,
		MapLabelSide side,
		float offsetX,
		float offsetY,
		float pivotX,
		float pivotY,
		MapRect2D bounds
	) {
		Key = key;
		Side = side;
		OffsetX = offsetX;
		OffsetY = offsetY;
		PivotX = pivotX;
		PivotY = pivotY;
		Bounds = bounds;
	}
}

/// <summary>
/// Maps integer schematic grid coordinates into pixel coordinates that reclaim unused stage space
/// while preserving uniform octilinear scaling and avoiding the top-left legend card.
/// </summary>
public static class TransitMapViewportFitter {
	/// <summary>
	/// Fits <paramref name="gridPos"/> into a stage of size <paramref name="texW"/> by <paramref name="texH"/>,
	/// keeping uniform 45-degree scaling and avoiding overlap with the top-left legend box.
	/// </summary>
	public static Dictionary<string, MapPoint2D> Fit(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		IReadOnlyList<(string a, string b)> edges,
		float texW,
		float texH,
		bool hasLegend,
		float legendNormW,
		float legendNormH
	) {
		Dictionary<string, MapPoint2D> result = new(gridPos.Count, StringComparer.Ordinal);
		if (gridPos.Count == 0) return result;

		ComputeBounds(gridPos.Values, out float minX, out float maxX, out float minY, out float maxY);

		float padX = texW * 0.11f;
		float padBottom = texH * 0.085f;
		float padTopBase = texH * 0.075f;

		if (gridPos.Count == 1) {
			float singleY = padBottom + Math.Max(16f, texH - padBottom - padTopBase) * 0.5f;
			foreach (string key in gridPos.Keys) {
				result[key] = new MapPoint2D(texW * 0.5f, singleY);
			}
			return result;
		}

		float spanX = Math.Max(1f, maxX - minX);
		float spanY = Math.Max(1f, maxY - minY);
		ComputeCenteredTransform(texW, texH, padX, padBottom, padTopBase, spanX, spanY, out float scale, out float offsetX, out float offsetY);

		if (hasLegend) {
			float exclMaxX = TransitMapGeometry.Clamp(legendNormW + 0.045f, 0.15f, 0.65f) * texW;
			float exclMinY = TransitMapGeometry.Clamp(1f - legendNormH - 0.035f, 0.58f, 0.96f) * texH;
			ResolveLegendOverlap(gridPos, edges, minX, maxX, minY, spanX, spanY, texW, texH, padX, padBottom, exclMaxX, exclMinY, ref scale, ref offsetX, ref offsetY);
		}

		foreach (var kv in gridPos) {
			float px = offsetX + (kv.Value.x - minX) * scale;
			float py = offsetY + (kv.Value.y - minY) * scale;
			result[kv.Key] = new MapPoint2D(px, py);
		}
		return result;
	}

	private static void ComputeBounds(
		IEnumerable<(int x, int y)> coords,
		out float minX,
		out float maxX,
		out float minY,
		out float maxY
	) {
		minX = float.MaxValue;
		maxX = float.MinValue;
		minY = float.MaxValue;
		maxY = float.MinValue;
		foreach (var (x, y) in coords) {
			if (x < minX) minX = x;
			if (x > maxX) maxX = x;
			if (y < minY) minY = y;
			if (y > maxY) maxY = y;
		}
	}

	private static void ComputeCenteredTransform(
		float texW,
		float texH,
		float padX,
		float padBottom,
		float padTop,
		float spanX,
		float spanY,
		out float scale,
		out float offsetX,
		out float offsetY
	) {
		float availW = Math.Max(16f, texW - padX * 2f);
		float availH = Math.Max(16f, texH - padBottom - padTop);
		scale = Math.Min(Math.Min(availW / spanX, availH / spanY), Math.Min(availW, availH) * 0.50f);
		offsetX = padX + (availW - spanX * scale) * 0.5f;
		offsetY = padBottom + (availH - spanY * scale) * 0.5f;
	}

	private static void ResolveLegendOverlap(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		IReadOnlyList<(string a, string b)> edges,
		float minX,
		float maxX,
		float minY,
		float spanX,
		float spanY,
		float texW,
		float texH,
		float padX,
		float padBottom,
		float exclMaxX,
		float exclMinY,
		ref float scale,
		ref float offsetX,
		ref float offsetY
	) {
		MapRect2D legendRect = new(0f, exclMinY, exclMaxX, texH);
		if (!GraphOverlapsRect(gridPos, edges, minX, minY, scale, offsetX, offsetY, legendRect)) {
			return;
		}

		// Candidate 1: clear the top-left legend vertically by reserving only the legend's actual height.
		float padTop = Math.Min(texH * 0.34f, (texH - exclMinY) + texH * 0.01f);
		ComputeCenteredTransform(texW, texH, padX, padBottom, padTop, spanX, spanY, out float belowScale, out float belowOffsetX, out float belowOffsetY);

		// Candidate 2: keep full height by shifting/fitting the top-left branch to the right of the legend.
		if (TryFitRightOfLegend(gridPos, edges, minX, maxX, minY, spanY, texW, texH, padX, padBottom, exclMaxX, exclMinY, legendRect, scale, out float rightScale, out float rightOffsetX, out float rightOffsetY)
			&& rightScale > belowScale * 1.06f) {
			scale = rightScale;
			offsetX = rightOffsetX;
			offsetY = rightOffsetY;
			return;
		}

		scale = belowScale;
		offsetX = belowOffsetX;
		offsetY = belowOffsetY;
	}

	private static bool TryFitRightOfLegend(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		IReadOnlyList<(string a, string b)> edges,
		float minX,
		float maxX,
		float minY,
		float spanY,
		float texW,
		float texH,
		float padX,
		float padBottom,
		float exclMaxX,
		float exclMinY,
		MapRect2D legendRect,
		float maxScale,
		out float fitScale,
		out float fitOffsetX,
		out float fitOffsetY
	) {
		fitScale = 0f;
		fitOffsetX = 0f;
		fitOffsetY = 0f;

		float padTopBase = texH * 0.075f;
		float availH = Math.Max(16f, texH - padBottom - padTopBase);
		float leftMostTopNodeX = FindLeftmostUpperNodeX(gridPos, minY, spanY, padBottom, availH, exclMinY, maxScale);
		if (leftMostTopNodeX >= float.MaxValue * 0.5f) {
			return false;
		}

		float targetX = exclMaxX + 1f;
		float rightSpan = maxX - leftMostTopNodeX;
		float availRightW = (texW - padX) - targetX;
		if (availRightW <= 24f) return false;

		float candidateScale = rightSpan > 0.01f ? Math.Min(maxScale, availRightW / rightSpan) : maxScale;
		float candidateOffsetX = targetX - (leftMostTopNodeX - minX) * candidateScale;
		float candidateOffsetY = padBottom + (availH - spanY * candidateScale) * 0.5f;

		if (candidateOffsetX < padX * 0.65f) return false;
		if (GraphOverlapsRect(gridPos, edges, minX, minY, candidateScale, candidateOffsetX, candidateOffsetY, legendRect)) {
			return false;
		}

		fitScale = candidateScale;
		fitOffsetX = candidateOffsetX;
		fitOffsetY = candidateOffsetY;
		return true;
	}

	private static float FindLeftmostUpperNodeX(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		float minY,
		float spanY,
		float padBottom,
		float availH,
		float exclMinY,
		float probeScale
	) {
		float offsetY = padBottom + (availH - spanY * probeScale) * 0.5f;
		float leftmost = float.MaxValue;
		foreach (var pos in gridPos.Values) {
			float py = offsetY + (pos.y - minY) * probeScale;
			if (py >= exclMinY && pos.x < leftmost) {
				leftmost = pos.x;
			}
		}
		return leftmost;
	}

	private static bool GraphOverlapsRect(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		IReadOnlyList<(string a, string b)> edges,
		float minX,
		float minY,
		float scale,
		float offsetX,
		float offsetY,
		MapRect2D rect
	) => AnyNodeInsideRect(gridPos, minX, minY, scale, offsetX, offsetY, rect)
		|| AnyEdgeIntersectsRect(gridPos, edges, minX, minY, scale, offsetX, offsetY, rect);

	private static bool AnyNodeInsideRect(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		float minX,
		float minY,
		float scale,
		float offsetX,
		float offsetY,
		MapRect2D rect
	) {
		foreach (var pos in gridPos.Values) {
			float px = offsetX + (pos.x - minX) * scale;
			float py = offsetY + (pos.y - minY) * scale;
			if (px >= rect.MinX && px <= rect.MaxX && py >= rect.MinY && py <= rect.MaxY) {
				return true;
			}
		}
		return false;
	}

	private static bool AnyEdgeIntersectsRect(
		IReadOnlyDictionary<string, (int x, int y)> gridPos,
		IReadOnlyList<(string a, string b)> edges,
		float minX,
		float minY,
		float scale,
		float offsetX,
		float offsetY,
		MapRect2D rect
	) {
		if (edges == null) return false;
		for (int i = 0; i < edges.Count; i++) {
			if (!gridPos.TryGetValue(edges[i].a, out var ga) || !gridPos.TryGetValue(edges[i].b, out var gb)) continue;
			MapPoint2D pa = new(offsetX + (ga.x - minX) * scale, offsetY + (ga.y - minY) * scale);
			MapPoint2D pb = new(offsetX + (gb.x - minX) * scale, offsetY + (gb.y - minY) * scale);
			if (TransitMapGeometry.SegmentIntersectsRect(pa, pb, rect)) {
				return true;
			}
		}
		return false;
	}
}

/// <summary>
/// Places multi-line network station labels in clear sectors around each roundel so labels
/// avoid crossing tracks, overlapping neighbouring labels, or colliding with the legend card.
/// </summary>
public static class TransitMapLabelPlacer {
	private static readonly MapLabelSide[] CandidateOrder = {
		MapLabelSide.Right,
		MapLabelSide.Left,
		MapLabelSide.Top,
		MapLabelSide.Bottom,
		MapLabelSide.TopRight,
		MapLabelSide.TopLeft,
		MapLabelSide.BottomRight,
		MapLabelSide.BottomLeft
	};

	/// <summary>
	/// Computes non-overlapping, track-aware label placements for every node in <paramref name="nodes"/>.
	/// </summary>
	public static List<MapLabelPlacement> ComputePlacements(
		IReadOnlyList<MapLabelInput> nodes,
		IReadOnlyList<(MapPoint2D a, MapPoint2D b)> segments,
		float stageW,
		float stageH,
		MapRect2D legendExclusion
	) {
		List<MapLabelPlacement> results = new(nodes.Count);
		if (nodes == null || nodes.Count == 0) return results;

		List<MapLabelInput> ordered = SortByConstraint(nodes);
		List<MapRect2D> placedLabels = new(nodes.Count);

		for (int i = 0; i < ordered.Count; i++) {
			MapLabelInput node = ordered[i];
			List<MapPoint2D> rays = CollectIncidentRays(node, segments);
			MapLabelPlacement best = ChooseBestSide(node, nodes, segments, rays, placedLabels, stageW, stageH, legendExclusion);
			results.Add(best);
			placedLabels.Add(best.Bounds);
		}
		return results;
	}

	/// <summary>
	/// Estimates a mixed-case station label's virtual pixel box at the standard 13 px network font size.
	/// </summary>
	public static (float width, float height) EstimateLabelSize(string text, bool isCurrent) {
		string clean = (text ?? string.Empty).Trim();
		float rawW = Math.Max(34f, clean.Length * 7.6f + 6f);
		float w;
		float h;
		if (rawW > 142f && clean.IndexOf(' ') >= 0) {
			w = Math.Min(142f, rawW * 0.62f + 12f);
			h = 33f;
		} else {
			w = Math.Min(164f, rawW);
			h = 18f;
		}

		if (isCurrent) {
			w += 14f;
			h = Math.Max(h, 19f);
		}
		return (w, h);
	}

	private static List<MapLabelInput> SortByConstraint(IReadOnlyList<MapLabelInput> nodes) {
		List<MapLabelInput> sorted = new(nodes);
		sorted.Sort((a, b) => {
			int cur = b.IsCurrent.CompareTo(a.IsCurrent);
			if (cur != 0) return cur;
			int deg = b.Degree.CompareTo(a.Degree);
			if (deg != 0) return deg;
			int yCmp = b.Y.CompareTo(a.Y);
			if (yCmp != 0) return yCmp;
			return a.X.CompareTo(b.X);
		});
		return sorted;
	}

	private static List<MapPoint2D> CollectIncidentRays(
		MapLabelInput node,
		IReadOnlyList<(MapPoint2D a, MapPoint2D b)> segments
	) {
		List<MapPoint2D> rays = new(6);
		if (segments == null) return rays;
		float snapSq = Math.Max(16f, (node.NodeRadius + 4f) * (node.NodeRadius + 4f));

		for (int i = 0; i < segments.Count; i++) {
			var (a, b) = segments[i];
			TryAddEndpointRay(node, a, b, snapSq, rays);
			TryAddEndpointRay(node, b, a, snapSq, rays);
		}
		return rays;
	}

	private static void TryAddEndpointRay(
		MapLabelInput node,
		MapPoint2D near,
		MapPoint2D far,
		float snapSq,
		List<MapPoint2D> rays
	) {
		float ndx = near.X - node.X;
		float ndy = near.Y - node.Y;
		if (ndx * ndx + ndy * ndy > snapSq) return;

		float dx = far.X - near.X;
		float dy = far.Y - near.Y;
		float len = (float)Math.Sqrt(dx * dx + dy * dy);
		if (len > 0.01f) {
			rays.Add(new MapPoint2D(dx / len, dy / len));
		}
	}

	private static MapLabelPlacement ChooseBestSide(
		MapLabelInput node,
		IReadOnlyList<MapLabelInput> allNodes,
		IReadOnlyList<(MapPoint2D a, MapPoint2D b)> segments,
		List<MapPoint2D> rays,
		List<MapRect2D> placedLabels,
		float stageW,
		float stageH,
		MapRect2D legendExclusion
	) {
		MapLabelPlacement best = default;
		float bestScore = float.MaxValue;

		for (int i = 0; i < CandidateOrder.Length; i++) {
			MapLabelPlacement candidate = BuildCandidate(node, CandidateOrder[i]);
			float score = ScoreCandidate(node, candidate, allNodes, segments, rays, placedLabels, stageW, stageH, legendExclusion);
			if (score < bestScore) {
				bestScore = score;
				best = candidate;
			}
		}
		return best;
	}

	private static MapLabelPlacement BuildCandidate(MapLabelInput node, MapLabelSide side) {
		float gap = node.NodeRadius + 7f;
		float diag = gap * 0.82f;
		var (ox, oy, px, py) = GetSideGeometry(side, gap, diag);

		float anchorX = node.X + ox;
		float anchorY = node.Y + oy;
		float minX = anchorX - px * node.Width;
		float minY = anchorY - py * node.Height;
		MapRect2D bounds = new(minX, minY, minX + node.Width, minY + node.Height);
		return new MapLabelPlacement(node.Key, side, ox, oy, px, py, bounds);
	}

	private static (float ox, float oy, float px, float py) GetSideGeometry(MapLabelSide side, float gap, float diag) => side switch {
		MapLabelSide.Right       => (gap, 0f, 0f, 0.5f),
		MapLabelSide.Left        => (-gap, 0f, 1f, 0.5f),
		MapLabelSide.Top         => (0f, gap, 0.5f, 0f),
		MapLabelSide.Bottom      => (0f, -gap, 0.5f, 1f),
		MapLabelSide.TopRight    => (diag, diag, 0f, 0f),
		MapLabelSide.TopLeft     => (-diag, diag, 1f, 0f),
		MapLabelSide.BottomRight => (diag, -diag, 0f, 1f),
		_                        => (-diag, -diag, 1f, 1f)
	};

	private static float ScoreCandidate(
		MapLabelInput node,
		MapLabelPlacement candidate,
		IReadOnlyList<MapLabelInput> allNodes,
		IReadOnlyList<(MapPoint2D a, MapPoint2D b)> segments,
		List<MapPoint2D> rays,
		List<MapRect2D> placedLabels,
		float stageW,
		float stageH,
		MapRect2D legendExclusion
	) {
		float score = ComputeOutOfBoundsPenalty(candidate.Bounds, stageW, stageH);
		if (!legendExclusion.IsEmpty && candidate.Bounds.Overlaps(legendExclusion)) {
			score += 8000f;
		}
		score += ComputeLabelOverlapPenalty(candidate.Bounds, placedLabels);
		score += ComputeNodeOverlapPenalty(node.Key, candidate.Bounds, allNodes);
		score += ComputeTrackCrossingPenalty(candidate.Bounds, segments);
		score += ComputeRayAnglePenalty(candidate.Side, rays);
		score += GetSideTieBreaker(candidate.Side);
		return score;
	}

	private static float ComputeOutOfBoundsPenalty(MapRect2D rect, float stageW, float stageH) {
		const float margin = 6f;
		float overflow = 0f;
		if (rect.MinX < margin) overflow += margin - rect.MinX;
		if (rect.MaxX > stageW - margin) overflow += rect.MaxX - (stageW - margin);
		if (rect.MinY < margin) overflow += margin - rect.MinY;
		if (rect.MaxY > stageH - margin) overflow += rect.MaxY - (stageH - margin);
		return overflow > 0f ? 10000f + overflow * 50f : 0f;
	}

	private static float ComputeLabelOverlapPenalty(MapRect2D rect, List<MapRect2D> placedLabels) {
		MapRect2D padded = rect.Expand(4f);
		float penalty = 0f;
		for (int i = 0; i < placedLabels.Count; i++) {
			if (padded.Overlaps(placedLabels[i])) {
				penalty += 5000f;
			}
		}
		return penalty;
	}

	private static float ComputeNodeOverlapPenalty(string selfKey, MapRect2D rect, IReadOnlyList<MapLabelInput> allNodes) {
		float penalty = 0f;
		for (int i = 0; i < allNodes.Count; i++) {
			MapLabelInput other = allNodes[i];
			if (string.Equals(other.Key, selfKey, StringComparison.Ordinal)) continue;
			float r = other.NodeRadius + 4f;
			MapRect2D nodeBox = new(other.X - r, other.Y - r, other.X + r, other.Y + r);
			if (rect.Overlaps(nodeBox)) {
				penalty += 4000f;
			}
		}
		return penalty;
	}

	private static float ComputeTrackCrossingPenalty(MapRect2D rect, IReadOnlyList<(MapPoint2D a, MapPoint2D b)> segments) {
		if (segments == null) return 0f;
		MapRect2D inflated = rect.Expand(3f);
		float penalty = 0f;
		for (int i = 0; i < segments.Count; i++) {
			if (TransitMapGeometry.SegmentIntersectsRect(segments[i].a, segments[i].b, inflated)) {
				penalty += 2200f;
			}
		}
		return penalty;
	}

	private static float ComputeRayAnglePenalty(MapLabelSide side, List<MapPoint2D> rays) {
		if (rays.Count == 0) return 0f;
		MapPoint2D dir = GetSideUnitDir(side);
		float maxDot = -1f;
		for (int i = 0; i < rays.Count; i++) {
			float dot = dir.X * rays[i].X + dir.Y * rays[i].Y;
			if (dot > maxDot) maxDot = dot;
		}

		float clamped = TransitMapGeometry.Clamp(maxDot, -1f, 1f);
		float minAngleDeg = (float)(Math.Acos(clamped) * (180.0 / Math.PI));
		if (minAngleDeg < 30f) return 1400f;
		return minAngleDeg < 90f ? (90f - minAngleDeg) * 5f : 0f;
	}

	private static MapPoint2D GetSideUnitDir(MapLabelSide side) => side switch {
		MapLabelSide.Right       => new(1f, 0f),
		MapLabelSide.Left        => new(-1f, 0f),
		MapLabelSide.Top         => new(0f, 1f),
		MapLabelSide.Bottom      => new(0f, -1f),
		MapLabelSide.TopRight    => new(0.7071f, 0.7071f),
		MapLabelSide.TopLeft     => new(-0.7071f, 0.7071f),
		MapLabelSide.BottomRight => new(0.7071f, -0.7071f),
		_                        => new(-0.7071f, -0.7071f)
	};

	private static float GetSideTieBreaker(MapLabelSide side) => side switch {
		MapLabelSide.Right  => 0f,
		MapLabelSide.Left   => 4f,
		MapLabelSide.Top    => 8f,
		MapLabelSide.Bottom => 10f,
		_                   => 34f
	};
}

/// <summary>Shared geometric primitives for transit map intersection tests.</summary>
internal static class TransitMapGeometry {
	/// <summary>
	/// Returns <c>true</c> when line segment <paramref name="a"/>-<paramref name="b"/> intersects
	/// axis-aligned rectangle <paramref name="rect"/> using Liang-Barsky slab clipping.
	/// </summary>
	internal static bool SegmentIntersectsRect(MapPoint2D a, MapPoint2D b, MapRect2D rect) {
		if (rect.IsEmpty) return false;
		float dx = b.X - a.X;
		float dy = b.Y - a.Y;
		float t0 = 0f;
		float t1 = 1f;

		return ClipSlab(-dx, a.X - rect.MinX, ref t0, ref t1)
			&& ClipSlab(dx, rect.MaxX - a.X, ref t0, ref t1)
			&& ClipSlab(-dy, a.Y - rect.MinY, ref t0, ref t1)
			&& ClipSlab(dy, rect.MaxY - a.Y, ref t0, ref t1);
	}

	/// <summary>Clamps <paramref name="value"/> to the inclusive range [<paramref name="min"/>, <paramref name="max"/>].</summary>
	internal static float Clamp(float value, float min, float max) {
		if (value < min) return min;
		return value > max ? max : value;
	}

	private static bool ClipSlab(float p, float q, ref float t0, ref float t1) {
		if (Math.Abs(p) < 1e-6f) return q >= 0f;
		float r = q / p;
		if (p < 0f) {
			if (r > t1) return false;
			if (r > t0) t0 = r;
		} else {
			if (r < t0) return false;
			if (r < t1) t1 = r;
		}
		return true;
	}
}
