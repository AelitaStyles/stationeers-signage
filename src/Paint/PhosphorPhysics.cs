// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;

namespace Signage.Paint;

/// <summary>
/// Shared photoluminescent charging, bimolecular afterglow decay, and incident light sampling
/// used by both signs and marking tape.
/// </summary>
public static class PhosphorPhysics {
	private const float ChargeLuxThreshold = 0.12f;
	private const float MaxLux = 1.5f;
	private const float ChargeRateScale = 4.5f;
	private const float DecayConstant = 0.65f;
	private const float DarkFloor = 0.06f;

	/// <summary>
	/// Advances normalised phosphor charge [0..1] for one simulation step scaled to game hours.
	/// Charges exponentially under light and decays via bimolecular trap recombination in darkness.
	/// </summary>
	public static float StepCharge(float currentCharge, float lux, float gameHours) {
		if (lux > ChargeLuxThreshold) {
			float rate = Mathf.Clamp(lux, ChargeLuxThreshold, MaxLux) * ChargeRateScale;
			return 1f - (1f - currentCharge) * Mathf.Exp(-rate * gameHours);
		}

		float decayed = currentCharge / (1f + DecayConstant * currentCharge * gameHours);
		return Mathf.Max(DarkFloor, decayed);
	}

	/// <summary>
	/// Maps normalised charge [0..1] to an emission intensity multiplier.
	/// </summary>
	public static float ComputeEmissionIntensity(float charge, float maxIntensity) =>
		Mathf.Lerp(0.04f, maxIntensity, Mathf.Pow(Mathf.Clamp01(charge), 0.85f));

	/// <summary>
	/// Estimates incident light at samplePos from direct sunlight (raycasted against geometry)
	/// and cached point/spot lights. Pass checkFacing = true to cull lights behind surfaceNormal.
	/// </summary>
	public static float SampleIncidentLight(
		Vector3 samplePos,
		Vector3 surfaceNormal,
		bool doubleSided,
		bool checkFacing,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) {
		float lux = SampleSolarLight(samplePos, surfaceNormal, doubleSided, checkFacing, solarIntensity, sunDir);

		for (int i = 0; i < lights.Length; i++) {
			lux += SampleCachedLight(samplePos, surfaceNormal, doubleSided, checkFacing, in lights[i]);
			if (lux >= MaxLux) {
				return MaxLux;
			}
		}

		return lux;
	}

	private static float SampleSolarLight(
		Vector3 samplePos,
		Vector3 surfaceNormal,
		bool doubleSided,
		bool checkFacing,
		float solarIntensity,
		Vector3 sunDir
	) {
		if (solarIntensity <= 0.05f) return 0f;

		float facing = ComputeSolarFacing(surfaceNormal, sunDir, doubleSided, checkFacing);
		if (facing <= 0.05f || Physics.Raycast(samplePos, sunDir, 60f)) {
			return 0f;
		}

		return solarIntensity * Mathf.Clamp01(facing * 1.4f);
	}

	private static float ComputeSolarFacing(Vector3 surfaceNormal, Vector3 sunDir, bool doubleSided, bool checkFacing) {
		if (doubleSided) return Mathf.Abs(Vector3.Dot(surfaceNormal, sunDir));
		return checkFacing ? Vector3.Dot(surfaceNormal, sunDir) : 1f;
	}

	private static float SampleCachedLight(
		Vector3 samplePos,
		Vector3 surfaceNormal,
		bool doubleSided,
		bool checkFacing,
		in PhosphorSimulationManager.CachedLight light
	) {
		Vector3 toLight = light.Position - samplePos;
		float distSq = toLight.sqrMagnitude;
		if (distSq > light.RangeSq) return 0f;

		float dist = Mathf.Sqrt(distSq);
		Vector3 dirToLight = dist > 0.001f ? toLight / dist : surfaceNormal;

		if (checkFacing && !doubleSided && Vector3.Dot(surfaceNormal, dirToLight) < -0.1f) {
			return 0f;
		}

		if (light.SpotCosThreshold > -1f && Vector3.Dot(light.Forward, -dirToLight) < light.SpotCosThreshold) {
			return 0f;
		}

		float atten = 1f - dist * light.InvRange;
		return atten * atten * light.Intensity;
	}
}
