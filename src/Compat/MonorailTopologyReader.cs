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
		public long ReferenceId;
		public string Name = string.Empty;
		public Vector3 WorldPosition;
		public int RouteJunctionIndex;
		public float RouteDistance;
		/// <summary>Underlying Mon-O-Rail <c>ITrainJunction</c> object for native targeting/parked queries.</summary>
		public object JunctionObject;
	}

	/// <summary>
	/// Live inbound train arrival estimate for a specific Mon-O-Rail station stop.
	/// </summary>
	public sealed class InboundArrivalInfo {
		public long StationReferenceId;
		public long TrainId;
		public string TrainName = string.Empty;
		public double EtaSeconds;
		public bool IsBoarding;
	}

	/// <summary>
	/// Snapshot of a configured Mon-O-Rail route and its ordered station stops.
	/// </summary>
	public sealed class RouteInfo {
		public long RouteId;
		public bool Looping;
		public float TotalDistance;
		public readonly List<StationStopInfo> Stops = new();
	}

	/// <summary>
	/// Live world position, speed, and destination telemetry for an active Mon-O-Rail train consist.
	/// </summary>
	public sealed class LiveTrainInfo {
		public long TrainId;
		public string TrainName = string.Empty;
		public long RouteId;
		public Vector3 WorldPosition;
		public float SpeedMetersPerSec;
		public int TargetJunctionIndex;
		public string TargetStationName = string.Empty;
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

	private static bool EnsureResolved() {
		if (_resolved) return true;
		if (!MonorailCompat.IsInstalled) return false;

		Type routeMgr = AccessTools.TypeByName("TrainMod.TrainRouteManager");
		Type trainNet = AccessTools.TypeByName("TrainMod.TrainNetwork");
		Type trainRoute = AccessTools.TypeByName("TrainMod.TrainRoute");
		Type routeJunc = AccessTools.TypeByName("TrainMod.TrainRouteJunction");
		Type trainDock = AccessTools.TypeByName("TrainMod.TrainDock");

		if (routeMgr == null || trainNet == null || trainRoute == null || routeJunc == null || trainDock == null) {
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
				if (routeObj == null) continue;
				RouteInfo info = new() {
					RouteId = _routeIdProp != null ? Convert.ToInt64(_routeIdProp.GetValue(routeObj)) : 0L,
					Looping = _routeLoopingProp != null && Convert.ToBoolean(_routeLoopingProp.GetValue(routeObj)),
					TotalDistance = _routeTotalDistProp != null ? Convert.ToSingle(_routeTotalDistProp.GetValue(routeObj)) : 0f
				};

				if (_routeJunctionsProp?.GetValue(routeObj) is IEnumerable junctions) {
					foreach (object rj in junctions) {
						if (rj == null) continue;
						long refId = _rjRefIdField != null ? Convert.ToInt64(_rjRefIdField.GetValue(rj)) : 0L;
						object juncObj = _rjJunctionField?.GetValue(rj);
						Thing thing = juncObj as Thing;
						if (thing == null || thing.BeingDestroyed) continue;

						string name = !string.IsNullOrWhiteSpace(thing.CustomName)
							? thing.CustomName
							: (!string.IsNullOrWhiteSpace(thing.DisplayName) ? thing.DisplayName : $"Station {refId}");

						info.Stops.Add(new StationStopInfo {
							ReferenceId = refId != 0L ? refId : thing.ReferenceId,
							Name = name,
							WorldPosition = thing.transform.position,
							RouteJunctionIndex = _rjRouteIdxField != null ? Convert.ToInt32(_rjRouteIdxField.GetValue(rj)) : info.Stops.Count,
							RouteDistance = _rjRouteDistField != null ? Convert.ToSingle(_rjRouteDistField.GetValue(rj)) : 0f,
							JunctionObject = juncObj
						});
					}
				}

				if (info.Stops.Count > 0) {
					results.Add(info);
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadRoutes failed: {ex.Message}");
		}

		return results;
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
				if (net == null) continue;
				if (_dockListField.GetValue(net) is not IEnumerable docks) continue;

				foreach (object dockObj in docks) {
					if (dockObj is not Thing dockThing || dockThing == null || dockThing.BeingDestroyed) continue;
					if (!seenTrainIds.Add(dockThing.ReferenceId)) continue;

					object moveNet = _dockMovementNetProp?.GetValue(dockObj) ?? net;
					long routeId = 0L;
					if (moveNet != null && _getRouteMethod != null) {
						object routeObj = _getRouteMethod.Invoke(null, new[] { moveNet });
						if (routeObj != null && _routeIdProp != null) {
							routeId = Convert.ToInt64(_routeIdProp.GetValue(routeObj));
						}
					}

					float speed = 0f;
					if (_dockComputeSpeedMethod != null) {
						speed = Mathf.Abs(Convert.ToSingle(_dockComputeSpeedMethod.Invoke(dockObj, null)));
					}

					int targetIdx = _dockTargetIdxProp != null ? Convert.ToInt32(_dockTargetIdxProp.GetValue(dockObj)) : -1;
					string targetName = _dockTargetNameProp?.GetValue(dockObj) as string ?? string.Empty;

					// TrainDock itself stays static at the dock structure; the moving train's actual
					// world position is tracked in TrainDock.TrainWorldPosition (network-synced).
					Vector3 worldPos = dockThing.transform.position;
					if (_dockTrainWorldPosProp != null && _dockTrainWorldPosProp.GetValue(dockObj) is Vector3 livePos && livePos.sqrMagnitude > 0.001f) {
						worldPos = livePos;
					}

					results.Add(new LiveTrainInfo {
						TrainId = dockThing.ReferenceId,
						TrainName = !string.IsNullOrWhiteSpace(dockThing.CustomName) ? dockThing.CustomName : dockThing.DisplayName,
						RouteId = routeId,
						WorldPosition = worldPos,
						SpeedMetersPerSec = speed,
						TargetJunctionIndex = targetIdx,
						TargetStationName = targetName
					});
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadLiveTrains failed: {ex.Message}");
		}

		return results;
	}

	/// <summary>
	/// Returns true when a cached Mon-O-Rail <c>ITrainJunction</c> object is non-null and has not been
	/// destroyed by Unity or marked <see cref="Thing.BeingDestroyed"/>.
	/// </summary>
	public static bool IsJunctionAlive(object junctionObject) {
		if (junctionObject == null) return false;
		if (junctionObject is UnityEngine.Object unityObj && unityObj == null) return false;
		if (junctionObject is Thing thing && thing.BeingDestroyed) return false;
		return true;
	}

	/// <summary>
	/// Queries live inbound/boarding trains for the given watched stations using Mon-O-Rail's own
	/// <c>TrainDock.IsTargetingJunction</c>, <c>IsParkedAtJunction</c>, <c>IsIdle</c>, and native
	/// <c>LogicType(224)</c> track-following ETA — matching Mon-O-Rail's built-in ETA screens.
	/// </summary>
	public static List<InboundArrivalInfo> ReadInboundArrivals(IReadOnlyDictionary<long, object> watchedJunctions) {
		List<InboundArrivalInfo> results = new();
		if (watchedJunctions == null || watchedJunctions.Count == 0) return results;
		if (!EnsureResolved() || _allNetworksField == null || _dockListField == null) return results;
		if (_dockIsTargetingJunctionMethod == null || _dockIsParkedAtJunctionMethod == null) return results;

		try {
			if (_allNetworksField.GetValue(null) is not IEnumerable networks) return results;
			HashSet<long> seenTrainIds = new();
			object[] juncArgs = new object[1];

			foreach (object net in networks) {
				if (net == null) continue;
				if (_dockListField.GetValue(net) is not IEnumerable docks) continue;

				foreach (object dockObj in docks) {
					if (dockObj is not Device dockDevice || dockDevice == null || dockDevice.BeingDestroyed) continue;
					if (!seenTrainIds.Add(dockDevice.ReferenceId)) continue;

					double etaSec = dockDevice.GetLogicValue(TrainEtaLogicType);
					bool isIdle = _dockIsIdleProp != null && Convert.ToBoolean(_dockIsIdleProp.GetValue(dockObj));
					string trainName = !string.IsNullOrWhiteSpace(dockDevice.CustomName)
						? dockDevice.CustomName.Trim()
						: (!string.IsNullOrWhiteSpace(dockDevice.DisplayName) ? dockDevice.DisplayName.Trim() : "Train");

					foreach (var kv in watchedJunctions) {
						object juncObj = kv.Value;
						if (!IsJunctionAlive(juncObj)) continue;

						juncArgs[0] = juncObj;
						if (!Convert.ToBoolean(_dockIsTargetingJunctionMethod.Invoke(dockObj, juncArgs))) {
							continue;
						}

						bool isParked = Convert.ToBoolean(_dockIsParkedAtJunctionMethod.Invoke(dockObj, juncArgs));
						if ((etaSec <= 0.1 || isIdle) && isParked) {
							results.Add(new InboundArrivalInfo {
								StationReferenceId = kv.Key,
								TrainId = dockDevice.ReferenceId,
								TrainName = trainName,
								EtaSeconds = 0.0,
								IsBoarding = true
							});
						} else if (etaSec > 0.1 && (!isParked || etaSec >= 45.0)) {
							results.Add(new InboundArrivalInfo {
								StationReferenceId = kv.Key,
								TrainId = dockDevice.ReferenceId,
								TrainName = trainName,
								EtaSeconds = etaSec,
								IsBoarding = false
							});
						}
					}
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"MonorailTopologyReader.ReadInboundArrivals failed: {ex.Message}");
		}

		return results;
	}
}
