// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Util;
using HarmonyLib;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Cached reflection handles for Mon-O-Rail's rail structures, switches, junctions, and docks.
/// </summary>
internal static class MonorailReflectionHandles {
	internal static bool Resolved { get; private set; }
	internal static FieldInfo AllTrainStructuresField { get; private set; }
	internal static Type TrainRailType { get; private set; }
	internal static Type TrainSwitchRailType { get; private set; }
	internal static Type TrainJunctionType { get; private set; }
	internal static Type TrainDockType { get; private set; }
	internal static PropertyInfo RailAsSmallGridProp { get; private set; }
	internal static MethodInfo SwitchGetPossibleExitsMethod { get; private set; }

	internal static PropertyInfo DockTargetIdxProp { get; private set; }
	internal static PropertyInfo DockTargetRefIdProp { get; private set; }
	internal static PropertyInfo DockDashboardTargetProp { get; private set; }
	internal static PropertyInfo DockTargetNameProp { get; private set; }
	internal static PropertyInfo DockIsIdleProp { get; private set; }
	internal static PropertyInfo DockTrainWorldPosProp { get; private set; }
	internal static MethodInfo DockComputeSpeedMethod { get; private set; }
	internal static MethodInfo DockIsTargetingJunctionMethod { get; private set; }
	internal static MethodInfo DockIsParkedAtJunctionMethod { get; private set; }

	internal static void Reset() {
		Resolved = false;
		AllTrainStructuresField = null;
		TrainRailType = null;
		TrainSwitchRailType = null;
		TrainJunctionType = null;
		TrainDockType = null;
		RailAsSmallGridProp = null;
		SwitchGetPossibleExitsMethod = null;
		DockTargetIdxProp = null;
		DockTargetRefIdProp = null;
		DockDashboardTargetProp = null;
		DockTargetNameProp = null;
		DockIsIdleProp = null;
		DockTrainWorldPosProp = null;
		DockComputeSpeedMethod = null;
		DockIsTargetingJunctionMethod = null;
		DockIsParkedAtJunctionMethod = null;
	}

	internal static bool EnsureResolved() {
		if (Resolved) return true;
		if (!MonorailCompat.IsInstalled) return false;

		if (!SoftModCompat.TryFindType("TrainMod.TrainNetwork", out Type trainNet)
			|| !SoftModCompat.TryFindType("TrainMod.ITrainRail", out Type trainRail)
			|| !SoftModCompat.TryFindType("TrainMod.ITrainSwitchRail", out Type trainSwitch)
			|| !SoftModCompat.TryFindType("TrainMod.ITrainJunction", out Type trainJunction)
			|| !SoftModCompat.TryFindType("TrainMod.TrainDock", out Type trainDock)) {
			return false;
		}

		AllTrainStructuresField = AccessTools.Field(trainNet, "AllTrainStructures");
		TrainRailType = trainRail;
		TrainSwitchRailType = trainSwitch;
		TrainJunctionType = trainJunction;
		TrainDockType = trainDock;
		RailAsSmallGridProp = AccessTools.Property(trainRail, "AsSmallGrid");
		SwitchGetPossibleExitsMethod = AccessTools.Method(trainSwitch, "GetPossibleExits", new[] { typeof(Connection) });

		DockTargetIdxProp = AccessTools.Property(trainDock, "TargetJunctionIndex");
		DockTargetRefIdProp = AccessTools.Property(trainDock, "DiagnosticTargetJunctionReferenceId");
		DockDashboardTargetProp = AccessTools.Property(trainDock, "DashboardTargetJunction");
		DockTargetNameProp = AccessTools.Property(trainDock, "TargetStationName");
		DockIsIdleProp = AccessTools.Property(trainDock, "IsIdle");
		DockTrainWorldPosProp = AccessTools.Property(trainDock, "TrainWorldPosition");
		DockComputeSpeedMethod = AccessTools.Method(trainDock, "ComputeCurrentSpeed");
		DockIsTargetingJunctionMethod = AccessTools.Method(trainDock, "IsTargetingJunction");
		DockIsParkedAtJunctionMethod = AccessTools.Method(trainDock, "IsParkedAtJunction");

		Resolved = AllTrainStructuresField != null;
		return Resolved;
	}

	internal static string ResolveThingLabel(Thing thing, string fallback) {
		if (!string.IsNullOrWhiteSpace(thing.CustomName)) return thing.CustomName.Trim();
		if (!string.IsNullOrWhiteSpace(thing.DisplayName)) return thing.DisplayName.Trim();
		return fallback;
	}
}

/// <summary>
/// Extracts raw rail open-end seams and switch traversals from Mon-O-Rail's <c>AllTrainStructures</c>
/// so <see cref="MonorailRailGraph"/> can assemble switch-agnostic physical rail islands.
/// </summary>
internal static class MonorailPhysicalScanner {
	private readonly struct OpenEndEntry {
		public readonly long RailId;
		public readonly int EndIndex;
		public readonly Connection End;

		public OpenEndEntry(long railId, int endIndex, Connection end) {
			RailId = railId;
			EndIndex = endIndex;
			End = end;
		}
	}

	internal static void ScanAllRails(
		out List<MonorailRailSpec> railSpecs,
		out List<MonorailEndLink> links,
		out Dictionary<long, (SmallGrid grid, object junction)> stopLookup
	) {
		railSpecs = new List<MonorailRailSpec>();
		links = new List<MonorailEndLink>();
		stopLookup = new Dictionary<long, (SmallGrid, object)>();

		if (MonorailReflectionHandles.AllTrainStructuresField?.GetValue(null) is not IEnumerable structures) {
			return;
		}

		Dictionary<Grid3, List<OpenEndEntry>> endsByGrid = new();
		HashSet<long> seenRails = new();

		foreach (object item in structures) {
			TryScanRail(item, seenRails, railSpecs, endsByGrid, stopLookup);
		}

		BuildPhysicalLinks(endsByGrid, links);
	}

	private static void TryScanRail(
		object item,
		HashSet<long> seenRails,
		List<MonorailRailSpec> railSpecs,
		Dictionary<Grid3, List<OpenEndEntry>> endsByGrid,
		Dictionary<long, (SmallGrid grid, object junction)> stopLookup
	) {
		if (item == null || !MonorailReflectionHandles.TrainRailType.IsInstanceOfType(item)) return;
		SmallGrid grid = ResolveSmallGrid(item);
		if (!grid.IsAlive() || grid.ReferenceId == 0L || !seenRails.Add(grid.ReferenceId)) return;

		List<int> railEnds = CollectRailEnds(grid, endsByGrid);
		List<(int fromEnd, int toEnd)> exits = CollectInternalExits(item, grid, railEnds);
		bool isStop = MonorailReflectionHandles.TrainJunctionType.IsInstanceOfType(item);

		railSpecs.Add(new MonorailRailSpec(grid.ReferenceId, isStop, railEnds, exits));
		if (isStop) {
			stopLookup[grid.ReferenceId] = (grid, item);
		}
	}

	private static SmallGrid ResolveSmallGrid(object rail) {
		if (rail is SmallGrid direct) return direct;
		return MonorailReflectionHandles.RailAsSmallGridProp?.GetValue(rail) as SmallGrid;
	}

	private static List<int> CollectRailEnds(SmallGrid grid, Dictionary<Grid3, List<OpenEndEntry>> endsByGrid) {
		List<int> railEnds = new(2);
		List<Connection> openEnds = grid.OpenEnds;
		if (openEnds == null) return railEnds;

		for (int i = 0; i < openEnds.Count; i++) {
			Connection conn = openEnds[i];
			if (conn == null || conn.Transform == null || (conn.ConnectionType & NetworkType.RoboticArmRail) == 0) {
				continue;
			}
			railEnds.Add(i);
			Grid3 localGrid = conn.GetLocalGrid();
			if (!endsByGrid.TryGetValue(localGrid, out List<OpenEndEntry> bucket)) {
				bucket = new List<OpenEndEntry>(2);
				endsByGrid[localGrid] = bucket;
			}
			bucket.Add(new OpenEndEntry(grid.ReferenceId, i, conn));
		}
		return railEnds;
	}

	private static List<(int fromEnd, int toEnd)> CollectInternalExits(object rail, SmallGrid grid, List<int> railEnds) {
		if (MonorailReflectionHandles.TrainSwitchRailType.IsInstanceOfType(rail)
			&& MonorailReflectionHandles.SwitchGetPossibleExitsMethod != null) {
			return CollectSwitchExits(rail, grid.OpenEnds, railEnds);
		}

		List<(int fromEnd, int toEnd)> exits = new(railEnds.Count * 2);
		for (int i = 0; i < railEnds.Count; i++) {
			for (int j = 0; j < railEnds.Count; j++) {
				if (i != j) exits.Add((railEnds[i], railEnds[j]));
			}
		}
		return exits;
	}

	private static List<(int fromEnd, int toEnd)> CollectSwitchExits(object switchRail, List<Connection> openEnds, List<int> railEnds) {
		List<(int fromEnd, int toEnd)> exits = new(4);
		if (openEnds == null) return exits;

		object[] args = new object[1];
		for (int i = 0; i < railEnds.Count; i++) {
			int fromIdx = railEnds[i];
			args[0] = openEnds[fromIdx];
			if (MonorailReflectionHandles.SwitchGetPossibleExitsMethod.Invoke(switchRail, args) is not IEnumerable possible) {
				continue;
			}
			foreach (object exitObj in possible) {
				if (exitObj is Connection exitConn) {
					int toIdx = openEnds.IndexOf(exitConn);
					if (toIdx >= 0 && toIdx != fromIdx) {
						exits.Add((fromIdx, toIdx));
					}
				}
			}
		}
		return exits;
	}

	private static void BuildPhysicalLinks(Dictionary<Grid3, List<OpenEndEntry>> endsByGrid, List<MonorailEndLink> links) {
		foreach (List<OpenEndEntry> bucket in endsByGrid.Values) {
			if (bucket.Count < 2) continue;
			AddBucketLinks(bucket, links);
		}
	}

	private static void AddBucketLinks(List<OpenEndEntry> bucket, List<MonorailEndLink> links) {
		for (int i = 0; i < bucket.Count; i++) {
			for (int j = i + 1; j < bucket.Count; j++) {
				OpenEndEntry a = bucket[i];
				OpenEndEntry b = bucket[j];
				if (a.RailId != b.RailId
					&& (a.End.ConnectionType & b.End.ConnectionType) != 0
					&& RocketMath.CompareVectors(a.End.Transform.up, b.End.Transform.up)) {
					links.Add(new MonorailEndLink(a.RailId, a.EndIndex, b.RailId, b.EndIndex));
				}
			}
		}
	}
}

/// <summary>
/// Converts physical rail islands produced by <see cref="MonorailRailGraph"/> into <see cref="MonorailTopologyReader.RouteInfo"/> snapshots.
/// </summary>
internal static class MonorailRouteAssembler {
	internal static List<MonorailTopologyReader.RouteInfo> ReadRoutes(Dictionary<long, long> railIdToIslandRouteId) {
		List<MonorailTopologyReader.RouteInfo> results = new();
		if (!MonorailReflectionHandles.EnsureResolved()) return results;

		try {
			MonorailPhysicalScanner.ScanAllRails(out var specs, out var links, out var stopLookup);
			List<MonorailIsland> physicalIslands = MonorailRailGraph.BuildIslands(specs, links);
			Dictionary<long, string> stopNames = BuildStopNameMap(stopLookup);
			List<MonorailIsland> groupedIslands = MonorailLineNaming.ApplyPrefixGrouping(physicalIslands, stopNames);

			railIdToIslandRouteId.Clear();
			for (int i = 0; i < groupedIslands.Count; i++) {
				MonorailIsland island = groupedIslands[i];
				RegisterIslandRails(island, railIdToIslandRouteId);
				MonorailTopologyReader.RouteInfo info = BuildRouteInfo(island, stopLookup);
				if (info.Stops.Count > 0) {
					results.Add(info);
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadRoutes failed: {ex.Message}");
		}

		return results;
	}

	private static Dictionary<long, string> BuildStopNameMap(
		Dictionary<long, (SmallGrid grid, object junction)> stopLookup
	) {
		Dictionary<long, string> names = new(stopLookup.Count);
		foreach (var kv in stopLookup) {
			if (!kv.Value.grid.IsAlive()) continue;
			names[kv.Key] = MonorailReflectionHandles.ResolveThingLabel(kv.Value.grid, $"Station {kv.Key}");
		}
		return names;
	}

	private static void RegisterIslandRails(MonorailIsland island, Dictionary<long, long> railIdToRouteId) {
		foreach (long railId in island.RailIds) {
			railIdToRouteId[railId] = island.RouteId;
		}
		for (int i = 0; i < island.OrderedStopIds.Count; i++) {
			railIdToRouteId[island.OrderedStopIds[i]] = island.RouteId;
		}
	}

	private static MonorailTopologyReader.RouteInfo BuildRouteInfo(
		MonorailIsland island,
		Dictionary<long, (SmallGrid grid, object junction)> stopLookup
	) {
		MonorailTopologyReader.RouteInfo info = new() {
			RouteId = island.RouteId,
			LineName = island.LineName,
			HasPrefixName = island.HasPrefixName,
			Looping = island.Looping
		};

		for (int i = 0; i < island.OrderedStopIds.Count; i++) {
			long stopId = island.OrderedStopIds[i];
			if (!stopLookup.TryGetValue(stopId, out var entry) || !entry.grid.IsAlive()) continue;

			info.Stops.Add(new MonorailTopologyReader.StationStopInfo {
				ReferenceId = stopId,
				Name = MonorailReflectionHandles.ResolveThingLabel(entry.grid, $"Station {stopId}"),
				WorldPosition = entry.grid.transform.position,
				RouteJunctionIndex = info.Stops.Count,
				JunctionObject = entry.junction
			});
		}

		for (int i = 0; i < island.StopEdges.Count; i++) {
			info.StopEdges.Add(island.StopEdges[i]);
		}
		return info;
	}
}

/// <summary>
/// Polls live train positions, destinations, and station arrival ETAs from Mon-O-Rail's <c>TrainDock</c> instances.
/// </summary>
internal static class MonorailTrainTelemetryReader {
	/// <summary>Mon-O-Rail's custom LogicType ID for TrainDock track-following ETA in seconds.</summary>
	private const LogicType TrainEtaLogicType = (LogicType)224;

	internal static List<MonorailTopologyReader.LiveTrainInfo> ReadLiveTrains(Dictionary<long, long> railIdToIslandRouteId) {
		List<MonorailTopologyReader.LiveTrainInfo> results = new();
		if (!MonorailReflectionHandles.EnsureResolved()) return results;

		try {
			if (railIdToIslandRouteId.Count == 0) {
				MonorailRouteAssembler.ReadRoutes(railIdToIslandRouteId);
			}
			if (MonorailReflectionHandles.AllTrainStructuresField.GetValue(null) is not IEnumerable structures) {
				return results;
			}

			HashSet<long> seenTrainIds = new();
			foreach (object item in structures) {
				TryAddLiveTrain(item, railIdToIslandRouteId, seenTrainIds, results);
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadLiveTrains failed: {ex.Message}");
		}

		return results;
	}

	internal static List<MonorailTopologyReader.InboundArrivalInfo> ReadInboundArrivals(
		IReadOnlyDictionary<long, object> watchedJunctions
	) {
		List<MonorailTopologyReader.InboundArrivalInfo> results = new();
		if (watchedJunctions == null || watchedJunctions.Count == 0 || !CanReadArrivals()) return results;

		try {
			if (MonorailReflectionHandles.AllTrainStructuresField.GetValue(null) is not IEnumerable structures) {
				return results;
			}
			HashSet<long> seenTrainIds = new();
			object[] juncArgs = new object[1];

			foreach (object item in structures) {
				TryCollectArrivalsForItem(item, watchedJunctions, seenTrainIds, juncArgs, results);
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadInboundArrivals failed: {ex.Message}");
		}

		return results;
	}

	private static void TryAddLiveTrain(
		object item,
		Dictionary<long, long> railIdToIslandRouteId,
		HashSet<long> seenTrainIds,
		List<MonorailTopologyReader.LiveTrainInfo> results
	) {
		if (!TryGetAliveDock<Thing>(item, seenTrainIds, out Thing dockThing)) return;
		results.Add(ReadLiveTrain(item, dockThing, railIdToIslandRouteId));
	}

	private static void TryCollectArrivalsForItem(
		object item,
		IReadOnlyDictionary<long, object> watchedJunctions,
		HashSet<long> seenTrainIds,
		object[] juncArgs,
		List<MonorailTopologyReader.InboundArrivalInfo> results
	) {
		if (!TryGetAliveDock<Device>(item, seenTrainIds, out Device dockDevice)) return;
		CollectArrivalsForDock(item, dockDevice, watchedJunctions, juncArgs, results);
	}

	private static bool TryGetAliveDock<T>(object item, HashSet<long> seenTrainIds, out T dock) where T : Thing {
		dock = null;
		if (item == null || !MonorailReflectionHandles.TrainDockType.IsInstanceOfType(item)) return false;
		if (item is not T typed || !typed.IsAlive() || !seenTrainIds.Add(typed.ReferenceId)) return false;
		dock = typed;
		return true;
	}

	private static MonorailTopologyReader.LiveTrainInfo ReadLiveTrain(
		object dockObj,
		Thing dockThing,
		Dictionary<long, long> railIdToIslandRouteId
	) {
		railIdToIslandRouteId.TryGetValue(dockThing.ReferenceId, out long routeId);
		float speed = MonorailReflectionHandles.DockComputeSpeedMethod != null
			? Mathf.Abs(Convert.ToSingle(MonorailReflectionHandles.DockComputeSpeedMethod.Invoke(dockObj, null)))
			: 0f;
		int targetIdx = MonorailReflectionHandles.DockTargetIdxProp != null
			? Convert.ToInt32(MonorailReflectionHandles.DockTargetIdxProp.GetValue(dockObj))
			: -1;
		string targetName = MonorailReflectionHandles.DockTargetNameProp?.GetValue(dockObj) as string ?? string.Empty;

		return new MonorailTopologyReader.LiveTrainInfo {
			TrainId = dockThing.ReferenceId,
			TrainName = MonorailReflectionHandles.ResolveThingLabel(dockThing, "Train"),
			RouteId = routeId,
			WorldPosition = ResolveTrainWorldPosition(dockObj, dockThing),
			SpeedMetersPerSec = speed,
			TargetJunctionIndex = targetIdx,
			TargetStationReferenceId = ResolveTargetStationRefId(dockObj),
			TargetStationName = targetName
		};
	}

	private static long ResolveTargetStationRefId(object dockObj) {
		if (MonorailReflectionHandles.DockTargetRefIdProp != null) {
			long refId = Convert.ToInt64(MonorailReflectionHandles.DockTargetRefIdProp.GetValue(dockObj));
			if (refId != 0L) return refId;
		}
		if (MonorailReflectionHandles.DockDashboardTargetProp?.GetValue(dockObj) is Thing targetThing && targetThing.IsAlive()) {
			return targetThing.ReferenceId;
		}
		return 0L;
	}

	private static Vector3 ResolveTrainWorldPosition(object dockObj, Thing dockThing) {
		if (MonorailReflectionHandles.DockTrainWorldPosProp != null
			&& MonorailReflectionHandles.DockTrainWorldPosProp.GetValue(dockObj) is Vector3 livePos
			&& livePos.sqrMagnitude > 0.001f) {
			return livePos;
		}
		return dockThing.transform.position;
	}

	private static bool CanReadArrivals() =>
		MonorailReflectionHandles.EnsureResolved()
		&& MonorailReflectionHandles.DockIsTargetingJunctionMethod != null
		&& MonorailReflectionHandles.DockIsParkedAtJunctionMethod != null;

	private static void CollectArrivalsForDock(
		object dockObj,
		Device dockDevice,
		IReadOnlyDictionary<long, object> watchedJunctions,
		object[] juncArgs,
		List<MonorailTopologyReader.InboundArrivalInfo> results
	) {
		double etaSec = dockDevice.GetLogicValue(TrainEtaLogicType);
		bool isIdle = MonorailReflectionHandles.DockIsIdleProp != null
			&& Convert.ToBoolean(MonorailReflectionHandles.DockIsIdleProp.GetValue(dockObj));
		string trainName = MonorailReflectionHandles.ResolveThingLabel(dockDevice, "Train");

		foreach (var kv in watchedJunctions) {
			TryAddArrivalForJunction(dockObj, dockDevice, kv.Key, kv.Value, etaSec, isIdle, trainName, juncArgs, results);
		}
	}

	private static void TryAddArrivalForJunction(
		object dockObj,
		Device dockDevice,
		long stationId,
		object junction,
		double etaSec,
		bool isIdle,
		string trainName,
		object[] juncArgs,
		List<MonorailTopologyReader.InboundArrivalInfo> results
	) {
		if (!ThingLifetime.IsAlive(junction)) return;
		juncArgs[0] = junction;
		if (!Convert.ToBoolean(MonorailReflectionHandles.DockIsTargetingJunctionMethod.Invoke(dockObj, juncArgs))) return;

		bool isParked = Convert.ToBoolean(MonorailReflectionHandles.DockIsParkedAtJunctionMethod.Invoke(dockObj, juncArgs));
		if ((etaSec <= 0.1 || isIdle) && isParked) {
			results.Add(new MonorailTopologyReader.InboundArrivalInfo {
				StationReferenceId = stationId,
				TrainId = dockDevice.ReferenceId,
				TrainName = trainName,
				EtaSeconds = 0.0,
				IsBoarding = true
			});
		} else if (etaSec > 0.1 && (!isParked || etaSec >= 45.0)) {
			results.Add(new MonorailTopologyReader.InboundArrivalInfo {
				StationReferenceId = stationId,
				TrainId = dockDevice.ReferenceId,
				TrainName = trainName,
				EtaSeconds = etaSec,
				IsBoarding = false
			});
		}
	}
}

/// <summary>
/// Zero-dependency reflection reader for Mon-O-Rail's physical rail graph and live train telemetry.
/// Groups tracks across all switch branches into stable physical lines for both
/// <c>TransitMapCircuitboard</c> and <c>TrainTimetableCircuitboard</c>.
/// </summary>
public static class MonorailTopologyReader {
	private static readonly Dictionary<long, long> RailIdToIslandRouteId = new();

	/// <summary>Snapshot of a single Mon-O-Rail station stop along a physical rail line.</summary>
	public sealed class StationStopInfo {
		public long ReferenceId { get; set; }
		public string Name { get; set; } = string.Empty;
		public Vector3 WorldPosition { get; set; }
		public int RouteJunctionIndex { get; set; }
		public float RouteDistance { get; set; }
		/// <summary>Underlying Mon-O-Rail <c>ITrainJunction</c> object for native targeting/parked queries.</summary>
		public object JunctionObject { get; set; }
	}

	/// <summary>Live inbound train arrival estimate for a specific Mon-O-Rail station stop.</summary>
	public sealed class InboundArrivalInfo {
		public long StationReferenceId { get; set; }
		public long TrainId { get; set; }
		public string TrainName { get; set; } = string.Empty;
		public double EtaSeconds { get; set; }
		public bool IsBoarding { get; set; }
	}

	/// <summary>Snapshot of a Mon-O-Rail line (physical or prefix-grouped), its ordered stops, and direct stop-to-stop track edges.</summary>
	public sealed class RouteInfo {
		public long RouteId { get; set; }
		public string LineName { get; set; } = string.Empty;
		public bool HasPrefixName { get; set; }
		public bool Looping { get; set; }
		public float TotalDistance { get; set; }
		public List<StationStopInfo> Stops { get; } = new();
		public List<(long a, long b)> StopEdges { get; } = new();
	}

	/// <summary>Live world position, speed, and destination telemetry for an active Mon-O-Rail train consist.</summary>
	public sealed class LiveTrainInfo {
		public long TrainId { get; set; }
		public string TrainName { get; set; } = string.Empty;
		public long RouteId { get; set; }
		public Vector3 WorldPosition { get; set; }
		public float SpeedMetersPerSec { get; set; }
		public int TargetJunctionIndex { get; set; }
		public long TargetStationReferenceId { get; set; }
		public string TargetStationName { get; set; } = string.Empty;
	}

	/// <summary>Resets cached reflection handles and rail-to-island lookup on plugin teardown.</summary>
	internal static void Shutdown() {
		RailIdToIslandRouteId.Clear();
		MonorailReflectionHandles.Reset();
	}

	/// <summary>
	/// Returns the current number of registered Mon-O-Rail rail/station structures in O(1) time,
	/// allowing screens to detect when track finishes loading or changes.
	/// </summary>
	public static int GetStructureCount() {
		if (!MonorailReflectionHandles.EnsureResolved()) return 0;
		return MonorailReflectionHandles.AllTrainStructuresField?.GetValue(null) is ICollection col ? col.Count : 0;
	}

	/// <summary>
	/// Reads all physically connected Mon-O-Rail lines across switches, returning one stable
	/// <see cref="RouteInfo"/> per rail island with ordered stops and direct stop-to-stop edges.
	/// </summary>
	public static List<RouteInfo> ReadRoutes() => MonorailRouteAssembler.ReadRoutes(RailIdToIslandRouteId);

	/// <summary>
	/// Reads all active Mon-O-Rail trains (TrainDocks) with their physical island route ID,
	/// world position, speed, and destination station.
	/// </summary>
	public static List<LiveTrainInfo> ReadLiveTrains() => MonorailTrainTelemetryReader.ReadLiveTrains(RailIdToIslandRouteId);

	/// <summary>
	/// Returns true when a cached Mon-O-Rail <c>ITrainJunction</c> object is non-null and has not been
	/// destroyed by Unity or marked <see cref="Thing.BeingDestroyed"/>.
	/// </summary>
	public static bool IsJunctionAlive(object junctionObject) => ThingLifetime.IsAlive(junctionObject);

	/// <summary>
	/// Reads the current in-world label for a cached Mon-O-Rail station junction without rescanning rails.
	/// </summary>
	public static bool TryReadLiveStopName(object junctionObject, long stopId, out string liveName) {
		if (junctionObject is Thing thing && thing.IsAlive()) {
			liveName = MonorailReflectionHandles.ResolveThingLabel(thing, $"Station {stopId}");
			return true;
		}
		liveName = string.Empty;
		return false;
	}

	/// <summary>
	/// Queries live inbound/boarding trains for the given watched stations using Mon-O-Rail's own
	/// <c>TrainDock.IsTargetingJunction</c>, <c>IsParkedAtJunction</c>, <c>IsIdle</c>, and native
	/// <c>LogicType(224)</c> track-following ETA, matching Mon-O-Rail's built-in ETA screens.
	/// </summary>
	public static List<InboundArrivalInfo> ReadInboundArrivals(IReadOnlyDictionary<long, object> watchedJunctions) =>
		MonorailTrainTelemetryReader.ReadInboundArrivals(watchedJunctions);
}
