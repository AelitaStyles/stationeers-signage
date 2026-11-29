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
		float lux = 0f;

		if (solarIntensity > 0.05f) {
			float facing = doubleSided
				? Mathf.Abs(Vector3.Dot(surfaceNormal, sunDir))
				: (checkFacing ? Vector3.Dot(surfaceNormal, sunDir) : 1f);

			if (facing > 0.05f && !Physics.Raycast(samplePos, sunDir, 60f)) {
				lux += solarIntensity * Mathf.Clamp01(facing * 1.4f);
			}
		}

		for (int i = 0; i < lights.Length; i++) {
			ref readonly PhosphorSimulationManager.CachedLight light = ref lights[i];
			Vector3 toLight = light.Position - samplePos;
			float distSq = toLight.sqrMagnitude;
			if (distSq > light.RangeSq) {
				continue;
			}

			float dist = Mathf.Sqrt(distSq);
			Vector3 dirToLight = dist > 0.001f ? toLight / dist : surfaceNormal;

			if (checkFacing && !doubleSided && Vector3.Dot(surfaceNormal, dirToLight) < -0.1f) {
				continue;
			}

			if (light.SpotCosThreshold > -1f) {
				float cosAngle = Vector3.Dot(light.Forward, -dirToLight);
				if (cosAngle < light.SpotCosThreshold) {
					continue;
				}
			}

			float atten = 1f - dist * light.InvRange;
			lux += atten * atten * light.Intensity;
			if (lux >= MaxLux) {
				return MaxLux;
			}
		}

		return lux;
	}
}
