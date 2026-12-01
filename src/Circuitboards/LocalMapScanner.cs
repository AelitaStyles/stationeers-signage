// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Signage.Signs;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Serializable floor-plan snapshot of connected rooms on a single Y level.
/// Populated only on explicit user refresh from the Local Map Console config screen.
/// </summary>
public sealed class LocalMapSnapshot {
	public int ConsoleCellX;
	public int ConsoleCellZ;
	public readonly List<RoomEntry> Rooms = new();
	/// <summary>
	/// Real door edges detected on this floor, encoded as cell coordinates plus cardinal direction
	/// (<c>0 = +Z (North)</c>, <c>1 = +X (East)</c>, <c>2 = -Z (South)</c>, <c>3 = -X (West)</c>).
	/// </summary>
	public readonly HashSet<(int X, int Z, int Dir)> Doors = new();

	/// <summary>
	/// Scanned room region with its display name, visibility, palette shade, and occupied grid cells.
	/// </summary>
	public sealed class RoomEntry {
		public long RoomId;
		public string Name = string.Empty;
		public bool Hidden;
		/// <summary>Vanilla <c>ColorType</c> palette index (0–11), or <c>-1</c> for the default blueprint shade.</summary>
		public int ColorIndex = -1;
		public readonly List<(int X, int Z)> Cells = new();
	}

	/// <summary>
	/// Serializes the floor-plan snapshot into a compact string for save data and network sync.
	/// </summary>
	public string Serialize() {
		StringBuilder sb = new();
		sb.Append(ConsoleCellX).Append(',').Append(ConsoleCellZ);
		for (int i = 0; i < Rooms.Count; i++) {
			RoomEntry r = Rooms[i];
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
		if (Doors.Count > 0) {
			sb.Append(";D:");
			bool first = true;
			foreach (var (x, z, dir) in Doors) {
				if (!first) sb.Append(',');
				first = false;
				sb.Append(x).Append('/').Append(z).Append('/').Append(dir);
			}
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

		string[] origin = sections[0].Split(',');
		if (origin.Length == 2) {
			int.TryParse(origin[0], out snap.ConsoleCellX);
			int.TryParse(origin[1], out snap.ConsoleCellZ);
		}

		int totalCells = 0;
		for (int i = 1; i < sections.Length; i++) {
			if (string.IsNullOrEmpty(sections[i])) continue;
			if (sections[i].StartsWith("D:", StringComparison.Ordinal)) {
				string payload = sections[i].Substring(2);
				if (!string.IsNullOrEmpty(payload)) {
					foreach (string tok in payload.Split(',')) {
						string[] dParts = tok.Split('/');
						if (dParts.Length == 3
							&& int.TryParse(dParts[0], out int dx)
							&& int.TryParse(dParts[1], out int dz)
							&& int.TryParse(dParts[2], out int dir)) {
							snap.Doors.Add((dx, dz, dir & 3));
						}
					}
				}
				continue;
			}

			if (snap.Rooms.Count >= LocalMapScanner.MaxRooms) continue;
			string[] parts = sections[i].Split(':');
			if (parts.Length < 5) continue;
			if (!long.TryParse(parts[0], out long roomId)) continue;
			if (!int.TryParse(parts[2], out int colorIndex) || (colorIndex >= 0 && !TransitPalette.IsValid(colorIndex))) {
				colorIndex = -1;
			}

			RoomEntry entry = new() {
				RoomId = roomId,
				Hidden = parts[1] == "1",
				ColorIndex = colorIndex,
				Name = PayloadEncoding.Decode(parts[3], $"Room {roomId}")
			};

			if (!string.IsNullOrEmpty(parts[4])) {
				string[] cellTokens = parts[4].Split(',');
				foreach (string tok in cellTokens) {
					if (totalCells >= LocalMapScanner.MaxTotalCells) break;
					int slash = tok.IndexOf('/');
					if (slash <= 0) continue;
					if (int.TryParse(tok.Substring(0, slash), out int cx) && int.TryParse(tok.Substring(slash + 1), out int cz)) {
						entry.Cells.Add((cx, cz));
						totalCells++;
					}
				}
			}

			if (entry.Cells.Count > 0) {
				snap.Rooms.Add(entry);
			}
		}
		return snap;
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
	private const int HalfBigGrid = 10;

	// Direction indices: 0 = +Z (North), 1 = +X (East), 2 = -Z (South), 3 = -X (West)
	private static readonly (int dx, int dz, int dir)[] CardinalOffsets = {
		(0, 1, 0),
		(1, 0, 1),
		(0, -1, 2),
		(-1, 0, 3)
	};

	/// <summary>
	/// Scans connected rooms on the console's Y level, preserving custom room names and visibility flags
	/// from <paramref name="previousSnapshot"/> when provided.
	/// </summary>
	public static LocalMapSnapshot ScanFloor(Vector3 consoleWorldPos, LocalMapSnapshot previousSnapshot = null) {
		LocalMapSnapshot result = new() {
			ConsoleCellX = 0,
			ConsoleCellZ = 0
		};

		RoomController world = RoomController.World;
		if (world == null || world.Rooms == null || world.Rooms.Count == 0) {
			return result;
		}

		// Snap consoleWorldPos using Stationeers' own Grid3 lattice (20 units = 2.0 m BigGrid)
		// so cell indices and Y-level matching never suffer from float rounding or even/odd parity bugs.
		Grid3 origin = new WorldGrid(consoleWorldPos).Value;

		// Preserve user-configured room names, colours, and visibility flags across rescans
		Dictionary<long, (string name, bool hidden, int colorIndex)> prevMeta = new();
		if (previousSnapshot != null) {
			foreach (var r in previousSnapshot.Rooms) {
				prevMeta[r.RoomId] = (r.Name, r.Hidden, r.ColorIndex);
			}
		}

		// Try the console's exact Y level first; fall back to +/-1 BigGrid for tall/edge-mounted consoles.
		int[] candidateLevels = { origin.y, origin.y + BigGridStep, origin.y - BigGridStep };
		Dictionary<(int x, int z), Room> cellToRoom = null;
		Dictionary<Room, List<(int x, int z)>> roomCellsOnLevel = null;
		Room seed = null;
		int matchedY = origin.y;

		foreach (int targetY in candidateLevels) {
			var levelCellMap = new Dictionary<(int x, int z), Room>();
			var levelRooms = new Dictionary<Room, List<(int x, int z)>>();

			foreach (Room room in world.Rooms) {
				if (room == null || room.Grids == null || room.Grids.Count == 0) continue;

				List<(int x, int z)> levelCells = null;
				foreach (WorldGrid wg in room.Grids) {
					Grid3 g = wg.Value;
					if (g.y != targetY) continue;

					int gx = (g.x - origin.x) / BigGridStep;
					int gz = (g.z - origin.z) / BigGridStep;
					if (Mathf.Abs(gx) > MaxRadiusCells || Mathf.Abs(gz) > MaxRadiusCells) {
						continue;
					}

					levelCells ??= new List<(int x, int z)>();
					levelCells.Add((gx, gz));
					levelCellMap[(gx, gz)] = room;
				}

				if (levelCells != null && levelCells.Count > 0) {
					levelRooms[room] = levelCells;
				}
			}

			if (levelRooms.Count == 0) continue;

			if (!levelCellMap.TryGetValue((0, 0), out Room candidateSeed)) {
				int bestDistSq = 10; // up to 3 BigGrids away
				foreach (var kv in levelCellMap) {
					int dSq = kv.Key.x * kv.Key.x + kv.Key.z * kv.Key.z;
					if (dSq < bestDistSq) {
						bestDistSq = dSq;
						candidateSeed = kv.Value;
					}
				}
			}

			if (candidateSeed != null) {
				cellToRoom = levelCellMap;
				roomCellsOnLevel = levelRooms;
				seed = candidateSeed;
				matchedY = targetY;
				break;
			}
		}

		if (seed == null) {
			return result;
		}

		// BFS across connected rooms (4-adjacent cells across walls/doors on the same level)
		Queue<Room> queue = new();
		HashSet<Room> visited = new();
		queue.Enqueue(seed);
		visited.Add(seed);

		HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
		foreach (var kv in prevMeta) {
			if (!string.IsNullOrWhiteSpace(kv.Value.name)) {
				usedNames.Add(kv.Value.name);
			}
		}

		GridController gridWorld = GridController.World;
		int totalCells = 0;
		int roomOrdinal = 1;

		while (queue.Count > 0 && result.Rooms.Count < MaxRooms && totalCells < MaxTotalCells) {
			Room current = queue.Dequeue();
			if (!roomCellsOnLevel.TryGetValue(current, out List<(int x, int z)> cells)) continue;

			bool hidden = false;
			int colorIndex = -1;
			string name = null;
			if (prevMeta.TryGetValue(current.RoomId, out var meta)) {
				if (!string.IsNullOrWhiteSpace(meta.name)) name = meta.name;
				hidden = meta.hidden;
				colorIndex = meta.colorIndex;
			}

			if (string.IsNullOrWhiteSpace(name)) {
				string roomTypeName = current.RoomType.ToString();
				if (!string.IsNullOrWhiteSpace(roomTypeName)
					&& !string.Equals(roomTypeName, "None", StringComparison.OrdinalIgnoreCase)
					&& !string.Equals(roomTypeName, "Default", StringComparison.OrdinalIgnoreCase)) {
					name = roomTypeName;
				} else {
					while (usedNames.Contains($"Room {roomOrdinal}")) {
						roomOrdinal++;
					}
					name = $"Room {roomOrdinal}";
					roomOrdinal++;
				}
				usedNames.Add(name);
			}

			LocalMapSnapshot.RoomEntry entry = new() {
				RoomId = current.RoomId,
				Name = name,
				Hidden = hidden,
				ColorIndex = colorIndex
			};

			foreach (var cell in cells) {
				if (totalCells >= MaxTotalCells) break;
				entry.Cells.Add(cell);
				totalCells++;

				foreach (var (dx, dz, dir) in CardinalOffsets) {
					bool isNeighbourSameRoom = cellToRoom.TryGetValue((cell.x + dx, cell.z + dz), out Room neighbour)
						&& neighbour == current;
					if (neighbour != null && neighbour != current && visited.Add(neighbour)) {
						queue.Enqueue(neighbour);
					}

					if (!isNeighbourSameRoom && gridWorld != null) {
						int cx = origin.x + cell.x * BigGridStep;
						int cz = origin.z + cell.z * BigGridStep;
						if (HasDoorOnEdge(gridWorld, cx, matchedY, cz, dx, dz)) {
							result.Doors.Add((cell.x, cell.z, dir));
						}
					}
				}
			}

			result.Rooms.Add(entry);
		}

		return result;
	}

	private static bool HasDoorOnEdge(GridController gridWorld, int cx, int cy, int cz, int dx, int dz) {
		// 1. Face-mounted doors (Interior Door, Airlock, etc.) registered on the wall face (cx + dx*10, cy, cz + dz*10).
		int fx = cx + dx * HalfBigGrid;
		int fz = cz + dz * HalfBigGrid;
		if (HasFaceDoorAt(gridWorld, fx, cy, fz)
			|| HasFaceDoorAt(gridWorld, fx, cy - HalfBigGrid, fz)
			|| HasFaceDoorAt(gridWorld, fx, cy + HalfBigGrid, fz)) {
			return true;
		}

		// 2. Grid-centred doors (Composite Door, Glass Door, Blast Door, etc.) registered at cell centre
		// on either side of the wall edge, aligned with the edge normal (dx, dz).
		Vector3 edgeDir = new(dx, 0f, dz);
		if (HasAlignedCenterDoorAt(gridWorld, cx, cy, cz, edgeDir)
			|| HasAlignedCenterDoorAt(gridWorld, cx + dx * BigGridStep, cy, cz + dz * BigGridStep, edgeDir)) {
			return true;
		}

		return false;
	}

	private static bool HasFaceDoorAt(GridController gridWorld, int gx, int gy, int gz) {
		foreach (Structure structure in gridWorld.GetFaceStructures(new Grid3(gx, gy, gz))) {
			if (IsDoorStructure(structure)) {
				return true;
			}
		}
		return false;
	}

	private static bool HasAlignedCenterDoorAt(GridController gridWorld, int gx, int gy, int gz, Vector3 edgeDir) {
		int[] ys = { gy, gy - HalfBigGrid, gy + HalfBigGrid };
		for (int i = 0; i < ys.Length; i++) {
			foreach (Structure structure in gridWorld.GetFaceStructures(new Grid3(gx, ys[i], gz))) {
				if (!IsDoorStructure(structure)) continue;
				Vector3 fwd = structure.ThingTransform != null ? structure.ThingTransform.forward : Vector3.zero;
				fwd.y = 0f;
				if (fwd.sqrMagnitude > 0.01f && Mathf.Abs(Vector3.Dot(fwd.normalized, edgeDir)) > 0.7f) {
					return true;
				}
			}
		}
		return false;
	}

	private static bool IsDoorStructure(Structure structure) =>
		structure != null && !structure.BeingDestroyed && (structure.IsDoor || structure is Door);
}
