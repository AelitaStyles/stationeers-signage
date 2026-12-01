// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using UnityEngine;

namespace Signage.Paint;

/// <summary>
/// Implemented by photoluminescent surfaces (signs and tape strips) ticked by <see cref="PhosphorSimulationManager"/>.
/// </summary>
public interface IPhosphorSurface {
	bool IsSurfaceAlive { get; }
	Vector3 WorldPosition { get; }
	bool IsReadyToStep(float now);
	void DeferNextStep(float nextTime);
	void StepPhosphor(float now, float invGameHourSec, float solarIntensity, Vector3 sunDir, PhosphorSimulationManager.CachedLight[] lights);
}

/// <summary>
/// Centralised light cache and budgeted round-robin ticker for all photoluminescent signs and tape strips.
/// Keeps large bases with hundreds of glowing surfaces under ~0.1 ms per frame.
/// </summary>
public sealed class PhosphorSimulationManager : MonoBehaviour {
	private const float LightCacheRefreshSeconds = 3.0f;
	private const float ActiveRadiusSq = 45f * 45f;
	private const int MaxSurfacesPerFrame = 20;

	/// <summary>
	/// Lightweight snapshot of a scene point or spot light used for phosphor charging calculations.
	/// </summary>
	public struct CachedLight {
		public Vector3 Position;
		public Vector3 Forward;
		public float RangeSq;
		public float InvRange;
		public float Intensity;
		public float SpotCosThreshold; // <= -1f for point lights
	}

	private static PhosphorSimulationManager _instance;
	private static readonly List<IPhosphorSurface> ActiveSurfaces = new();
	private static CachedLight[] _lights = System.Array.Empty<CachedLight>();
	private static float _nextLightRefresh;
	private static int _roundRobinCursor;

	/// <summary>
	/// Registers a photoluminescent surface for periodic light sampling and glow decay.
	/// </summary>
	public static void Register(IPhosphorSurface surface) {
		if (GameManager.IsBatchMode || surface == null) return;
		EnsureInstance();
		if (!ActiveSurfaces.Contains(surface)) {
			ActiveSurfaces.Add(surface);
		}
	}

	/// <summary>
	/// Removes a surface from the simulation ticker.
	/// </summary>
	public static void Unregister(IPhosphorSurface surface) {
		if (surface != null) {
			ActiveSurfaces.Remove(surface);
		}
	}

	/// <summary>
	/// Clears registered surfaces and cached lights on world unload.
	/// </summary>
	internal static void ClearSessionState() {
		ActiveSurfaces.Clear();
		_lights = System.Array.Empty<CachedLight>();
		_nextLightRefresh = 0f;
		_roundRobinCursor = 0;
	}

	/// <summary>
	/// Clears session state and destroys the persistent runner GameObject on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		ClearSessionState();
		if (_instance != null) {
			PhosphorSimulationManager runner = _instance;
			_instance = null;
			Destroy(runner.gameObject);
		}
	}

	/// <summary>
	/// Returns the cached array of active non-directional scene lights, refreshing every few seconds.
	/// </summary>
	public static CachedLight[] GetCachedLights() {
		float now = Time.time;
		if (now >= _nextLightRefresh) {
			_nextLightRefresh = now + LightCacheRefreshSeconds;
			RefreshLights();
		}
		return _lights;
	}

	private static void EnsureInstance() {
		if (_instance != null) return;
		GameObject go = new GameObject("Signage_PhosphorSimulation");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<PhosphorSimulationManager>();
	}

	private static void RefreshLights() {
		Light[] sceneLights = FindObjectsOfType<Light>();
		if (sceneLights == null || sceneLights.Length == 0) {
			_lights = System.Array.Empty<CachedLight>();
			return;
		}

		List<CachedLight> list = new(sceneLights.Length);
		for (int i = 0; i < sceneLights.Length; i++) {
			Light light = sceneLights[i];
			if (light == null || !light.enabled || !light.gameObject.activeInHierarchy || light.type == LightType.Directional || light.intensity <= 0.05f || light.range <= 0.1f) {
				continue;
			}
			float spotCos = light.type == LightType.Spot
				? Mathf.Cos(light.spotAngle * 0.65f * Mathf.Deg2Rad)
				: -2f;
			list.Add(new CachedLight {
				Position = light.transform.position,
				Forward = light.transform.forward,
				RangeSq = light.range * light.range,
				InvRange = 1f / light.range,
				Intensity = light.intensity,
				SpotCosThreshold = spotCos
			});
		}
		_lights = list.ToArray();
	}

	private void Update() {
		if (GameManager.IsBatchMode || ActiveSurfaces.Count == 0) return;

		Camera cam = Camera.main;
		Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
		bool hasCam = cam != null;

		CachedLight[] lights = GetCachedLights();
		float now = Time.time;
		float daySeconds = Mathf.Max(60f, OrbitalSimulation.GetDayLengthSeconds());
		float invGameHourSec = 24f / daySeconds;
		float solarIntensity = OrbitalSimulation.SolarIntensity;
		Vector3 sunDir = solarIntensity > 0.05f ? OrbitalSimulation.WorldSunVector.normalized : Vector3.up;

		int budget = Mathf.Min(MaxSurfacesPerFrame, ActiveSurfaces.Count);
		for (int n = 0; n < budget; n++) {
			if (ActiveSurfaces.Count == 0) break;
			if (_roundRobinCursor >= ActiveSurfaces.Count) _roundRobinCursor = 0;

			IPhosphorSurface surface = ActiveSurfaces[_roundRobinCursor];
			if (surface == null || !surface.IsSurfaceAlive) {
				ActiveSurfaces.RemoveAt(_roundRobinCursor);
				continue;
			}
			_roundRobinCursor++;

			if (!surface.IsReadyToStep(now)) continue;

			if (hasCam && (surface.WorldPosition - camPos).sqrMagnitude > ActiveRadiusSq) {
				surface.DeferNextStep(now + 2.5f);
				continue;
			}

			surface.StepPhosphor(now, invGameHourSec, solarIntensity, sunDir, lights);
		}
	}
}
