// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Signage.Signs;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Serialisable floor-plan snapshot of connected rooms on a single Y level.
/// Populated only on explicit user refresh from the Local Map Console config screen.
/// </summary>
public sealed class LocalMapSnapshot {
	public int ConsoleCellX { get; set; }
	public int ConsoleCellZ { get; set; }
	public List<RoomEntry> Rooms { get; } = new();
	/// <summary>
	/// Real door edges detected on this floor, encoded as cell coordinates plus cardinal direction
	/// (<c>0 = +Z (North)</c>, <c>1 = +X (East)</c>, <c>2 = -Z (South)</c>, <c>3 = -X (West)</c>).
	/// </summary>
	public HashSet<(int X, int Z, int Dir)> Doors { get; } = new();

	/// <summary>
	/// Scanned room region with its display name, visibility, palette shade, and occupied grid cells.
	/// </summary>
	public sealed class RoomEntry {
		public long RoomId { get; set; }
		public string Name { get; set; } = string.Empty;
		public bool Hidden { get; set; }
		/// <summary>Vanilla <c>ColorType</c> palette index (0-11), or <c>-1</c> for the default blueprint shade.</summary>
		public int ColorIndex { get; set; } = -1;
		public List<(int X, int Z)> Cells { get; } = new();
	}

	/// <summary>
	/// Serialises the floor-plan snapshot into a compact string for save data and network sync.
	/// </summary>
	public string Serialize() {
		StringBuilder sb = new();
		sb.Append(ConsoleCellX).Append(',').Append(ConsoleCellZ);
		for (int i = 0; i < Rooms.Count; i++) {
			AppendRoomSection(sb, Rooms[i]);
		}
		if (Doors.Count > 0) {
			AppendDoorsSection(sb, Doors);
		}
		return sb.ToString();
	}

	/// <summary>
	/// Restores a floor-plan snapshot from a string created by <see cref="Serialize"/>.
	/// </summary>
	public static LocalMapSnapshot Deserialize(string raw) {
		LocalMapSnapshot snap = new();
		if (string.IsNullOrEmpty(raw)) return snap;

		string[] sections = raw.Split(';');
		if (sections.Length == 0) return snap;

		ParseOrigin(sections[0], snap);
		int totalCells = 0;
		for (int i = 1; i < sections.Length; i++) {
			string section = sections[i];
			if (string.IsNullOrEmpty(section)) continue;
			if (section.StartsWith("D:", StringComparison.Ordinal)) {
				ParseDoorsSection(section.Substring(2), snap.Doors);
				continue;
			}
			if (snap.Rooms.Count < LocalMapScanner.MaxRooms) {
				TryParseRoomSection(section, snap.Rooms, ref totalCells);
			}
		}
		return snap;
	}

	private static void AppendRoomSection(StringBuilder sb, RoomEntry r) {
		sb.Append(';');
		sb.Append(r.RoomId).Append(':')
			.Append(r.Hidden ? '1' : '0').Append(':')
			.Append(r.ColorIndex).Append(':')
			.Append(PayloadEncoding.Encode(r.Name)).Append(':');
		for (int c = 0; c < r.Cells.Count; c++) {
			if (c > 0) sb.Append(',');
			sb.Append(r.Cells[c].X).Append('/').Append(r.Cells[c].Z);
		}
	}

	private static void AppendDoorsSection(StringBuilder sb, HashSet<(int X, int Z, int Dir)> doors) {
		sb.Append(";D:");
		bool first = true;
		foreach (var (x, z, dir) in doors) {
			if (!first) sb.Append(',');
			first = false;
			sb.Append(x).Append('/').Append(z).Append('/').Append(dir);
		}
	}

	private const int MaxDoors = 2048;
	private const int MaxRoomNameLength = 64;

	private static void ParseOrigin(string section, LocalMapSnapshot snap) {
		string[] origin = section.Split(',');
		if (origin.Length != 2) return;
		if (int.TryParse(origin[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ox)) snap.ConsoleCellX = ox;
		if (int.TryParse(origin[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int oz)) snap.ConsoleCellZ = oz;
	}

	private static void ParseDoorsSection(string payload, HashSet<(int X, int Z, int Dir)> doors) {
		if (string.IsNullOrEmpty(payload)) return;
		foreach (string tok in payload.Split(',')) {
			if (doors.Count >= MaxDoors) break;
			string[] dParts = tok.Split('/');
			if (dParts.Length == 3
				&& int.TryParse(dParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dx)
				&& int.TryParse(dParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dz)
				&& int.TryParse(dParts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dir)) {
				doors.Add((dx, dz, dir & 3));
			}
		}
	}

	private static void TryParseRoomSection(string section, List<RoomEntry> rooms, ref int totalCells) {
		string[] parts = section.Split(':');
		if (parts.Length < 5 || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long roomId)) return;

		if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int colorIndex) || (colorIndex >= 0 && !TransitPalette.IsValid(colorIndex))) {
			colorIndex = -1;
		}

		string decodedName = PayloadEncoding.Decode(parts[3], $"Room {roomId}");
		RoomEntry entry = new() {
			RoomId = roomId,
			Hidden = parts[1] == "1",
			ColorIndex = colorIndex,
			Name = decodedName.Length > MaxRoomNameLength ? decodedName.Substring(0, MaxRoomNameLength) : decodedName
		};

		ParseRoomCells(parts[4], entry.Cells, ref totalCells);
		if (entry.Cells.Count > 0) {
			rooms.Add(entry);
		}
	}

	private static void ParseRoomCells(string rawCells, List<(int X, int Z)> cells, ref int totalCells) {
		if (string.IsNullOrEmpty(rawCells)) return;
		foreach (string tok in rawCells.Split(',')) {
			if (totalCells >= LocalMapScanner.MaxTotalCells) break;
			int slash = tok.IndexOf('/');
			if (slash <= 0) continue;
			if (int.TryParse(tok.Substring(0, slash), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cx)
				&& int.TryParse(tok.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cz)) {
				cells.Add((cx, cz));
				totalCells++;
			}
		}
	}
}

/// <summary>
/// Scans Stationeers' <see cref="RoomController.World"/> on demand for connected rooms
/// on the Console's current Y level (up to 64 BigGrids / 128 m radius).
/// </summary>
public static class LocalMapScanner {
	private const int MaxRadiusCells = 64; // 128 m radius
	internal const int MaxRooms = 64;
	internal const int MaxTotalCells = 1200;
	private const int BigGridStep = 20; // Grid3 stores decimetres; 1 BigGrid = 2.0 m = 20 units

	// Direction indices: 0 = +Z (North), 1 = +X (East), 2 = -Z (South), 3 = -X (West)
	private static readonly (int dx, int dz, int dir)[] CardinalOffsets = {
		(0, 1, 0),
		(1, 0, 1),
		(0, -1, 2),
		(-1, 0, 3)
	};

	/// <summary>Intermediate cell-to-room lookup collected during a single-level floor scan.</summary>
	private sealed class LevelScanData {
		public Dictionary<(int x, int z), Room> CellToRoom;
		public Dictionary<Room, List<(int x, int z)>> RoomCells;
		public Room Seed;
		public int MatchedY;
	}

	/// <summary>
	/// Scans connected rooms on the console's Y level, preserving custom room names and visibility flags
	/// from <paramref name="previousSnapshot"/> when provided.
	/// </summary>
	public static LocalMapSnapshot ScanFloor(Vector3 consoleWorldPos, LocalMapSnapshot previousSnapshot = null) {
		LocalMapSnapshot result = new() { ConsoleCellX = 0, ConsoleCellZ = 0 };

		RoomController world = RoomController.World;
		if (world?.Rooms == null || world.Rooms.Count == 0) {
			return result;
		}

		// Snap consoleWorldPos using Stationeers' own Grid3 lattice (20 units = 2.0 m BigGrid)
		// so cell indices and Y-level matching never suffer from float rounding or even/odd parity bugs.
		Grid3 origin = new WorldGrid(consoleWorldPos).Value;
		LevelScanData level = FindSeedLevel(world.Rooms, origin);
		if (level == null) {
			return result;
		}

		Dictionary<long, (string name, bool hidden, int colorIndex)> prevMeta = CapturePreviousMetadata(previousSnapshot);
		TraverseConnectedRooms(level, origin, prevMeta, result);
		return result;
	}

	private static Dictionary<long, (string name, bool hidden, int colorIndex)> CapturePreviousMetadata(LocalMapSnapshot previousSnapshot) {
		Dictionary<long, (string name, bool hidden, int colorIndex)> prevMeta = new();
		if (previousSnapshot == null) return prevMeta;
		foreach (LocalMapSnapshot.RoomEntry r in previousSnapshot.Rooms) {
			prevMeta[r.RoomId] = (r.Name, r.Hidden, r.ColorIndex);
		}
		return prevMeta;
	}

	private static LevelScanData FindSeedLevel(List<Room> rooms, Grid3 origin) {
		// Try the console's exact Y level first; fall back to +/-1 BigGrid for tall/edge-mounted consoles.
		int[] candidateLevels = { origin.y, origin.y + BigGridStep, origin.y - BigGridStep };
		foreach (int targetY in candidateLevels) {
			CollectLevelRooms(rooms, origin, targetY, out var cellMap, out var roomCells);
			if (roomCells.Count == 0) continue;

			Room seed = FindNearestSeed(cellMap);
			if (seed != null) {
				return new LevelScanData {
					CellToRoom = cellMap,
					RoomCells = roomCells,
					Seed = seed,
					MatchedY = targetY
				};
			}
		}
		return null;
	}

	private static void CollectLevelRooms(
		List<Room> rooms,
		Grid3 origin,
		int targetY,
		out Dictionary<(int x, int z), Room> cellMap,
		out Dictionary<Room, List<(int x, int z)>> roomCells
	) {
		cellMap = new Dictionary<(int x, int z), Room>();
		roomCells = new Dictionary<Room, List<(int x, int z)>>();

		foreach (Room room in rooms) {
			if (room?.Grids == null || room.Grids.Count == 0) continue;
			List<(int x, int z)> cells = CollectRoomCellsAtY(room, origin, targetY, cellMap);
			if (cells != null && cells.Count > 0) {
				roomCells[room] = cells;
			}
		}
	}

	private static List<(int x, int z)> CollectRoomCellsAtY(
		Room room,
		Grid3 origin,
		int targetY,
		Dictionary<(int x, int z), Room> cellMap
	) {
		List<(int x, int z)> levelCells = null;
		foreach (Grid3 g in room.Grids.Select(wg => wg.Value)) {
			if (g.y != targetY) continue;

			int gx = (g.x - origin.x) / BigGridStep;
			int gz = (g.z - origin.z) / BigGridStep;
			if (Mathf.Abs(gx) > MaxRadiusCells || Mathf.Abs(gz) > MaxRadiusCells) continue;

			levelCells ??= new List<(int x, int z)>();
			levelCells.Add((gx, gz));
			cellMap[(gx, gz)] = room;
		}
		return levelCells;
	}

	private static Room FindNearestSeed(Dictionary<(int x, int z), Room> cellMap) {
		if (cellMap.TryGetValue((0, 0), out Room exact)) return exact;

		Room best = null;
		int bestDistSq = 10; // up to 3 BigGrids away
		foreach (var kv in cellMap) {
			int dSq = kv.Key.x * kv.Key.x + kv.Key.z * kv.Key.z;
			if (dSq < bestDistSq) {
				bestDistSq = dSq;
				best = kv.Value;
			}
		}
		return best;
	}

	private static void TraverseConnectedRooms(
		LevelScanData level,
		Grid3 origin,
		Dictionary<long, (string name, bool hidden, int colorIndex)> prevMeta,
		LocalMapSnapshot result
	) {
		Queue<Room> queue = new();
		HashSet<Room> visited = new();
		queue.Enqueue(level.Seed);
		visited.Add(level.Seed);

		HashSet<string> usedNames = new(
			prevMeta.Values.Where(m => !string.IsNullOrWhiteSpace(m.name)).Select(m => m.name),
			StringComparer.OrdinalIgnoreCase
		);

		GridController gridWorld = GridController.World;
		int totalCells = 0;
		int roomOrdinal = 1;

		while (queue.Count > 0 && result.Rooms.Count < MaxRooms && totalCells < MaxTotalCells) {
			Room current = queue.Dequeue();
			if (!level.RoomCells.TryGetValue(current, out List<(int x, int z)> cells)) continue;

			LocalMapSnapshot.RoomEntry entry = CreateRoomEntry(current, prevMeta, usedNames, ref roomOrdinal);
			PopulateRoomCellsAndNeighbours(current, cells, level, origin, gridWorld, queue, visited, entry, result.Doors, ref totalCells);
			result.Rooms.Add(entry);
		}
	}

	private static LocalMapSnapshot.RoomEntry CreateRoomEntry(
		Room current,
		Dictionary<long, (string name, bool hidden, int colorIndex)> prevMeta,
		HashSet<string> usedNames,
		ref int roomOrdinal
	) {
		bool hidden = false;
		int colorIndex = -1;
		string name = null;

		if (prevMeta.TryGetValue(current.RoomId, out var meta)) {
			if (!string.IsNullOrWhiteSpace(meta.name)) name = meta.name;
			hidden = meta.hidden;
			colorIndex = meta.colorIndex;
		}

		if (string.IsNullOrWhiteSpace(name)) {
			name = ResolveDefaultRoomName(current, usedNames, ref roomOrdinal);
			usedNames.Add(name);
		}

		return new LocalMapSnapshot.RoomEntry {
			RoomId = current.RoomId,
			Name = name,
			Hidden = hidden,
			ColorIndex = colorIndex
		};
	}

	private static string ResolveDefaultRoomName(Room current, HashSet<string> usedNames, ref int roomOrdinal) {
		string roomTypeName = current.RoomType.ToString();
		if (!string.IsNullOrWhiteSpace(roomTypeName)
			&& !string.Equals(roomTypeName, "None", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(roomTypeName, "Default", StringComparison.OrdinalIgnoreCase)) {
			return roomTypeName;
		}
		while (usedNames.Contains($"Room {roomOrdinal}")) {
			roomOrdinal++;
		}
		return $"Room {roomOrdinal++}";
	}

	private static void PopulateRoomCellsAndNeighbours(
		Room current,
		List<(int x, int z)> cells,
		LevelScanData level,
		Grid3 origin,
		GridController gridWorld,
		Queue<Room> queue,
		HashSet<Room> visited,
		LocalMapSnapshot.RoomEntry entry,
		HashSet<(int X, int Z, int Dir)> doors,
		ref int totalCells
	) {
		foreach (var cell in cells) {
			if (totalCells >= MaxTotalCells) break;
			entry.Cells.Add(cell);
			totalCells++;
			ScanCellEdges(current, cell, level, origin, gridWorld, queue, visited, doors);
		}
	}

	private static void ScanCellEdges(
		Room current,
		(int x, int z) cell,
		LevelScanData level,
		Grid3 origin,
		GridController gridWorld,
		Queue<Room> queue,
		HashSet<Room> visited,
		HashSet<(int X, int Z, int Dir)> doors
	) {
		foreach (var (dx, dz, dir) in CardinalOffsets) {
			bool isNeighbourSameRoom = level.CellToRoom.TryGetValue((cell.x + dx, cell.z + dz), out Room neighbour)
				&& neighbour == current;
			if (neighbour != null && neighbour != current && visited.Add(neighbour)) {
				queue.Enqueue(neighbour);
			}

			if (!isNeighbourSameRoom && gridWorld != null) {
				int cx = origin.x + cell.x * BigGridStep;
				int cz = origin.z + cell.z * BigGridStep;
				if (LocalMapDoorDetector.HasDoorOnEdge(gridWorld, cx, level.MatchedY, cz, dx, dz)) {
					doors.Add((cell.x, cell.z, dir));
				}
			}
		}
	}
}

/// <summary>Detects face-mounted and grid-centred Door structures along room cell boundaries.</summary>
internal static class LocalMapDoorDetector {
	private const int BigGridStep = 20;
	private const int HalfBigGrid = 10;

	/// <summary>Returns <c>true</c> when a door structure spans the cell edge in direction <c>(dx, dz)</c>.</summary>
	internal static bool HasDoorOnEdge(GridController gridWorld, int cx, int cy, int cz, int dx, int dz) {
		int fx = cx + dx * HalfBigGrid;
		int fz = cz + dz * HalfBigGrid;
		if (HasFaceDoorAt(gridWorld, fx, cy, fz)
			|| HasFaceDoorAt(gridWorld, fx, cy - HalfBigGrid, fz)
			|| HasFaceDoorAt(gridWorld, fx, cy + HalfBigGrid, fz)) {
			return true;
		}

		Vector3 edgeDir = new(dx, 0f, dz);
		return HasAlignedCenterDoorAt(gridWorld, cx, cy, cz, edgeDir)
			|| HasAlignedCenterDoorAt(gridWorld, cx + dx * BigGridStep, cy, cz + dz * BigGridStep, edgeDir);
	}

	private static bool HasFaceDoorAt(GridController gridWorld, int gx, int gy, int gz) =>
		gridWorld.GetFaceStructures(new Grid3(gx, gy, gz)).Any(IsDoorStructure);

	private static bool HasAlignedCenterDoorAt(GridController gridWorld, int gx, int gy, int gz, Vector3 edgeDir) {
		int[] ys = { gy, gy - HalfBigGrid, gy + HalfBigGrid };
		for (int i = 0; i < ys.Length; i++) {
			if (HasAlignedDoorAtCell(gridWorld, gx, ys[i], gz, edgeDir)) {
				return true;
			}
		}
		return false;
	}

	private static bool HasAlignedDoorAtCell(GridController gridWorld, int gx, int gy, int gz, Vector3 edgeDir) {
		foreach (Structure structure in gridWorld.GetFaceStructures(new Grid3(gx, gy, gz))) {
			if (!IsDoorStructure(structure)) continue;
			Vector3 fwd = structure.ThingTransform != null ? structure.ThingTransform.forward : Vector3.zero;
			fwd.y = 0f;
			if (fwd.sqrMagnitude > 0.01f && Mathf.Abs(Vector3.Dot(fwd.normalized, edgeDir)) > 0.7f) {
				return true;
			}
		}
		return false;
	}

	private static bool IsDoorStructure(Structure structure) =>
		structure.IsAlive() && (structure.IsDoor || structure is Door);
}
