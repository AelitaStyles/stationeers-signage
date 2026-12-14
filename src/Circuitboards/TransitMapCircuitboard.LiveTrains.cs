// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Signage.Compat;
using Stationeers.UiKit;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Live train marker polling, target node resolution, and smooth schematic interpolation for
/// <see cref="TransitMapCircuitboard"/>.
/// </summary>
public sealed partial class TransitMapCircuitboard {
	private void Update() {
		if (!IsScreenVisibleToPlayer()) return;

		// Smoothly glide active train markers toward their latest polled schematic coordinates and headings.
		float glide = 1f - Mathf.Exp(-10f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
		for (int i = 0; i < _trainDotPool.Count && i < _trainTargetPos.Count; i++) {
			RectTransform rt = _trainDotPool[i];
			if (rt == null || !rt.gameObject.activeSelf) continue;
			Vector2 next = Vector2.Lerp(rt.anchorMin, _trainTargetPos[i], glide);
			rt.anchorMin = next;
			rt.anchorMax = next;
			if (i < _trainTargetAngle.Count) {
				Quaternion targetRot = Quaternion.Euler(0f, 0f, _trainTargetAngle[i]);
				rt.localRotation = Quaternion.Slerp(rt.localRotation, targetRot, glide);
			}
		}

		if (Time.unscaledTime < _nextTrainPollTime) return;
		_nextTrainPollTime = Time.unscaledTime + TrainPollInterval;

		// Mon-O-Rail rebuilds TrainRouteManager.Routes after DeserializeSave, so hydrate
		// automatically on the first visible poll once routes become available.
		if (_cachedRoutes.Count == 0) {
			var routes = MonorailTopologyReader.ReadRoutes();
			if (routes.Count > 0) {
				RefreshTopologyAndRedraw();
				return;
			}
		}

		UpdateLiveTrainDots();
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowConfigPage(editLine: false);
			if (_cachedRoutes.Count == 0) {
				RefreshTopologyAndRedraw();
			}
			RebuildConfigList();
		}
	}

	/// <summary>
	/// Renders live train pips along the schematic lines for trains operating on this map's routes.
	/// </summary>
	private void UpdateLiveTrainDots() {
		if (_trainDotOverlay == null || _nodeNormPos.Count == 0) return;

		List<MonorailTopologyReader.LiveTrainInfo> trains = MonorailTopologyReader.ReadLiveTrains();
		int activeDots = 0;

		for (int i = 0; i < trains.Count; i++) {
			var train = trains[i];
			if (!TryResolveTrainTargetNode(train, out var route, out string destKey, out Vector2 destPos)) {
				continue;
			}

			Vector2 dotPos = InterpolateTrainPosition(train, route, destKey, destPos);
			Vector2 headingDelta = new(
				(destPos.x - dotPos.x) * Mathf.Max(1f, _lastViewportSize.x),
				(destPos.y - dotPos.y) * Mathf.Max(1f, _lastViewportSize.y)
			);
			bool hasHeading = headingDelta.sqrMagnitude > 0.25f;
			float angleDeg = hasHeading ? Mathf.Atan2(headingDelta.y, headingDelta.x) * Mathf.Rad2Deg : 0f;

			RectTransform rt;
			bool freshlyActivated = false;
			if (activeDots < _trainDotPool.Count) {
				rt = _trainDotPool[activeDots];
				if (!rt.gameObject.activeSelf) {
					rt.gameObject.SetActive(true);
					freshlyActivated = true;
				}
				_trainTargetPos[activeDots] = dotPos;
				if (hasHeading) {
					_trainTargetAngle[activeDots] = angleDeg;
				}
			} else {
				Sprite markerSprite = GetOrCreateTrainMarkerSprite();
				GameObject dot = UiPrimitives.CreateChild(_trainDotOverlay, $"TrainDot_{activeDots}", typeof(RectTransform), typeof(Image));
				rt = dot.GetComponent<RectTransform>();
				rt.pivot = new Vector2(0.5f, 0.5f);
				rt.anchoredPosition = Vector2.zero;
				rt.sizeDelta = new Vector2(22f, 13f);
				Image casing = dot.GetComponent<Image>();
				casing.sprite = markerSprite;
				casing.color = ScreenTheme.TextDark;
				casing.raycastTarget = false;

				GameObject coreGo = UiPrimitives.CreateChild(dot.transform, "Core", typeof(RectTransform), typeof(Image));
				UiPrimitives.StretchFull(coreGo.GetComponent<RectTransform>(), paddingX: 2.4f, paddingY: 1.8f);
				Image core = coreGo.GetComponent<Image>();
				core.sprite = markerSprite;
				core.color = Color.white;
				core.raycastTarget = false;

				_trainDotPool.Add(rt);
				_trainTargetPos.Add(dotPos);
				_trainTargetAngle.Add(angleDeg);
				freshlyActivated = true;
			}

			if (freshlyActivated) {
				rt.anchorMin = dotPos;
				rt.anchorMax = dotPos;
				rt.localRotation = Quaternion.Euler(0f, 0f, _trainTargetAngle[activeDots]);
			}
			activeDots++;
		}

		for (int i = activeDots; i < _trainDotPool.Count; i++) {
			if (_trainDotPool[i] != null && _trainDotPool[i].gameObject.activeSelf) {
				_trainDotPool[i].gameObject.SetActive(false);
			}
		}
	}

	/// <summary>
	/// Generates a crisp anti-aliased flat-rear pointy-nosed pentagon sprite pointing along <c>+X</c>
	/// for live Mon-O-Rail train markers.
	/// </summary>
	private static Sprite GetOrCreateTrainMarkerSprite() {
		if (_trainMarkerSprite != null) return _trainMarkerSprite;

		const int w = 64;
		const int h = 32;
		Color32[] pixels = new Color32[w * h];
		const float tailX = 2f;
		const float shoulderX = 41f;
		const float noseX = 62f;
		const float halfH = 14f;
		const float cy = (h - 1) * 0.5f;

		for (int y = 0; y < h; y++) {
			int row = y * w;
			float ay = Mathf.Abs(y - cy);
			for (int x = 0; x < w; x++) {
				float fx = x;
				float distXLeft = fx - tailX;
				float distY;
				if (fx <= shoulderX) {
					distY = halfH - ay;
				} else {
					float t = (fx - shoulderX) / (noseX - shoulderX);
					float allowedHalfH = halfH * (1f - t);
					// Scale by cos(nose angle) for uniform edge anti-aliasing along the tapered nose.
					distY = (allowedHalfH - ay) * 0.83f;
				}
				float signedDist = Mathf.Min(distXLeft, distY);
				byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt((signedDist + 0.75f) * 255f), 0, 255);
				pixels[row + x] = new Color32(255, 255, 255, alpha);
			}
		}

		_trainMarkerTexture = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true) {
			name = "Signage_TrainMarkerTex",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear
		};
		_trainMarkerTexture.SetPixels32(pixels);
		_trainMarkerTexture.Apply(updateMipmaps: true, makeNoLongerReadable: true);

		_trainMarkerSprite = Sprite.Create(_trainMarkerTexture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
		_trainMarkerSprite.name = "Signage_TrainMarkerSprite";
		return _trainMarkerSprite;
	}

	private bool TryResolveTrainTargetNode(
		MonorailTopologyReader.LiveTrainInfo train,
		out MonorailTopologyReader.RouteInfo route,
		out string destKey,
		out Vector2 destPos
	) {
		route = _cachedRoutes.FirstOrDefault(r => r.RouteId == train.RouteId);
		destKey = null;
		destPos = Vector2.zero;

		// 1. Primary: match by RouteJunctionIndex on the train's route (survives station renames).
		if (route != null && train.TargetJunctionIndex >= 0) {
			var targetStop = route.Stops.FirstOrDefault(s => s.RouteJunctionIndex == train.TargetJunctionIndex);
			if (targetStop != null
				&& _stopIdToNodeKey.TryGetValue(targetStop.ReferenceId, out string keyByIdx)
				&& _nodeNormPos.TryGetValue(keyByIdx, out Vector2 posByIdx)) {
				destKey = keyByIdx;
				destPos = posByIdx;
				return true;
			}
		}

		// 2. Fallback: match by TargetStationName.
		if (!string.IsNullOrWhiteSpace(train.TargetStationName)
			&& _stopNameToNodeKey.TryGetValue(train.TargetStationName, out string keyByName)
			&& _nodeNormPos.TryGetValue(keyByName, out Vector2 posByName)) {
			destKey = keyByName;
			destPos = posByName;
			return true;
		}

		// 3. Fallback for parked/idle trains on a visible route: anchor to nearest visible stop on that route.
		if (route != null) {
			float bestDist = float.MaxValue;
			foreach (var s in route.Stops) {
				if (!_stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !_nodeNormPos.TryGetValue(k, out Vector2 p)) {
					continue;
				}
				float d = Vector3.Distance(train.WorldPosition, s.WorldPosition);
				if (d < bestDist) {
					bestDist = d;
					destKey = k;
					destPos = p;
				}
			}
			return destKey != null;
		}

		return false;
	}

	private Vector2 InterpolateTrainPosition(
		MonorailTopologyReader.LiveTrainInfo train,
		MonorailTopologyReader.RouteInfo route,
		string destKey,
		Vector2 destPos
	) {
		if (route == null || route.Stops.Count < 2) return destPos;

		// Find the destination stop and the nearest OTHER stop on the route so progress smoothly
		// traverses 0..1 across the entire segment instead of snapping at the midpoint.
		MonorailTopologyReader.StationStopInfo destStop = null;
		MonorailTopologyReader.StationStopInfo otherStop = null;
		float bestOtherDist = float.MaxValue;

		foreach (var s in route.Stops) {
			if (!_stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !_nodeNormPos.ContainsKey(k)) {
				continue;
			}
			if (k == destKey) {
				if (destStop == null || Vector3.Distance(train.WorldPosition, s.WorldPosition) < Vector3.Distance(train.WorldPosition, destStop.WorldPosition)) {
					destStop = s;
				}
			} else {
				float d = Vector3.Distance(train.WorldPosition, s.WorldPosition);
				if (d < bestOtherDist) {
					bestOtherDist = d;
					otherStop = s;
				}
			}
		}

		if (destStop == null || otherStop == null
			|| !_stopIdToNodeKey.TryGetValue(otherStop.ReferenceId, out string otherKey)
			|| !_nodeNormPos.TryGetValue(otherKey, out Vector2 otherPos)) {
			return destPos;
		}

		float distToDest = Vector3.Distance(train.WorldPosition, destStop.WorldPosition);
		// Snap dead-centre onto the station roundel when the train is parked/docked at the platform
		// (the locomotive's world position can sit a few metres off the station's pivot).
		if (distToDest <= 6f || (train.SpeedMetersPerSec < 0.25f && distToDest <= 14f)) {
			return destPos;
		}
		if (bestOtherDist <= 6f || (train.SpeedMetersPerSec < 0.25f && bestOtherDist <= 14f)) {
			return otherPos;
		}

		float total = bestOtherDist + distToDest;
		if (total < 0.01f) return destPos;

		return Vector2.Lerp(otherPos, destPos, Mathf.Clamp01(bestOtherDist / total));
	}
}
