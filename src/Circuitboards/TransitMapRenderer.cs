// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Signs;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Renders a London Underground-style octilinear transit map into an RGBA32 texture,
/// with parallel lane offsets on shared corridors and interchange station roundels.
/// </summary>
internal static class TransitMapRenderer {
	public static readonly Color MapBg = ScreenTheme.LcdBlack;
	private static readonly Color GridLineColor = new(1f, 1f, 1f, 0.06f);
	private static readonly Color NodeCasingColor = new(0.06f, 0.06f, 0.07f, 1f);

	/// <summary>
	/// Aggregated station node on the schematic (may represent multiple merged platforms).
	/// </summary>
	public sealed class MapNode {
		public string Key;
		public string Label;
		public readonly List<Vector2> Positions = new();
		public readonly HashSet<long> RouteIds = new();
		public int PrimaryColorIndex = TransitPalette.DefaultIndex;
		public int StopCount;
	}

	/// <summary>
	/// Ordered sequence of station node keys for one enabled transit line.
	/// </summary>
	public readonly struct ActiveLineChain {
		public readonly TransitMapCircuitboard.LineConfig Config;
		public readonly List<string> NodeKeys;
		public readonly bool Looping;

		public ActiveLineChain(TransitMapCircuitboard.LineConfig config, List<string> nodeKeys, bool looping) {
			Config = config;
			NodeKeys = nodeKeys;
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
		PixelDrawing.Fill(px, Color.clear);
		int gridStep = Mathf.Max(22, Mathf.Min(texW, texH) / 16);
		PixelDrawing.DrawGrid(px, texW, texH, (texW % gridStep) / 2, (texH % gridStep) / 2, gridStep, GridLineColor);

		List<string> ordered = new();
		HashSet<string> seen = new(System.StringComparer.Ordinal);
		for (int i = 0; i < chain.NodeKeys.Count; i++) {
			string k = chain.NodeKeys[i];
			if (seen.Add(k)) {
				ordered.Add(k);
			}
		}

		int count = ordered.Count;
		if (count == 0) {
			target.SetPixels32(px);
			target.Apply(false, false);
			return;
		}

		Color lineColor = TransitPalette.GetColor(chain.Config.ColorIndex);
		int minDim = Mathf.Min(texW, texH);
		float lineWidth = Mathf.Clamp(minDim * 0.024f, 5f, 12f);
		float baseNodeR = Mathf.Clamp(minDim * 0.026f, 6f, 13f);

		Vector2[] pts = new Vector2[count];
		for (int i = 0; i < count; i++) {
			float t = count == 1 ? 0.5f : (float)i / (count - 1);
			float normX = horizontal ? Mathf.Lerp(0.08f, 0.92f, t) : 0.12f;
			float normY = horizontal ? 0.50f : Mathf.Lerp(0.91f, 0.09f, t);
			nodeNormPos[ordered[i]] = new Vector2(normX, normY);
			pts[i] = new Vector2(normX * (texW - 1), normY * (texH - 1));
		}

		if (count >= 2) {
			PixelDrawing.DrawThickLine(px, texW, texH, pts[0], pts[count - 1], lineWidth + 3f, NodeCasingColor);
			PixelDrawing.DrawThickLine(px, texW, texH, pts[0], pts[count - 1], lineWidth, lineColor);
		}

		for (int i = 0; i < count; i++) {
			string key = ordered[i];
			Vector2 p = pts[i];
			bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && key == currentStationKey;
			bool isInterchange = interchanges != null && interchanges.TryGetValue(key, out var others) && others.Count > 0;
			float r = isCurrent ? baseNodeR * 1.25f : (isInterchange ? baseNodeR * 1.12f : baseNodeR);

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

		target.SetPixels32(px);
		target.Apply(false, false);
	}

	/// <summary>
	/// Renders all active line chains and station roundels into <paramref name="target"/> and
	/// populates <paramref name="nodeNormPos"/> with normalised [0..1] station coordinates.
	/// </summary>
	public static void Render(
		Texture2D target,
		Dictionary<string, MapNode> nodes,
		IReadOnlyList<ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos
	) {
		int texW = target.width;
		int texH = target.height;

		Dictionary<string, Vector2> worldCenters = new(nodes.Count);
		foreach (var kv in nodes) {
			Vector2 avg = Vector2.zero;
			foreach (Vector2 p in kv.Value.Positions) avg += p;
			avg /= Mathf.Max(1, kv.Value.Positions.Count);
			worldCenters[kv.Key] = avg;
		}

		// Compute Harry Beck-style schematic integer grid coordinates: preserves approximate
		// compass orientation (8 octilinear directions) while normalising hop distances for legibility.
		Dictionary<string, Vector2Int> gridPos = ComputeSchematicGrid(nodes, activeChains, worldCenters);

		float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
		foreach (var kv in gridPos) {
			if (kv.Value.x < minX) minX = kv.Value.x;
			if (kv.Value.x > maxX) maxX = kv.Value.x;
			if (kv.Value.y < minY) minY = kv.Value.y;
			if (kv.Value.y > maxY) maxY = kv.Value.y;
		}

		Color32[] px = new Color32[texW * texH];
		PixelDrawing.Fill(px, Color.clear);
		int gridStep = Mathf.Max(22, Mathf.Min(texW, texH) / 16);
		PixelDrawing.DrawGrid(px, texW, texH, (texW % gridStep) / 2, (texH % gridStep) / 2, gridStep, GridLineColor);

		float padX = texW * 0.16f;
		float padBottom = texH * 0.16f;
		float padTop = activeChains.Count > 0 ? texH * 0.25f : texH * 0.16f;
		float availW = Mathf.Max(16f, texW - padX * 2f);
		float availH = Mathf.Max(16f, texH - padBottom - padTop);
		float spanX = Mathf.Max(1f, maxX - minX);
		float spanY = Mathf.Max(1f, maxY - minY);
		float maxStepPx = Mathf.Min(availW, availH) * 0.48f;
		float scale = Mathf.Min(Mathf.Min(availW / spanX, availH / spanY), maxStepPx);
		float usedW = (maxX - minX) * scale;
		float usedH = (maxY - minY) * scale;
		float offsetX = padX + (availW - usedW) * 0.5f;
		float offsetY = padBottom + (availH - usedH) * 0.5f;

		Dictionary<string, Vector2> pixelPos = new(nodes.Count);
		foreach (var kv in gridPos) {
			Vector2 pt = nodes.Count == 1
				? new Vector2(texW * 0.5f, padBottom + availH * 0.5f)
				: new Vector2(offsetX + (kv.Value.x - minX) * scale, offsetY + (kv.Value.y - minY) * scale);
			pixelPos[kv.Key] = pt;
			nodeNormPos[kv.Key] = new Vector2(pt.x / texW, pt.y / texH);
		}

		float lineRadius = Mathf.Clamp(Mathf.Min(texW, texH) * 0.013f, 4f, 9.5f);

		// Draw octilinear (0/45/90 deg) transit lines with parallel lane offsets on shared corridors.
		Dictionary<(string a, string b), int> corridorCount = new();
		foreach (var chain in activeChains) {
			Color lineCol = TransitPalette.GetColor(chain.Config.ColorIndex);
			int segCount = chain.Looping ? chain.NodeKeys.Count : chain.NodeKeys.Count - 1;
			for (int i = 0; i < segCount; i++) {
				string kA = chain.NodeKeys[i];
				string kB = chain.NodeKeys[(i + 1) % chain.NodeKeys.Count];
				var pair = string.CompareOrdinal(kA, kB) < 0 ? (kA, kB) : (kB, kA);
				corridorCount.TryGetValue(pair, out int lane);
				corridorCount[pair] = lane + 1;

				Vector2 a = pixelPos[kA];
				Vector2 b = pixelPos[kB];
				Vector2 dir = (b - a).normalized;
				Vector2 perp = new(-dir.y, dir.x);
				float shift = lane == 0 ? 0f : ((lane % 2 == 1 ? 1 : -1) * ((lane + 1) / 2) * (lineRadius * 2.2f));
				DrawOctilinearSegment(px, texW, texH, a + perp * shift, b + perp * shift, lineRadius, lineCol);
			}
		}

		// Draw hollow station roundels on top of lines:
		// - Single-line stations: line-coloured ring with dark hollow centre
		// - 2-line interchanges: larger white ring with dark hollow centre
		// - 3+ line major hubs: white ring with dark hollow centre and crisp white centre pip
		float singleR = lineRadius * 1.95f;
		float hubR = lineRadius * 2.30f;
		foreach (var kv in nodes) {
			Vector2 pt = pixelPos[kv.Key];
			int routeCount = kv.Value.RouteIds.Count;
			bool isInterchange = routeCount > 1 || kv.Value.StopCount > 1;
			if (isInterchange) {
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR + 2f, NodeCasingColor);
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR, ScreenTheme.VariantLight);
				PixelDrawing.EraseDisc(px, texW, texH, pt.x, pt.y, hubR * 0.58f);
				if (routeCount >= 3) {
					PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, hubR * 0.28f, ScreenTheme.VariantLight);
				}
			} else {
				Color ringColor = TransitPalette.GetColor(kv.Value.PrimaryColorIndex);
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, singleR + 1.5f, NodeCasingColor);
				PixelDrawing.DrawDisc(px, texW, texH, pt.x, pt.y, singleR, ringColor);
				PixelDrawing.EraseDisc(px, texW, texH, pt.x, pt.y, singleR * 0.56f);
			}
		}

		target.SetPixels32(px);
		target.Apply(false, false);
	}

	private static readonly Vector2Int[] OctilinearDirs = {
		new(1, 0), new(1, 1), new(0, 1), new(-1, 1),
		new(-1, 0), new(-1, -1), new(0, -1), new(1, -1)
	};

	/// <summary>
	/// Places stations on a uniform integer schematic grid by traversing connected transit chains
	/// from the highest-degree hub and quantising each hop to the nearest 45-degree octilinear step.
	/// </summary>
	private static Dictionary<string, Vector2Int> ComputeSchematicGrid(
		Dictionary<string, MapNode> nodes,
		IReadOnlyList<ActiveLineChain> activeChains,
		Dictionary<string, Vector2> worldCenters
	) {
		Dictionary<string, List<string>> adj = new(nodes.Count);
		foreach (string key in nodes.Keys) adj[key] = new List<string>();

		foreach (var chain in activeChains) {
			int segCount = chain.Looping ? chain.NodeKeys.Count : chain.NodeKeys.Count - 1;
			for (int i = 0; i < segCount; i++) {
				string a = chain.NodeKeys[i];
				string b = chain.NodeKeys[(i + 1) % chain.NodeKeys.Count];
				if (a == b) continue;
				if (!adj[a].Contains(b)) adj[a].Add(b);
				if (!adj[b].Contains(a)) adj[b].Add(a);
			}
		}

		Dictionary<string, Vector2Int> placed = new(nodes.Count);
		HashSet<Vector2Int> occupied = new();
		int componentOffsetX = 0;

		while (placed.Count < nodes.Count) {
			// Pick highest-degree unplaced hub as the anchor for this connected component.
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
			if (root == null) break;

			Vector2Int rootCell = new(componentOffsetX, 0);
			while (occupied.Contains(rootCell)) rootCell.x += 2;
			placed[root] = rootCell;
			occupied.Add(rootCell);

			Queue<string> queue = new();
			queue.Enqueue(root);

			while (queue.Count > 0) {
				string cur = queue.Dequeue();
				Vector2Int curGrid = placed[cur];
				Vector2 curWorld = worldCenters[cur];

				foreach (string next in adj[cur]) {
					if (placed.ContainsKey(next)) continue;

					Vector2 delta = worldCenters[next] - curWorld;
					int dirIdx = QuantiseOctilinearDir(delta);
					Vector2Int target = FindFreeSchematicCell(curGrid, dirIdx, occupied);
					placed[next] = target;
					occupied.Add(target);
					queue.Enqueue(next);
				}
			}

			int maxPlacedX = componentOffsetX;
			foreach (Vector2Int p in occupied) {
				if (p.x > maxPlacedX) maxPlacedX = p.x;
			}
			componentOffsetX = maxPlacedX + 2;
		}

		return placed;
	}

	private static int QuantiseOctilinearDir(Vector2 delta) {
		if (delta.sqrMagnitude < 0.0001f) return 0;
		float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
		if (angle < 0f) angle += 360f;
		return Mathf.RoundToInt(angle / 45f) & 7;
	}

	private static Vector2Int FindFreeSchematicCell(Vector2Int origin, int preferredDirIdx, HashSet<Vector2Int> occupied) {
		// Try exact preferred direction first, then +/-45 deg, then step out along preferred direction.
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
					return candidate;
				}
			}
		}

		for (int r = 1; r <= 12; r++) {
			for (int dx = -r; dx <= r; dx++) {
				for (int dy = -r; dy <= r; dy++) {
					Vector2Int candidate = new(origin.x + dx, origin.y + dy);
					if (!occupied.Contains(candidate)) return candidate;
				}
			}
		}
		return origin + OctilinearDirs[preferredDirIdx];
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
