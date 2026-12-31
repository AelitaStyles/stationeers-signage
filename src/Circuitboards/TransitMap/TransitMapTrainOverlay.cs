// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Signage.Compat;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.Circuitboards;

/// <summary>
/// Manages pooled live Mon-O-Rail train marker sprites, target node resolution, and smooth
/// schematic interpolation for <see cref="TransitMapCircuitboard"/>.
/// </summary>
internal sealed class TransitMapTrainOverlay {
	private RectTransform _overlay;
	private readonly List<RectTransform> _dotPool = new();
	private readonly List<Vector2> _targetPos = new();
	private readonly List<float> _targetAngle = new();

	/// <summary>Destroys the shared procedural train marker texture and sprite on plugin shutdown.</summary>
	public static void ClearStaticResources() => TrainMarkerSpriteCache.Clear();

	/// <summary>Attaches this overlay controller to its stage container.</summary>
	public void Bind(RectTransform overlay) => _overlay = overlay;

	/// <summary>Clears all pooled marker widgets and interpolation targets on map redraw.</summary>
	public void Clear() {
		if (_overlay != null) UiPrimitives.ClearChildren(_overlay);
		_dotPool.Clear();
		_targetPos.Clear();
		_targetAngle.Clear();
	}

	/// <summary>Smoothly glides active train markers toward their latest polled schematic positions and headings.</summary>
	public void GlideMarkers(float deltaTime) {
		float glide = 1f - Mathf.Exp(-10f * Mathf.Min(deltaTime, 0.05f));
		for (int i = 0; i < _dotPool.Count && i < _targetPos.Count; i++) {
			RectTransform rt = _dotPool[i];
			if (rt == null || !rt.gameObject.activeSelf) continue;
			Vector2 next = Vector2.Lerp(rt.anchorMin, _targetPos[i], glide);
			rt.anchorMin = next;
			rt.anchorMax = next;
			if (i < _targetAngle.Count) {
				Quaternion targetRot = Quaternion.Euler(0f, 0f, _targetAngle[i]);
				rt.localRotation = Quaternion.Slerp(rt.localRotation, targetRot, glide);
			}
		}
	}

	/// <summary>
	/// Polls live trains and updates marker pool targets along the schematic lines.
	/// </summary>
	public void UpdateDots(
		IReadOnlyList<MonorailTopologyReader.RouteInfo> cachedRoutes,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey,
		Dictionary<string, string> stopNameToNodeKey,
		Vector2 viewportSize
	) {
		if (_overlay == null || nodeNormPos.Count == 0) return;

		List<MonorailTopologyReader.LiveTrainInfo> trains = MonorailTopologyReader.ReadLiveTrains();
		int activeDots = 0;

		for (int i = 0; i < trains.Count; i++) {
			MonorailTopologyReader.LiveTrainInfo train = trains[i];
			if (!TryResolveTrainTargetNode(train, cachedRoutes, nodeNormPos, stopIdToNodeKey, stopNameToNodeKey, out var route, out string destKey, out Vector2 destPos)) {
				continue;
			}

			Vector2 dotPos = InterpolateTrainPosition(train, route, destKey, destPos, nodeNormPos, stopIdToNodeKey);
			ComputeHeading(dotPos, destPos, viewportSize, out bool hasHeading, out float angleDeg);
			AssignDotSlot(activeDots, dotPos, hasHeading, angleDeg);
			activeDots++;
		}

		DeactivateExcessDots(activeDots);
	}

	private static void ComputeHeading(Vector2 dotPos, Vector2 destPos, Vector2 viewportSize, out bool hasHeading, out float angleDeg) {
		Vector2 headingDelta = new(
			(destPos.x - dotPos.x) * Mathf.Max(1f, viewportSize.x),
			(destPos.y - dotPos.y) * Mathf.Max(1f, viewportSize.y)
		);
		hasHeading = headingDelta.sqrMagnitude > 0.25f;
		angleDeg = hasHeading ? Mathf.Atan2(headingDelta.y, headingDelta.x) * Mathf.Rad2Deg : 0f;
	}

	private void AssignDotSlot(int slotIndex, Vector2 dotPos, bool hasHeading, float angleDeg) {
		RectTransform rt;
		bool freshlyActivated = false;

		if (slotIndex < _dotPool.Count) {
			rt = _dotPool[slotIndex];
			if (!rt.gameObject.activeSelf) {
				rt.gameObject.SetActive(true);
				freshlyActivated = true;
			}
			_targetPos[slotIndex] = dotPos;
			if (hasHeading) _targetAngle[slotIndex] = angleDeg;
		} else {
			rt = CreateTrainDot(slotIndex);
			_dotPool.Add(rt);
			_targetPos.Add(dotPos);
			_targetAngle.Add(angleDeg);
			freshlyActivated = true;
		}

		if (freshlyActivated) {
			rt.anchorMin = dotPos;
			rt.anchorMax = dotPos;
			rt.localRotation = Quaternion.Euler(0f, 0f, _targetAngle[slotIndex]);
		}
	}

	private RectTransform CreateTrainDot(int index) {
		Sprite markerSprite = TrainMarkerSpriteCache.GetOrCreate();
		GameObject dot = UiPrimitives.CreateChild(_overlay, $"TrainDot_{index}", typeof(RectTransform), typeof(Image));
		RectTransform rt = dot.GetComponent<RectTransform>();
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
		return rt;
	}

	private void DeactivateExcessDots(int activeDots) {
		for (int i = activeDots; i < _dotPool.Count; i++) {
			if (_dotPool[i] != null && _dotPool[i].gameObject.activeSelf) {
				_dotPool[i].gameObject.SetActive(false);
			}
		}
	}

	private static bool TryResolveTrainTargetNode(
		MonorailTopologyReader.LiveTrainInfo train,
		IReadOnlyList<MonorailTopologyReader.RouteInfo> cachedRoutes,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey,
		Dictionary<string, string> stopNameToNodeKey,
		out MonorailTopologyReader.RouteInfo route,
		out string destKey,
		out Vector2 destPos
	) {
		route = cachedRoutes.FirstOrDefault(r => r.RouteId == train.RouteId);
		if (route == null && train.TargetStationReferenceId != 0L) {
			route = cachedRoutes.FirstOrDefault(r => r.Stops.Any(s => s.ReferenceId == train.TargetStationReferenceId));
		}
		destKey = null;
		destPos = Vector2.zero;

		if (TryMatchByTargetReferenceId(train, nodeNormPos, stopIdToNodeKey, out destKey, out destPos)) return true;
		if (TryMatchByStationName(train, nodeNormPos, stopNameToNodeKey, out destKey, out destPos)) return true;
		return TryMatchNearestStop(train, route, nodeNormPos, stopIdToNodeKey, out destKey, out destPos);
	}

	private static bool TryMatchByTargetReferenceId(
		MonorailTopologyReader.LiveTrainInfo train,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey,
		out string destKey,
		out Vector2 destPos
	) {
		destKey = null;
		destPos = Vector2.zero;
		if (train.TargetStationReferenceId != 0L
			&& stopIdToNodeKey.TryGetValue(train.TargetStationReferenceId, out string keyByRef)
			&& nodeNormPos.TryGetValue(keyByRef, out Vector2 posByRef)) {
			destKey = keyByRef;
			destPos = posByRef;
			return true;
		}
		return false;
	}

	private static bool TryMatchByStationName(
		MonorailTopologyReader.LiveTrainInfo train,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<string, string> stopNameToNodeKey,
		out string destKey,
		out Vector2 destPos
	) {
		destKey = null;
		destPos = Vector2.zero;
		if (!string.IsNullOrWhiteSpace(train.TargetStationName)
			&& stopNameToNodeKey.TryGetValue(train.TargetStationName, out string keyByName)
			&& nodeNormPos.TryGetValue(keyByName, out Vector2 posByName)) {
			destKey = keyByName;
			destPos = posByName;
			return true;
		}
		return false;
	}

	private static bool TryMatchNearestStop(
		MonorailTopologyReader.LiveTrainInfo train,
		MonorailTopologyReader.RouteInfo route,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey,
		out string destKey,
		out Vector2 destPos
	) {
		destKey = null;
		destPos = Vector2.zero;
		if (route == null) return false;

		float bestDist = float.MaxValue;
		foreach (var s in route.Stops) {
			if (!stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !nodeNormPos.TryGetValue(k, out Vector2 p)) {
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

	private static Vector2 InterpolateTrainPosition(
		MonorailTopologyReader.LiveTrainInfo train,
		MonorailTopologyReader.RouteInfo route,
		string destKey,
		Vector2 destPos,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey
	) {
		if (route == null || route.Stops.Count < 2) return destPos;

		FindSegmentEndpoints(train, route, destKey, nodeNormPos, stopIdToNodeKey, out var destStop, out var otherStop, out float bestOtherDist);
		if (destStop == null || otherStop == null
			|| !stopIdToNodeKey.TryGetValue(otherStop.ReferenceId, out string otherKey)
			|| !nodeNormPos.TryGetValue(otherKey, out Vector2 otherPos)) {
			return destPos;
		}

		float distToDest = Vector3.Distance(train.WorldPosition, destStop.WorldPosition);
		if (IsDockedAtStop(train.SpeedMetersPerSec, distToDest)) return destPos;
		if (IsDockedAtStop(train.SpeedMetersPerSec, bestOtherDist)) return otherPos;

		float total = bestOtherDist + distToDest;
		if (total < 0.01f) return destPos;

		return Vector2.Lerp(otherPos, destPos, Mathf.Clamp01(bestOtherDist / total));
	}

	private static void FindSegmentEndpoints(
		MonorailTopologyReader.LiveTrainInfo train,
		MonorailTopologyReader.RouteInfo route,
		string destKey,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<long, string> stopIdToNodeKey,
		out MonorailTopologyReader.StationStopInfo destStop,
		out MonorailTopologyReader.StationStopInfo otherStop,
		out float bestOtherDist
	) {
		destStop = null;
		otherStop = null;
		bestOtherDist = float.MaxValue;
		float bestDestDist = float.MaxValue;

		foreach (var s in route.Stops) {
			if (!stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !nodeNormPos.ContainsKey(k)) {
				continue;
			}
			float d = Vector3.Distance(train.WorldPosition, s.WorldPosition);
			if (k == destKey) {
				if (d < bestDestDist) {
					bestDestDist = d;
					destStop = s;
				}
			} else if (d < bestOtherDist) {
				bestOtherDist = d;
				otherStop = s;
			}
		}
	}

	private static bool IsDockedAtStop(float speedMetersPerSec, float dist) =>
		dist <= 6f || (speedMetersPerSec < 0.25f && dist <= 14f);
}

/// <summary>Caches the shared procedural train marker texture and sprite for <see cref="TransitMapTrainOverlay"/>.</summary>
internal static class TrainMarkerSpriteCache {
	private static Texture2D _texture;
	private static Sprite _sprite;

	/// <summary>Destroys the cached procedural train marker sprite and backing texture.</summary>
	internal static void Clear() {
		if (_sprite != null) {
			Object.Destroy(_sprite);
			_sprite = null;
		}
		if (_texture != null) {
			Object.Destroy(_texture);
			_texture = null;
		}
	}

	/// <summary>
	/// Generates a crisp anti-aliased flat-rear pointy-nosed pentagon sprite pointing along <c>+X</c>
	/// for live Mon-O-Rail train markers.
	/// </summary>
	internal static Sprite GetOrCreate() {
		if (_sprite != null) return _sprite;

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
				float distY = fx <= shoulderX
					? halfH - ay
					: (halfH * (1f - (fx - shoulderX) / (noseX - shoulderX)) - ay) * 0.83f;
				float signedDist = Mathf.Min(distXLeft, distY);
				byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt((signedDist + 0.75f) * 255f), 0, 255);
				pixels[row + x] = new Color32(255, 255, 255, alpha);
			}
		}

		_texture = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true) {
			name = "Signage_TrainMarkerTex",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear,
			hideFlags = HideFlags.HideAndDontSave
		};
		_texture.SetPixels32(pixels);
		_texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);

		_sprite = Sprite.Create(_texture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
		_sprite.name = "Signage_TrainMarkerSprite";
		_sprite.hideFlags = HideFlags.HideAndDontSave;
		return _sprite;
	}
}
