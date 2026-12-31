// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Renders a <see cref="LocalMapSnapshot"/> into a blueprint-style RGBA32 texture and returns
/// normalised overlay coordinates for room labels and the console's "You Are Here" marker.
/// </summary>
internal static class LocalMapRenderer {
	public static readonly Color BlueprintBg = ScreenTheme.LcdBlack;

	private static readonly Color GridLineColor = new(1f, 1f, 1f, 0.06f);
	private static readonly Color WallColor = new(0.88f, 0.89f, 0.90f, 1f);
	private static readonly Color DoorwayColor = UiTheme.Rgb(246, 93, 24);
	private static readonly Color[] RoomFillShades = {
		UiTheme.Rgb(42, 52, 46), // Muted sage
		UiTheme.Rgb(52, 48, 43), // Muted warm taupe
		UiTheme.Rgb(41, 47, 56), // Muted steel
		UiTheme.Rgb(54, 44, 44)  // Muted umber
	};

	/// <summary>Grid-aligned floor cells and doors rotated into the console's viewing orientation.</summary>
	private sealed class RotatedFloorGeometry {
		public Dictionary<(int x, int z), int> CellToRoomIdx;
		public List<List<(int x, int z)>> RotatedCells;
		public HashSet<(int x, int z, int dir)> RotatedDoors;
		public (int x, int z) ConsoleRot;
		public int MinX;
		public int MaxX;
		public int MinZ;
		public int MaxZ;
	}

	/// <summary>Pixel dimensions and grid origin for rendering the floorplan texture.</summary>
	private struct CanvasMetrics {
		public int TexW;
		public int TexH;
		public int CellPx;
		public int OriginX;
		public int OriginY;
	}

	/// <summary>
	/// Returns the blueprint fill colour for a room given its vanilla palette index (or default shade when <c>&lt; 0</c>).
	/// </summary>
	public static Color ResolveRoomFill(int colorIndex, int fallbackOrdinal = 0) {
		if (colorIndex >= 0) {
			Color raw = TransitPalette.GetColor(colorIndex);
			return Color.Lerp(BlueprintBg, raw, 0.45f);
		}
		int idx = fallbackOrdinal >= 0 ? fallbackOrdinal : 0;
		return RoomFillShades[idx % RoomFillShades.Length];
	}

	/// <summary>
	/// Normalised overlay coordinates produced by <see cref="Render"/>.
	/// </summary>
	public readonly struct RenderResult {
		public readonly List<(string Name, float NormX, float NormY, Color LabelColor)> RoomLabels;
		public readonly Vector2 ConsoleNormPos;

		public RenderResult(List<(string Name, float NormX, float NormY, Color LabelColor)> roomLabels, Vector2 consoleNormPos) {
			RoomLabels = roomLabels;
			ConsoleNormPos = consoleNormPos;
		}
	}

	/// <summary>
	/// Renders all visible rooms from <paramref name="snapshot"/> into <paramref name="target"/>.
	/// </summary>
	public static RenderResult Render(
		Texture2D target,
		LocalMapSnapshot snapshot,
		IReadOnlyList<LocalMapSnapshot.RoomEntry> visibleRooms,
		int rotationQuarterTurns
	) {
		RotatedFloorGeometry geom = CollectRotatedGeometry(snapshot, visibleRooms, rotationQuarterTurns);
		CanvasMetrics metrics = ComputeCanvasMetrics(target.width, target.height, geom);

		Color32[] px = new Color32[metrics.TexW * metrics.TexH];
		PixelDrawing.Fill(px, Color.clear);
		PixelDrawing.DrawGrid(px, metrics.TexW, metrics.TexH, metrics.OriginX, metrics.OriginY, Mathf.Max(16, metrics.CellPx), GridLineColor);

		Color[] resolvedFills = DrawRoomsAndWalls(px, visibleRooms, geom, metrics);
		target.SetPixels32(px);
		target.Apply(false, false);

		var labels = BuildRoomLabels(visibleRooms, geom, metrics, resolvedFills);
		Vector2 consoleNorm = new(
			(metrics.OriginX + (geom.ConsoleRot.x - geom.MinX + 0.5f) * metrics.CellPx) / metrics.TexW,
			(metrics.OriginY + (geom.ConsoleRot.z - geom.MinZ + 0.5f) * metrics.CellPx) / metrics.TexH
		);
		return new RenderResult(labels, consoleNorm);
	}

	private static RotatedFloorGeometry CollectRotatedGeometry(
		LocalMapSnapshot snapshot,
		IReadOnlyList<LocalMapSnapshot.RoomEntry> visibleRooms,
		int rotationQuarterTurns
	) {
		int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
		Dictionary<(int x, int z), int> cellToRoomIdx = new();
		List<List<(int x, int z)>> rotatedCells = new(visibleRooms.Count);

		for (int ri = 0; ri < visibleRooms.Count; ri++) {
			List<(int x, int z)> list = new(visibleRooms[ri].Cells.Count);
			foreach (var c in visibleRooms[ri].Cells) {
				var rc = RotateCell(c.X, c.Z, rotationQuarterTurns);
				list.Add(rc);
				cellToRoomIdx[rc] = ri;
				minX = Mathf.Min(minX, rc.x);
				maxX = Mathf.Max(maxX, rc.x);
				minZ = Mathf.Min(minZ, rc.z);
				maxZ = Mathf.Max(maxZ, rc.z);
			}
			rotatedCells.Add(list);
		}

		var conRot = RotateCell(snapshot.ConsoleCellX, snapshot.ConsoleCellZ, rotationQuarterTurns);
		minX = Mathf.Min(minX, conRot.x);
		maxX = Mathf.Max(maxX, conRot.x);
		minZ = Mathf.Min(minZ, conRot.z);
		maxZ = Mathf.Max(maxZ, conRot.z);

		HashSet<(int x, int z, int dir)> rotatedDoors = new();
		foreach (var (dx, dz, dir) in snapshot.Doors) {
			var rd = RotateCell(dx, dz, rotationQuarterTurns);
			rotatedDoors.Add((rd.x, rd.z, RotateDir(dir, rotationQuarterTurns)));
		}

		return new RotatedFloorGeometry {
			CellToRoomIdx = cellToRoomIdx,
			RotatedCells = rotatedCells,
			RotatedDoors = rotatedDoors,
			ConsoleRot = conRot,
			MinX = minX,
			MaxX = maxX,
			MinZ = minZ,
			MaxZ = maxZ
		};
	}

	private static CanvasMetrics ComputeCanvasMetrics(int texW, int texH, RotatedFloorGeometry geom) {
		int spanX = Mathf.Max(1, geom.MaxX - geom.MinX + 1);
		int spanZ = Mathf.Max(1, geom.MaxZ - geom.MinZ + 1);
		int margin = Mathf.Max(20, Mathf.Min(texW, texH) / 14);
		int cellPx = Mathf.Max(6, Mathf.Min((texW - margin * 2) / spanX, (texH - margin * 2) / spanZ));
		return new CanvasMetrics {
			TexW = texW,
			TexH = texH,
			CellPx = cellPx,
			OriginX = (texW - spanX * cellPx) / 2,
			OriginY = (texH - spanZ * cellPx) / 2
		};
	}

	private static Color[] DrawRoomsAndWalls(
		Color32[] px,
		IReadOnlyList<LocalMapSnapshot.RoomEntry> visibleRooms,
		RotatedFloorGeometry geom,
		CanvasMetrics m
	) {
		int wallT = Mathf.Clamp(m.CellPx / 7, 2, 5);
		Color[] resolvedFills = new Color[geom.RotatedCells.Count];
		for (int ri = 0; ri < geom.RotatedCells.Count; ri++) {
			Color fill = ResolveRoomFill(visibleRooms[ri].ColorIndex, ri);
			resolvedFills[ri] = fill;
			foreach (var (cx, cz) in geom.RotatedCells[ri]) {
				DrawRoomCell(px, geom, m, ri, cx, cz, wallT, fill);
			}
		}
		return resolvedFills;
	}

	private static void DrawRoomCell(
		Color32[] px,
		RotatedFloorGeometry geom,
		CanvasMetrics m,
		int ri,
		int cx,
		int cz,
		int wallT,
		Color fill
	) {
		int x0 = m.OriginX + (cx - geom.MinX) * m.CellPx;
		int y0 = m.OriginY + (cz - geom.MinZ) * m.CellPx;
		PixelDrawing.FillRect(px, m.TexW, m.TexH, x0, y0, m.CellPx, m.CellPx, fill);

		DrawEdge(px, m.TexW, m.TexH, geom.CellToRoomIdx, geom.RotatedDoors, ri, cx, cz, 0, 1, 0, x0, y0 + m.CellPx - wallT, m.CellPx, wallT, horizontal: true);
		DrawEdge(px, m.TexW, m.TexH, geom.CellToRoomIdx, geom.RotatedDoors, ri, cx, cz, 1, 0, 1, x0 + m.CellPx - wallT, y0, wallT, m.CellPx, horizontal: false);
		DrawEdge(px, m.TexW, m.TexH, geom.CellToRoomIdx, geom.RotatedDoors, ri, cx, cz, 0, -1, 2, x0, y0, m.CellPx, wallT, horizontal: true);
		DrawEdge(px, m.TexW, m.TexH, geom.CellToRoomIdx, geom.RotatedDoors, ri, cx, cz, -1, 0, 3, x0, y0, wallT, m.CellPx, horizontal: false);
	}

	private static List<(string Name, float NormX, float NormY, Color LabelColor)> BuildRoomLabels(
		IReadOnlyList<LocalMapSnapshot.RoomEntry> visibleRooms,
		RotatedFloorGeometry geom,
		CanvasMetrics m,
		Color[] resolvedFills
	) {
		List<(string Name, float NormX, float NormY, Color LabelColor)> labels = new(geom.RotatedCells.Count);
		for (int ri = 0; ri < geom.RotatedCells.Count; ri++) {
			var cells = geom.RotatedCells[ri];
			if (cells.Count == 0) continue;
			float sumX = 0f, sumZ = 0f;
			foreach (var (cx, cz) in cells) {
				sumX += cx - geom.MinX + 0.5f;
				sumZ += cz - geom.MinZ + 0.5f;
			}
			float normX = (m.OriginX + (sumX / cells.Count) * m.CellPx) / m.TexW;
			float normY = (m.OriginY + (sumZ / cells.Count) * m.CellPx) / m.TexH;
			Color labelColor = ScreenTheme.GetContrastTextColor(resolvedFills[ri]);
			labels.Add((visibleRooms[ri].Name, normX, normY, labelColor));
		}
		return labels;
	}

	private static (int x, int z) RotateCell(int x, int z, int quarterTurns) => (quarterTurns & 3) switch {
		1 => (-z, x),
		2 => (-x, -z),
		3 => (z, -x),
		_ => (x, z)
	};

	// Matches RotateCell: 1 quarter turn maps +Z(0)->-X(3), +X(1)->+Z(0), -Z(2)->+X(1), -X(3)->-Z(2).
	private static int RotateDir(int dir, int quarterTurns) => (dir - (quarterTurns & 3) + 4) & 3;

	private static void DrawEdge(
		Color32[] px, int w, int h,
		Dictionary<(int x, int z), int> cellToRoom,
		HashSet<(int x, int z, int dir)> doors,
		int roomIdx, int cx, int cz, int dx, int dz, int dir,
		int rx, int ry, int rw, int rh,
		bool horizontal
	) {
		bool sameRoom = cellToRoom.TryGetValue((cx + dx, cz + dz), out int neighbour) && neighbour == roomIdx;
		if (sameRoom) return;

		PixelDrawing.FillRect(px, w, h, rx, ry, rw, rh, WallColor);

		// Only paint a doorway marker where a real Door structure exists on that wall face.
		if (!doors.Contains((cx, cz, dir))) return;

		if (horizontal && rw >= 9) {
			int gap = rw / 3;
			PixelDrawing.FillRect(px, w, h, rx + gap, ry, rw - gap * 2, rh, DoorwayColor);
		} else if (!horizontal && rh >= 9) {
			int gap = rh / 3;
			PixelDrawing.FillRect(px, w, h, rx, ry + gap, rw, rh - gap * 2, DoorwayColor);
		}
	}
}
