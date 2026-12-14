// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Signs;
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
		int texW = target.width;
		int texH = target.height;

		int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
		Dictionary<(int x, int z), int> cellToRoomIdx = new();
		List<List<(int x, int z)>> rotatedCells = new(visibleRooms.Count);

		for (int ri = 0; ri < visibleRooms.Count; ri++) {
			List<(int x, int z)> list = new(visibleRooms[ri].Cells.Count);
			foreach (var c in visibleRooms[ri].Cells) {
				var rc = RotateCell(c.X, c.Z, rotationQuarterTurns);
				list.Add(rc);
				cellToRoomIdx[rc] = ri;
				if (rc.x < minX) minX = rc.x;
				if (rc.x > maxX) maxX = rc.x;
				if (rc.z < minZ) minZ = rc.z;
				if (rc.z > maxZ) maxZ = rc.z;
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

		Color32[] px = new Color32[texW * texH];
		PixelDrawing.Fill(px, Color.clear);

		int spanX = Mathf.Max(1, maxX - minX + 1);
		int spanZ = Mathf.Max(1, maxZ - minZ + 1);
		int margin = Mathf.Max(20, Mathf.Min(texW, texH) / 14);
		int cellPx = Mathf.Max(6, Mathf.Min((texW - margin * 2) / spanX, (texH - margin * 2) / spanZ));
		int originX = (texW - spanX * cellPx) / 2;
		int originY = (texH - spanZ * cellPx) / 2;

		PixelDrawing.DrawGrid(px, texW, texH, originX, originY, Mathf.Max(16, cellPx), GridLineColor);

		int wallT = Mathf.Clamp(cellPx / 7, 2, 5);
		Color[] resolvedFills = new Color[rotatedCells.Count];
		for (int ri = 0; ri < rotatedCells.Count; ri++) {
			Color fill = ResolveRoomFill(visibleRooms[ri].ColorIndex, ri);
			resolvedFills[ri] = fill;
			foreach (var (cx, cz) in rotatedCells[ri]) {
				int x0 = originX + (cx - minX) * cellPx;
				int y0 = originY + (cz - minZ) * cellPx;
				PixelDrawing.FillRect(px, texW, texH, x0, y0, cellPx, cellPx, fill);

				DrawEdge(px, texW, texH, cellToRoomIdx, rotatedDoors, ri, cx, cz, 0, 1, 0, x0, y0 + cellPx - wallT, cellPx, wallT, horizontal: true);
				DrawEdge(px, texW, texH, cellToRoomIdx, rotatedDoors, ri, cx, cz, 1, 0, 1, x0 + cellPx - wallT, y0, wallT, cellPx, horizontal: false);
				DrawEdge(px, texW, texH, cellToRoomIdx, rotatedDoors, ri, cx, cz, 0, -1, 2, x0, y0, cellPx, wallT, horizontal: true);
				DrawEdge(px, texW, texH, cellToRoomIdx, rotatedDoors, ri, cx, cz, -1, 0, 3, x0, y0, wallT, cellPx, horizontal: false);
			}
		}

		target.SetPixels32(px);
		target.Apply(false, false);

		List<(string Name, float NormX, float NormY, Color LabelColor)> labels = new(rotatedCells.Count);
		for (int ri = 0; ri < rotatedCells.Count; ri++) {
			var cells = rotatedCells[ri];
			if (cells.Count == 0) continue;
			float sumX = 0f, sumZ = 0f;
			foreach (var (cx, cz) in cells) {
				sumX += cx - minX + 0.5f;
				sumZ += cz - minZ + 0.5f;
			}
			float normX = (originX + (sumX / cells.Count) * cellPx) / texW;
			float normY = (originY + (sumZ / cells.Count) * cellPx) / texH;
			Color labelColor = ScreenTheme.GetContrastTextColor(resolvedFills[ri]);
			labels.Add((visibleRooms[ri].Name, normX, normY, labelColor));
		}

		Vector2 consoleNorm = new(
			(originX + (conRot.x - minX + 0.5f) * cellPx) / texW,
			(originY + (conRot.z - minZ + 0.5f) * cellPx) / texH
		);
		return new RenderResult(labels, consoleNorm);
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
