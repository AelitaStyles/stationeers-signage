// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Resolves slightly lifted transit line colours tuned for dark console LCD readability
/// without washing out hues or diverging from vanilla paint swatches.
/// </summary>
internal static class TransitMapColors {
	/// <summary>Returns the transit display colour for <paramref name="colorIndex"/> with a gentle lift on darker swatches.</summary>
	internal static Color GetLineColor(int colorIndex) {
		Color c = TransitPalette.GetColor(colorIndex);
		Color.RGBToHSV(c, out float h, out float s, out float v);
		float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
		float boostedV = Mathf.Clamp01(v + (1f - v) * 0.16f);
		Color lifted = Color.HSVToRGB(h, s, boostedV);
		if (lum < 0.32f) {
			lifted = Color.Lerp(lifted, Color.white, (0.32f - lum) * 0.30f);
		}
		lifted.a = 1f;
		return lifted;
	}

	/// <summary>Returns the subtle lighter rim colour used around legend line dots.</summary>
	internal static Color GetDotBorderColor(Color lineColor) => Color.Lerp(lineColor, Color.white, 0.40f);
}

/// <summary>
/// Renders a London Underground-style octilinear transit map into an RGBA32 texture,
/// with parallel lane offsets on shared corridors and interchange station roundels.
/// </summary>
internal static class TransitMapRenderer {
	public static readonly Color MapBg = ScreenTheme.LcdBlack;
	private static readonly Color NodeCasingColor = new(0.06f, 0.06f, 0.07f, 1f);

	private static readonly Vector2Int[] OctilinearDirs = {
		new(1, 0), new(1, 1), new(0, 1), new(-1, 1),
		new(-1, 0), new(-1, -1), new(0, -1), new(1, -1)
	};

	/// <summary>
	/// Aggregated station node on the schematic (may represent multiple merged platforms).
	/// </summary>
	public sealed class MapNode {
		public string Key { get; set; }
		public string Label { get; set; }
		public List<Vector2> Positions { get; } = new();
		public HashSet<long> RouteIds { get; } = new();
		public int PrimaryColorIndex { get; set; } = TransitPalette.DefaultIndex;
		public int StopCount { get; set; }
	}

	/// <summary>
	/// Ordered station nodes and undirected track edges for one enabled transit line.
	/// </summary>
	public readonly struct ActiveLineChain {
		public readonly TransitMapCircuitboard.LineConfig Config;
		public readonly List<string> NodeKeys;
		public readonly List<(string a, string b)> Edges;
		public readonly bool Looping;

		public ActiveLineChain(
			TransitMapCircuitboard.LineConfig config,
			List<string> nodeKeys,
			List<(string a, string b)> edges,
			bool looping
		) {
			Config = config;
			NodeKeys = nodeKeys;
			Edges = edges ?? new List<(string a, string b)>();
			Looping = looping;
		}
	}

	/// <summary>
	/// Renders a single-line London Underground-style linear platform diagram (vertical on 2x1/1x1,
	/// horizontal car-line strip on 1x2) into <paramref name="target"/> and populates
	/// <paramref name="nodeNormPos"/> for live train dot interpolation.
	/// </summary>
	public static void RenderSingleLine(
		Texture2D target,
		ActiveLineChain chain,
		bool horizontal,
		string currentStationKey,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges,
		Dictionary<string, Vector2> nodeNormPos
	) {
		int texW = target.width;
		int texH = target.height;
		Color32[] px = new Color32[texW * texH];

		List<string> ordered = CollectUniqueOrderedKeys(chain.NodeKeys);
		if (ordered.Count == 0) {
			CommitTexture(target, px);
			return;
		}

		Color lineColor = TransitMapColors.GetLineColor(chain.Config.ColorIndex);
		int minDim = Mathf.Min(texW, texH);
		float lineWidth = Mathf.Clamp(minDim * 0.024f, 5f, 12f);
		float baseNodeR = Mathf.Clamp(minDim * 0.026f, 6f, 13f);

		Vector2[] pts = ComputeSingleLinePoints(ordered, horizontal, texW, texH, nodeNormPos);
		if (pts.Length >= 2) {
			PixelDrawing.DrawThickLine(px, texW, texH, pts[0], pts[pts.Length - 1], lineWidth + 3f, NodeCasingColor);
			PixelDrawing.DrawThickLine(px, texW, texH, pts[0], pts[pts.Length - 1], lineWidth, lineColor);
		}

		for (int i = 0; i < ordered.Count; i++) {
			DrawSingleLineStop(px, texW, texH, ordered[i], pts[i], baseNodeR, lineColor, currentStationKey, interchanges);
		}

		CommitTexture(target, px);
	}

	/// <summary>
	/// Renders all active line chains and station roundels into <paramref name="target"/> and
	/// populates <paramref name="nodeNormPos"/> with normalised [0..1] station coordinates.
	/// Returns the drawn corridor line radius in texture pixels for label clearance calculation.
	/// </summary>
	public static float Render(
		Texture2D target,
		Dictionary<string, MapNode> nodes,
		IReadOnlyList<ActiveLineChain> activeChains,
		string currentStationKey,
		Vector2 legendNormSize,
		Dictionary<string, Vector2> nodeNormPos
	) {
		int texW = target.width;
		int texH = target.height;

		Dictionary<string, Vector2> worldCenters = ComputeWorldCenters(nodes);
		Dictionary<string, Vector2Int> gridPos = ComputeSchematicGrid(nodes, activeChains, worldCenters);
		Color32[] px = new Color32[texW * texH];

		Dictionary<string, Vector2> pixelPos = MapGridToPixels(gridPos, activeChains, texW, texH, legendNormSize, nodeNormPos);
		float lineRadius = Mathf.Clamp(Mathf.Min(texW, texH) * 0.013f, 4f, 9.5f);

		DrawAllCorridors(px, texW, texH, activeChains, pixelPos, lineRadius);
		DrawAllRoundels(px, texW, texH, nodes, pixelPos, lineRadius, currentStationKey);
		CommitTexture(target, px);
		return lineRadius;
	}

	/// <summary>
	/// Expands all active track edges into their drawn octilinear pixel segments (including diagonal knees)
	/// so label placement avoids crossing any corridor.
	/// </summary>
	public static List<(MapPoint2D a, MapPoint2D b)> CollectStageSegments(
		IReadOnlyList<ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos,
		float stageW,
		float stageH
	) {
		List<(MapPoint2D a, MapPoint2D b)> segments = new();
		HashSet<(string a, string b)> seen = new();
		for (int c = 0; c < activeChains.Count; c++) {
			AppendChainSegments(activeChains[c].Edges, nodeNormPos, stageW, stageH, seen, segments);
		}
		return segments;
	}

	private static void AppendChainSegments(
		List<(string a, string b)> edges,
		Dictionary<string, Vector2> nodeNormPos,
		float stageW,
		float stageH,
		HashSet<(string a, string b)> seen,
		List<(MapPoint2D a, MapPoint2D b)> segments
	) {
		for (int i = 0; i < edges.Count; i++) {
			var (kA, kB) = edges[i];
			if (kA == kB) continue;
			var normPair = string.CompareOrdinal(kA, kB) < 0 ? (kA, kB) : (kB, kA);
			if (!seen.Add(normPair)) continue;
			if (!nodeNormPos.TryGetValue(kA, out Vector2 nA) || !nodeNormPos.TryGetValue(kB, out Vector2 nB)) continue;
			AppendOctilinearSegment(segments, new MapPoint2D(nA.x * stageW, nA.y * stageH), new MapPoint2D(nB.x * stageW, nB.y * stageH));
		}
	}

	private static void AppendOctilinearSegment(List<(MapPoint2D a, MapPoint2D b)> segments, MapPoint2D a, MapPoint2D b) {
		float dx = b.X - a.X;
		float dy = b.Y - a.Y;
		float adx = Mathf.Abs(dx);
		float ady = Mathf.Abs(dy);
		if (adx < 1f || ady < 1f || Mathf.Abs(adx - ady) < 1f) {
			segments.Add((a, b));
			return;
		}
		float diag = Mathf.Min(adx, ady);
		MapPoint2D knee = new(a.X + Mathf.Sign(dx) * diag, a.Y + Mathf.Sign(dy) * diag);
		segments.Add((a, knee));
		segments.Add((knee, b));
	}

	private static void CommitTexture(Texture2D target, Color32[] px) {
		target.SetPixels32(px);
		target.Apply(false, false);
	}

	private static List<string> CollectUniqueOrderedKeys(List<string> keys) {
		List<string> ordered = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < keys.Count; i++) {
			if (seen.Add(keys[i])) ordered.Add(keys[i]);
		}
		return ordered;
	}

	private static Vector2[] ComputeSingleLinePoints(
		List<string> ordered,
		bool horizontal,
		int texW,
		int texH,
		Dictionary<string, Vector2> nodeNormPos
	) {
		int count = ordered.Count;
		Vector2[] pts = new Vector2[count];
		for (int i = 0; i < count; i++) {
			float t = count == 1 ? 0.5f : (float)i / (count - 1);
			float normX = horizontal ? Mathf.Lerp(0.08f, 0.92f, t) : 0.12f;
			float normY = horizontal ? 0.50f : Mathf.Lerp(0.91f, 0.09f, t);
			nodeNormPos[ordered[i]] = new Vector2(normX, normY);
			pts[i] = new Vector2(normX * (texW - 1), normY * (texH - 1));
		}
		return pts;
	}

	private static void DrawSingleLineStop(
		Color32[] px,
		int texW,
		int texH,
		string key,
		Vector2 p,
		float baseNodeR,
		Color lineColor,
		string currentStationKey,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges
	) {
		bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && key == currentStationKey;
		bool isInterchange = interchanges != null && interchanges.TryGetValue(key, out var others) && others.Count > 0;
		float r = ResolveStopRadius(baseNodeR, isCurrent, isInterchange);

		PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r + 2.2f, NodeCasingColor);
		PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r, Color.white);
		if (isCurrent) {
			PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r * 0.62f, lineColor);
			PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r * 0.28f, Color.white);
		} else if (isInterchange) {
			PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r * 0.52f, NodeCasingColor);
		} else {
			PixelDrawing.DrawDisc(px, texW, texH, p.x, p.y, r * 0.45f, lineColor);
		}
	}

	private static float ResolveStopRadius(float baseNodeR, bool isCurrent, bool isInterchange) {
		if (isCurrent) return baseNodeR * 1.25f;
		return isInterchange ? baseNodeR * 1.12f : baseNodeR;
	}

	private static Dictionary<string, Vector2> ComputeWorldCenters(Dictionary<string, MapNode> nodes) {
		Dictionary<string, Vector2> worldCenters = new(nodes.Count);
		foreach (var kv in nodes) {
			Vector2 avg = Vector2.zero;
			foreach (Vector2 p in kv.Value.Positions) avg += p;
			avg /= Mathf.Max(1, kv.Value.Positions.Count);
			worldCenters[kv.Key] = avg;
		}
		return worldCenters;
	}

	private static Dictionary<string, Vector2> MapGridToPixels(
		Dictionary<string, Vector2Int> gridPos,
		IReadOnlyList<ActiveLineChain> activeChains,
		int texW,
		int texH,
		Vector2 legendNormSize,
		Dictionary<string, Vector2> nodeNormPos
	) {
		Dictionary<string, (int x, int y)> pureGrid = new(gridPos.Count, StringComparer.Ordinal);
		foreach (var kv in gridPos) {
			pureGrid[kv.Key] = (kv.Value.x, kv.Value.y);
		}
		List<(string a, string b)> uniqueEdges = CollectUniqueEdges(activeChains);
		bool hasLegend = activeChains.Count > 0 && legendNormSize.x > 0f && legendNormSize.y > 0f;
		Dictionary<string, MapPoint2D> fitted = TransitMapViewportFitter.Fit(
			pureGrid, uniqueEdges, texW, texH, hasLegend, legendNormSize.x, legendNormSize.y);

		Dictionary<string, Vector2> pixelPos = new(fitted.Count);
		foreach (var kv in fitted) {
			Vector2 pt = new(kv.Value.X, kv.Value.Y);
			pixelPos[kv.Key] = pt;
			nodeNormPos[kv.Key] = new Vector2(pt.x / texW, pt.y / texH);
		}
		return pixelPos;
	}

	private static List<(string a, string b)> CollectUniqueEdges(IReadOnlyList<ActiveLineChain> activeChains) {
		List<(string a, string b)> edges = new();
		for (int c = 0; c < activeChains.Count; c++) {
			edges.AddRange(activeChains[c].Edges);
		}
		return edges;
	}

	private static void DrawAllCorridors(
		Color32[] px,
		int texW,
		int texH,
		IReadOnlyList<ActiveLineChain> activeChains,
		Dictionary<string, Vector2> pixelPos,
		float lineRadius
	) {
		Dictionary<(string a, string b), int> corridorCount = new();
		foreach (ActiveLineChain chain in activeChains) {
			DrawChainCorridors(px, texW, texH, chain, pixelPos, corridorCount, lineRadius);
		}
	}

	private static void DrawChainCorridors(
		Color32[] px,
		int texW,
		int texH,
		ActiveLineChain chain,
		Dictionary<string, Vector2> pixelPos,
		Dictionary<(string a, string b), int> corridorCount,
		float lineRadius
	) {
		Color lineCol = TransitMapColors.GetLineColor(chain.Config.ColorIndex);
		for (int i = 0; i < chain.Edges.Count; i++) {
			var (kA, kB) = chain.Edges[i];
			if (kA == kB || !pixelPos.TryGetValue(kA, out Vector2 a) || !pixelPos.TryGetValue(kB, out Vector2 b)) continue;
			var pair = string.CompareOrdinal(kA, kB) < 0 ? (kA, kB) : (kB, kA);
			corridorCount.TryGetValue(pair, out int lane);
			corridorCount[pair] = lane + 1;

			Vector2 dir = (b - a).normalized;
			float perpX = -dir.y;
			float perpY = dir.x;
			Vector2 perp = new(perpX, perpY);
			float shift = ComputeLaneShift(lane, lineRadius);
			DrawOctilinearSegment(px, texW, texH, a + perp * shift, b + perp * shift, lineRadius, lineCol);
		}
	}

	private static float ComputeLaneShift(int lane, float lineRadius) {
		if (lane == 0) return 0f;
		int sign = (lane % 2 == 1) ? 1 : -1;
		return sign * ((lane + 1) / 2) * (lineRadius * 2.2f);
	}

	private static void DrawAllRoundels(
		Color32[] px,
		int texW,
		int texH,
		Dictionary<string, MapNode> nodes,
		Dictionary<string, Vector2> pixelPos,
		float lineRadius,
		string currentStationKey
	) {
		float singleR = lineRadius * 1.95f;
		float hubR = lineRadius * 2.30f;
		foreach (var kv in nodes) {
			Vector2 pt = pixelPos[kv.Key];
			int routeCount = kv.Value.RouteIds.Count;
			bool isInterchange = routeCount > 1 || kv.Value.StopCount > 1;
			bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && kv.Key == currentStationKey;
			Color ringColor = TransitMapColors.GetLineColor(kv.Value.PrimaryColorIndex);

			if (isCurrent) {
				DrawCurrentRoundel(px, texW, texH, pt, isInterchange, singleR, hubR, ringColor);
			} else if (isInterchange) {
				DrawInterchangeRoundel(px, texW, texH, pt, hubR, routeCount);
			} else {
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, singleR + 1.5f, NodeCasingColor);
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, singleR, ringColor);
				PixelDrawing.EraseDisc(px, texW, texH, pt.x, pt.y, singleR * 0.56f);
			}
		}
	}

	private static void DrawInterchangeRoundel(Color32[] px, int texW, int texH, Vector2 pt, float hubR, int routeCount) {
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR + 2f, NodeCasingColor);
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR, ScreenTheme.VariantLight);
		PixelDrawing.EraseDisc(px, texW, texH, pt.x, pt.y, hubR * 0.58f);
		if (routeCount >= 3) {
			PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR * 0.28f, ScreenTheme.VariantLight);
		}
	}

	private static void DrawCurrentRoundel(
		Color32[] px,
		int texW,
		int texH,
		Vector2 pt,
		bool isInterchange,
		float singleR,
		float hubR,
		Color ringColor
	) {
		float r = isInterchange ? hubR * 1.14f : singleR * 1.16f;
		Color middleColor = isInterchange ? NodeCasingColor : ringColor;
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, r + 2.0f, NodeCasingColor);
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, r, Color.white);
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, r * 0.62f, middleColor);
		PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, r * 0.28f, Color.white);
	}

	/// <summary>
	/// Places stations on a uniform integer schematic grid by traversing connected transit chains
	/// from the highest-degree hub and quantising each hop to the nearest 45-degree octilinear step.
	/// </summary>
	private static Dictionary<string, Vector2Int> ComputeSchematicGrid(
		Dictionary<string, MapNode> nodes,
		IReadOnlyList<ActiveLineChain> activeChains,
		Dictionary<string, Vector2> worldCenters
	) {
		Dictionary<string, List<string>> adj = BuildAdjacencyMap(nodes, activeChains);
		Dictionary<string, Vector2Int> placed = new(nodes.Count);
		HashSet<Vector2Int> occupied = new();
		int componentOffsetX = 0;

		while (placed.Count < nodes.Count) {
			string root = PickHighestDegreeUnplacedRoot(nodes, adj, placed);
			if (root == null) break;

			PlaceConnectedComponent(root, componentOffsetX, adj, worldCenters, placed, occupied);
			componentOffsetX = occupied.Select(p => p.x).DefaultIfEmpty(componentOffsetX).Max() + 2;
		}

		return placed;
	}

	private static Dictionary<string, List<string>> BuildAdjacencyMap(
		Dictionary<string, MapNode> nodes,
		IReadOnlyList<ActiveLineChain> activeChains
	) {
		Dictionary<string, List<string>> adj = new(nodes.Count);
		foreach (string key in nodes.Keys) adj[key] = new List<string>();

		for (int c = 0; c < activeChains.Count; c++) {
			List<(string a, string b)> edges = activeChains[c].Edges;
			for (int i = 0; i < edges.Count; i++) {
				var (a, b) = edges[i];
				if (a == b || !adj.ContainsKey(a) || !adj.ContainsKey(b)) continue;
				if (!adj[a].Contains(b)) adj[a].Add(b);
				if (!adj[b].Contains(a)) adj[b].Add(a);
			}
		}
		return adj;
	}

	private static string PickHighestDegreeUnplacedRoot(
		Dictionary<string, MapNode> nodes,
		Dictionary<string, List<string>> adj,
		Dictionary<string, Vector2Int> placed
	) {
		string root = null;
		int bestScore = -1;
		foreach (var kv in nodes) {
			if (placed.ContainsKey(kv.Key)) continue;
			int score = kv.Value.RouteIds.Count * 10 + adj[kv.Key].Count;
			if (score > bestScore) {
				bestScore = score;
				root = kv.Key;
			}
		}
		return root;
	}

	private static void PlaceConnectedComponent(
		string root,
		int componentOffsetX,
		Dictionary<string, List<string>> adj,
		Dictionary<string, Vector2> worldCenters,
		Dictionary<string, Vector2Int> placed,
		HashSet<Vector2Int> occupied
	) {
		Vector2Int rootCell = new(componentOffsetX, 0);
		while (occupied.Contains(rootCell)) rootCell.x += 2;
		placed[root] = rootCell;
		occupied.Add(rootCell);

		Queue<string> queue = new();
		queue.Enqueue(root);

		while (queue.Count > 0) {
			string cur = queue.Dequeue();
			ExpandSchematicNeighbours(cur, adj[cur], worldCenters, placed, occupied, queue);
		}
	}

	private static void ExpandSchematicNeighbours(
		string cur,
		List<string> neighbours,
		Dictionary<string, Vector2> worldCenters,
		Dictionary<string, Vector2Int> placed,
		HashSet<Vector2Int> occupied,
		Queue<string> queue
	) {
		Vector2Int curGrid = placed[cur];
		Vector2 curWorld = worldCenters[cur];

		foreach (string next in neighbours) {
			if (placed.ContainsKey(next)) continue;

			int dirIdx = QuantiseOctilinearDir(worldCenters[next] - curWorld);
			Vector2Int target = FindFreeSchematicCell(curGrid, dirIdx, occupied);
			placed[next] = target;
			occupied.Add(target);
			queue.Enqueue(next);
		}
	}

	private static int QuantiseOctilinearDir(Vector2 delta) {
		if (delta.sqrMagnitude < 0.0001f) return 0;
		float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
		if (angle < 0f) angle += 360f;
		return Mathf.RoundToInt(angle / 45f) & 7;
	}

	private static Vector2Int FindFreeSchematicCell(Vector2Int origin, int preferredDirIdx, HashSet<Vector2Int> occupied) {
		if (TryFindDirectionalCell(origin, preferredDirIdx, occupied, out Vector2Int dirCell)) {
			return dirCell;
		}
		if (TryFindRingFallbackCell(origin, occupied, out Vector2Int ringCell)) {
			return ringCell;
		}
		return origin + OctilinearDirs[preferredDirIdx];
	}

	private static bool TryFindDirectionalCell(Vector2Int origin, int preferredDirIdx, HashSet<Vector2Int> occupied, out Vector2Int cell) {
		int[] dirOrder = {
			preferredDirIdx,
			(preferredDirIdx + 1) & 7,
			(preferredDirIdx + 7) & 7,
			(preferredDirIdx + 2) & 7,
			(preferredDirIdx + 6) & 7
		};

		for (int step = 1; step <= 4; step++) {
			for (int i = 0; i < dirOrder.Length; i++) {
				Vector2Int candidate = origin + OctilinearDirs[dirOrder[i]] * step;
				if (!occupied.Contains(candidate)) {
					cell = candidate;
					return true;
				}
			}
		}
		cell = default;
		return false;
	}

	private static bool TryFindRingFallbackCell(Vector2Int origin, HashSet<Vector2Int> occupied, out Vector2Int cell) {
		for (int r = 1; r <= 12; r++) {
			for (int dx = -r; dx <= r; dx++) {
				for (int dy = -r; dy <= r; dy++) {
					Vector2Int candidate = new(origin.x + dx, origin.y + dy);
					if (!occupied.Contains(candidate)) {
						cell = candidate;
						return true;
					}
				}
			}
		}
		cell = default;
		return false;
	}

	private static void DrawOctilinearSegment(Color32[] px, int w, int h, Vector2 a, Vector2 b, float radius, Color color) {
		float dx = b.x - a.x;
		float dy = b.y - a.y;
		float adx = Mathf.Abs(dx);
		float ady = Mathf.Abs(dy);

		if (adx < 1f || ady < 1f || Mathf.Abs(adx - ady) < 1f) {
			PixelDrawing.DrawThickLine(px, w, h, a, b, radius, color);
			return;
		}

		float diag = Mathf.Min(adx, ady);
		Vector2 knee = new(a.x + Mathf.Sign(dx) * diag, a.y + Mathf.Sign(dy) * diag);
		PixelDrawing.DrawThickLine(px, w, h, a, knee, radius, color);
		PixelDrawing.DrawThickLine(px, w, h, knee, b, radius, color);
		PixelDrawing.DrawDisc(px, w, h, knee.x, knee.y, radius, color);
	}
}
