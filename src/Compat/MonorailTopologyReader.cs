// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using HarmonyLib;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency reflection reader for Mon-O-Rail's TrainRouteManager, TrainNetwork, and TrainDock
/// topology and live train telemetry. Powers both TransitMapCircuitboard and TrainTimetableCircuitboard.
/// </summary>
public static class MonorailTopologyReader {
	/// <summary>Mon-O-Rail's custom LogicType ID for TrainDock track-following ETA in seconds.</summary>
	private const LogicType TrainEtaLogicType = (LogicType)224;

	/// <summary>
	/// Snapshot of a single Mon-O-Rail station stop along a route.
	/// </summary>
	public sealed class StationStopInfo {
		public long ReferenceId { get; set; }
		public string Name { get; set; } = string.Empty;
		public Vector3 WorldPosition { get; set; }
		public int RouteJunctionIndex { get; set; }
		public float RouteDistance { get; set; }
		/// <summary>Underlying Mon-O-Rail <c>ITrainJunction</c> object for native targeting/parked queries.</summary>
		public object JunctionObject { get; set; }
	}

	/// <summary>
	/// Live inbound train arrival estimate for a specific Mon-O-Rail station stop.
	/// </summary>
	public sealed class InboundArrivalInfo {
		public long StationReferenceId { get; set; }
		public long TrainId { get; set; }
		public string TrainName { get; set; } = string.Empty;
		public double EtaSeconds { get; set; }
		public bool IsBoarding { get; set; }
	}

	/// <summary>
	/// Snapshot of a configured Mon-O-Rail route and its ordered station stops.
	/// </summary>
	public sealed class RouteInfo {
		public long RouteId { get; set; }
		public bool Looping { get; set; }
		public float TotalDistance { get; set; }
		public List<StationStopInfo> Stops { get; } = new();
	}

	/// <summary>
	/// Live world position, speed, and destination telemetry for an active Mon-O-Rail train consist.
	/// </summary>
	public sealed class LiveTrainInfo {
		public long TrainId { get; set; }
		public string TrainName { get; set; } = string.Empty;
		public long RouteId { get; set; }
		public Vector3 WorldPosition { get; set; }
		public float SpeedMetersPerSec { get; set; }
		public int TargetJunctionIndex { get; set; }
		public string TargetStationName { get; set; } = string.Empty;
	}

	private static bool _resolved;
	private static FieldInfo _routesField;
	private static MethodInfo _getRouteMethod;
	private static FieldInfo _allNetworksField;
	private static FieldInfo _dockListField;

	private static PropertyInfo _routeIdProp;
	private static PropertyInfo _routeLoopingProp;
	private static PropertyInfo _routeTotalDistProp;
	private static PropertyInfo _routeJunctionsProp;

	private static FieldInfo _rjRefIdField;
	private static FieldInfo _rjJunctionField;
	private static FieldInfo _rjRouteIdxField;
	private static FieldInfo _rjRouteDistField;

	private static PropertyInfo _dockMovementNetProp;
	private static PropertyInfo _dockTargetIdxProp;
	private static PropertyInfo _dockTargetNameProp;
	private static PropertyInfo _dockIsIdleProp;
	private static PropertyInfo _dockTrainWorldPosProp;
	private static MethodInfo _dockComputeSpeedMethod;
	private static MethodInfo _dockIsTargetingJunctionMethod;
	private static MethodInfo _dockIsParkedAtJunctionMethod;

	/// <summary>Resets cached reflection handles on plugin teardown.</summary>
	internal static void Shutdown() {
		_resolved = false;
		_routesField = null;
		_getRouteMethod = null;
		_allNetworksField = null;
		_dockListField = null;
		_routeIdProp = null;
		_routeLoopingProp = null;
		_routeTotalDistProp = null;
		_routeJunctionsProp = null;
		_rjRefIdField = null;
		_rjJunctionField = null;
		_rjRouteIdxField = null;
		_rjRouteDistField = null;
		_dockMovementNetProp = null;
		_dockTargetIdxProp = null;
		_dockTargetNameProp = null;
		_dockIsIdleProp = null;
		_dockTrainWorldPosProp = null;
		_dockComputeSpeedMethod = null;
		_dockIsTargetingJunctionMethod = null;
		_dockIsParkedAtJunctionMethod = null;
	}

	private static bool EnsureResolved() {
		if (_resolved) return true;
		if (!MonorailCompat.IsInstalled) return false;

		if (!SoftModCompat.TryFindType("TrainMod.TrainRouteManager", out Type routeMgr)
			|| !SoftModCompat.TryFindType("TrainMod.TrainNetwork", out Type trainNet)
			|| !SoftModCompat.TryFindType("TrainMod.TrainRoute", out Type trainRoute)
			|| !SoftModCompat.TryFindType("TrainMod.TrainRouteJunction", out Type routeJunc)
			|| !SoftModCompat.TryFindType("TrainMod.TrainDock", out Type trainDock)) {
			return false;
		}

		_routesField = AccessTools.Field(routeMgr, "Routes");
		_getRouteMethod = AccessTools.Method(routeMgr, "GetRoute", new[] { trainNet });
		_allNetworksField = AccessTools.Field(trainNet, "AllTrainNetworks");
		_dockListField = AccessTools.Field(trainNet, "DockList");

		_routeIdProp = AccessTools.Property(trainRoute, "RouteId");
		_routeLoopingProp = AccessTools.Property(trainRoute, "Looping");
		_routeTotalDistProp = AccessTools.Property(trainRoute, "TotalDistance");
		_routeJunctionsProp = AccessTools.Property(trainRoute, "Junctions");

		_rjRefIdField = AccessTools.Field(routeJunc, "ReferenceId");
		_rjJunctionField = AccessTools.Field(routeJunc, "Junction");
		_rjRouteIdxField = AccessTools.Field(routeJunc, "RouteJunctionIndex");
		_rjRouteDistField = AccessTools.Field(routeJunc, "RouteDistance");

		_dockMovementNetProp = AccessTools.Property(trainDock, "MovementNetwork");
		_dockTargetIdxProp = AccessTools.Property(trainDock, "TargetJunctionIndex");
		_dockTargetNameProp = AccessTools.Property(trainDock, "TargetStationName");
		_dockIsIdleProp = AccessTools.Property(trainDock, "IsIdle");
		_dockTrainWorldPosProp = AccessTools.Property(trainDock, "TrainWorldPosition");
		_dockComputeSpeedMethod = AccessTools.Method(trainDock, "ComputeCurrentSpeed");
		_dockIsTargetingJunctionMethod = AccessTools.Method(trainDock, "IsTargetingJunction");
		_dockIsParkedAtJunctionMethod = AccessTools.Method(trainDock, "IsParkedAtJunction");

		_resolved = _routesField != null;
		return _resolved;
	}

	/// <summary>
	/// Reads all current Mon-O-Rail routes and their ordered station stops.
	/// </summary>
	public static List<RouteInfo> ReadRoutes() {
		List<RouteInfo> results = new();
		if (!EnsureResolved()) return results;

		try {
			if (_routesField.GetValue(null) is not IEnumerable routes) return results;

			foreach (object routeObj in routes) {
				RouteInfo info = ReadSingleRoute(routeObj);
				if (info != null && info.Stops.Count > 0) {
					results.Add(info);
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadRoutes failed: {ex.Message}");
		}

		return results;
	}

	private static RouteInfo ReadSingleRoute(object routeObj) {
		if (routeObj == null) return null;

		RouteInfo info = new() {
			RouteId = _routeIdProp != null ? Convert.ToInt64(_routeIdProp.GetValue(routeObj)) : 0L,
			Looping = _routeLoopingProp != null && Convert.ToBoolean(_routeLoopingProp.GetValue(routeObj)),
			TotalDistance = _routeTotalDistProp != null ? Convert.ToSingle(_routeTotalDistProp.GetValue(routeObj)) : 0f
		};

		if (_routeJunctionsProp?.GetValue(routeObj) is not IEnumerable junctions) return info;

		foreach (object rj in junctions) {
			StationStopInfo stop = ReadRouteStop(rj, info.Stops.Count);
			if (stop != null) info.Stops.Add(stop);
		}
		return info;
	}

	private static StationStopInfo ReadRouteStop(object rj, int fallbackIndex) {
		if (rj == null) return null;
		long refId = _rjRefIdField != null ? Convert.ToInt64(_rjRefIdField.GetValue(rj)) : 0L;
		object juncObj = _rjJunctionField?.GetValue(rj);
		if (juncObj is not Thing thing || !thing.IsAlive()) return null;

		long finalRefId = refId != 0L ? refId : thing.ReferenceId;
		return new StationStopInfo {
			ReferenceId = finalRefId,
			Name = ResolveThingLabel(thing, $"Station {finalRefId}"),
			WorldPosition = thing.transform.position,
			RouteJunctionIndex = _rjRouteIdxField != null ? Convert.ToInt32(_rjRouteIdxField.GetValue(rj)) : fallbackIndex,
			RouteDistance = _rjRouteDistField != null ? Convert.ToSingle(_rjRouteDistField.GetValue(rj)) : 0f,
			JunctionObject = juncObj
		};
	}

	private static string ResolveThingLabel(Thing thing, string fallback) {
		if (!string.IsNullOrWhiteSpace(thing.CustomName)) return thing.CustomName.Trim();
		if (!string.IsNullOrWhiteSpace(thing.DisplayName)) return thing.DisplayName.Trim();
		return fallback;
	}

	/// <summary>
	/// Reads all active Mon-O-Rail trains (TrainDocks) with their route ID, world position, speed, and destination.
	/// </summary>
	public static List<LiveTrainInfo> ReadLiveTrains() {
		List<LiveTrainInfo> results = new();
		if (!EnsureResolved() || _allNetworksField == null || _dockListField == null) return results;

		try {
			if (_allNetworksField.GetValue(null) is not IEnumerable networks) return results;
			HashSet<long> seenTrainIds = new();

			foreach (object net in networks) {
				CollectLiveTrainsFromNetwork(net, seenTrainIds, results);
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadLiveTrains failed: {ex.Message}");
		}

		return results;
	}

	private static void CollectLiveTrainsFromNetwork(object net, HashSet<long> seenTrainIds, List<LiveTrainInfo> results) {
		if (net == null || _dockListField.GetValue(net) is not IEnumerable docks) return;

		foreach (object dockObj in docks) {
			if (dockObj is not Thing dockThing || !dockThing.IsAlive()) continue;
			if (!seenTrainIds.Add(dockThing.ReferenceId)) continue;
			results.Add(ReadLiveTrain(dockObj, dockThing, net));
		}
	}

	private static LiveTrainInfo ReadLiveTrain(object dockObj, Thing dockThing, object fallbackNet) {
		object moveNet = _dockMovementNetProp?.GetValue(dockObj) ?? fallbackNet;
		long routeId = ResolveRouteId(moveNet);
		float speed = _dockComputeSpeedMethod != null
			? Mathf.Abs(Convert.ToSingle(_dockComputeSpeedMethod.Invoke(dockObj, null)))
			: 0f;
		int targetIdx = _dockTargetIdxProp != null ? Convert.ToInt32(_dockTargetIdxProp.GetValue(dockObj)) : -1;
		string targetName = _dockTargetNameProp?.GetValue(dockObj) as string ?? string.Empty;

		return new LiveTrainInfo {
			TrainId = dockThing.ReferenceId,
			TrainName = ResolveThingLabel(dockThing, "Train"),
			RouteId = routeId,
			WorldPosition = ResolveTrainWorldPosition(dockObj, dockThing),
			SpeedMetersPerSec = speed,
			TargetJunctionIndex = targetIdx,
			TargetStationName = targetName
		};
	}

	private static long ResolveRouteId(object moveNet) {
		if (moveNet == null || _getRouteMethod == null || _routeIdProp == null) return 0L;
		object routeObj = _getRouteMethod.Invoke(null, new[] { moveNet });
		return routeObj != null ? Convert.ToInt64(_routeIdProp.GetValue(routeObj)) : 0L;
	}

	private static Vector3 ResolveTrainWorldPosition(object dockObj, Thing dockThing) {
		// TrainDock itself stays static at the dock structure; the moving train's actual
		// world position is tracked in TrainDock.TrainWorldPosition (network-synced).
		if (_dockTrainWorldPosProp != null
			&& _dockTrainWorldPosProp.GetValue(dockObj) is Vector3 livePos
			&& livePos.sqrMagnitude > 0.001f) {
			return livePos;
		}
		return dockThing.transform.position;
	}

	/// <summary>
	/// Returns true when a cached Mon-O-Rail <c>ITrainJunction</c> object is non-null and has not been
	/// destroyed by Unity or marked <see cref="Thing.BeingDestroyed"/>.
	/// </summary>
	public static bool IsJunctionAlive(object junctionObject) => ThingLifetime.IsAlive(junctionObject);

	/// <summary>
	/// Queries live inbound/boarding trains for the given watched stations using Mon-O-Rail's own
	/// <c>TrainDock.IsTargetingJunction</c>, <c>IsParkedAtJunction</c>, <c>IsIdle</c>, and native
	/// <c>LogicType(224)</c> track-following ETA, matching Mon-O-Rail's built-in ETA screens.
	/// </summary>
	public static List<InboundArrivalInfo> ReadInboundArrivals(IReadOnlyDictionary<long, object> watchedJunctions) {
		List<InboundArrivalInfo> results = new();
		if (watchedJunctions == null || watchedJunctions.Count == 0 || !CanReadArrivals()) return results;

		try {
			if (_allNetworksField.GetValue(null) is not IEnumerable networks) return results;
			HashSet<long> seenTrainIds = new();
			object[] juncArgs = new object[1];

			foreach (object net in networks) {
				CollectArrivalsFromNetwork(net, watchedJunctions, seenTrainIds, juncArgs, results);
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadInboundArrivals failed: {ex.Message}");
		}

		return results;
	}

	private static bool CanReadArrivals() =>
		EnsureResolved()
		&& _allNetworksField != null
		&& _dockListField != null
		&& _dockIsTargetingJunctionMethod != null
		&& _dockIsParkedAtJunctionMethod != null;

	private static void CollectArrivalsFromNetwork(
		object net,
		IReadOnlyDictionary<long, object> watchedJunctions,
		HashSet<long> seenTrainIds,
		object[] juncArgs,
		List<InboundArrivalInfo> results
	) {
		if (net == null || _dockListField.GetValue(net) is not IEnumerable docks) return;

		foreach (object dockObj in docks) {
			if (dockObj is not Device dockDevice || !dockDevice.IsAlive()) continue;
			if (!seenTrainIds.Add(dockDevice.ReferenceId)) continue;
			CollectArrivalsForDock(dockObj, dockDevice, watchedJunctions, juncArgs, results);
		}
	}

	private static void CollectArrivalsForDock(
		object dockObj,
		Device dockDevice,
		IReadOnlyDictionary<long, object> watchedJunctions,
		object[] juncArgs,
		List<InboundArrivalInfo> results
	) {
		double etaSec = dockDevice.GetLogicValue(TrainEtaLogicType);
		bool isIdle = _dockIsIdleProp != null && Convert.ToBoolean(_dockIsIdleProp.GetValue(dockObj));
		string trainName = ResolveThingLabel(dockDevice, "Train");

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
		List<InboundArrivalInfo> results
	) {
		if (!IsJunctionAlive(junction)) return;
		juncArgs[0] = junction;
		if (!Convert.ToBoolean(_dockIsTargetingJunctionMethod.Invoke(dockObj, juncArgs))) return;

		bool isParked = Convert.ToBoolean(_dockIsParkedAtJunctionMethod.Invoke(dockObj, juncArgs));
		if ((etaSec <= 0.1 || isIdle) && isParked) {
			results.Add(new InboundArrivalInfo {
				StationReferenceId = stationId,
				TrainId = dockDevice.ReferenceId,
				TrainName = trainName,
				EtaSeconds = 0.0,
				IsBoarding = true
			});
		} else if (etaSec > 0.1 && (!isParked || etaSec >= 45.0)) {
			results.Add(new InboundArrivalInfo {
				StationReferenceId = stationId,
				TrainId = dockDevice.ReferenceId,
				TrainName = trainName,
				EtaSeconds = etaSec,
				IsBoarding = false
			});
		}
	}
}
