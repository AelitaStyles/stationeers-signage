// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Paint;
using UnityEngine;
using Xunit;

namespace Signage.Tests;

public sealed class PhosphorPhysicsTests {
	[Fact]
	public void StepCharge_UnderLight_ChargesMonotonicallyAndNeverExceedsOne() {
		float c0 = 0.06f;
		float c1 = PhosphorPhysics.StepCharge(c0, lux: 0.8f, gameHours: 0.25f);
		float c2 = PhosphorPhysics.StepCharge(c1, lux: 0.8f, gameHours: 0.25f);
		float cLong = PhosphorPhysics.StepCharge(c0, lux: 1.5f, gameHours: 50f);

		Assert.True(c1 > c0);
		Assert.True(c2 > c1);
		Assert.InRange(cLong, 0.999f, 1.0f);
	}

	[Fact]
	public void StepCharge_LuxAboveMaxLux_ClampsChargeRate() {
		float atMax = PhosphorPhysics.StepCharge(0.1f, lux: 1.5f, gameHours: 0.2f);
		float aboveMax = PhosphorPhysics.StepCharge(0.1f, lux: 50f, gameHours: 0.2f);

		Assert.Equal(atMax, aboveMax, precision: 6);
	}

	[Fact]
	public void StepCharge_InDarkness_DecaysViaBimolecularLawToDarkFloor() {
		float c0 = 1.0f;
		float c1 = PhosphorPhysics.StepCharge(c0, lux: 0f, gameHours: 1.0f);
		// Exact formula: 1 / (1 + 0.65 * 1 * 1) = 1 / 1.65
		Assert.Equal(1f / 1.65f, c1, precision: 5);

		// At exact threshold (0.12), still decays rather than charging
		float atThreshold = PhosphorPhysics.StepCharge(c0, lux: 0.12f, gameHours: 1.0f);
		Assert.Equal(c1, atThreshold, precision: 5);

		// Very long darkness clamps to DarkFloor (0.06)
		float floored = PhosphorPhysics.StepCharge(c0, lux: 0f, gameHours: 10_000f);
		Assert.Equal(0.06f, floored, precision: 6);
	}

	[Fact]
	public void StepCharge_ZeroDt_PreservesChargeAboveFloor() {
		Assert.Equal(0.5f, PhosphorPhysics.StepCharge(0.5f, lux: 1.0f, gameHours: 0f), precision: 6);
		Assert.Equal(0.5f, PhosphorPhysics.StepCharge(0.5f, lux: 0f, gameHours: 0f), precision: 6);
		Assert.Equal(0.06f, PhosphorPhysics.StepCharge(0.01f, lux: 0f, gameHours: 0f), precision: 6);
	}

	[Fact]
	public void ComputeEmissionIntensity_ClampsChargeAndMapsBounds() {
		Assert.Equal(0.04f, PhosphorPhysics.ComputeEmissionIntensity(0f, 2.0f), precision: 6);
		Assert.Equal(0.04f, PhosphorPhysics.ComputeEmissionIntensity(-5f, 2.0f), precision: 6);
		Assert.Equal(2.0f, PhosphorPhysics.ComputeEmissionIntensity(1f, 2.0f), precision: 6);
		Assert.Equal(2.0f, PhosphorPhysics.ComputeEmissionIntensity(5f, 2.0f), precision: 6);

		float mid = PhosphorPhysics.ComputeEmissionIntensity(0.5f, 2.0f);
		Assert.InRange(mid, 0.04f, 2.0f);
	}

	[Fact]
	public void SampleIncidentLight_DirectSunAndOcclusion_RespectsFacingAndRaycast() {
		PhosphorSimulationManager.CachedLight[] noLights = Array.Empty<PhosphorSimulationManager.CachedLight>();
		Vector3 pos = new(0f, 0f, 0f);
		Vector3 normal = new(0f, 0f, 1f);
		Vector3 sunFront = new(0f, 0f, 1f);
		Vector3 sunBack = new(0f, 0f, -1f);

		Physics.RaycastOverride = null;
		try {
			float lit = PhosphorPhysics.SampleIncidentLight(pos, normal, doubleSided: false, checkFacing: true, solarIntensity: 1.0f, sunFront, noLights);
			Assert.Equal(1.0f, lit, precision: 5);

			float backSingle = PhosphorPhysics.SampleIncidentLight(pos, normal, doubleSided: false, checkFacing: true, solarIntensity: 1.0f, sunBack, noLights);
			Assert.Equal(0f, backSingle, precision: 5);

			float backDouble = PhosphorPhysics.SampleIncidentLight(pos, normal, doubleSided: true, checkFacing: true, solarIntensity: 1.0f, sunBack, noLights);
			Assert.Equal(1.0f, backDouble, precision: 5);

			// Occluded sun yields 0
			Physics.RaycastOverride = (_, _, _) => true;
			float occluded = PhosphorPhysics.SampleIncidentLight(pos, normal, doubleSided: false, checkFacing: true, solarIntensity: 1.0f, sunFront, noLights);
			Assert.Equal(0f, occluded, precision: 5);
		} finally {
			Physics.RaycastOverride = null;
		}
	}

	[Fact]
	public void SampleIncidentLight_PointAndSpotLights_AttenuateAndClampAtMaxLux() {
		Vector3 pos = new(0f, 0f, 0f);
		Vector3 normal = new(0f, 0f, 1f);

		PhosphorSimulationManager.CachedLight pointInFront = new() {
			Position = new Vector3(0f, 0f, 5f),
			Forward = new Vector3(0f, 0f, -1f),
			RangeSq = 100f,
			InvRange = 0.1f,
			Intensity = 1.0f,
			SpotCosThreshold = -2f
		};

		// atten = 1 - 5 * 0.1 = 0.5 -> 0.5^2 * 1.0 = 0.25
		float lux = PhosphorPhysics.SampleIncidentLight(
			pos, normal, doubleSided: false, checkFacing: true,
			solarIntensity: 0f, sunDir: new Vector3(0f, 1f, 0f),
			new[] { pointInFront }
		);
		Assert.Equal(0.25f, lux, precision: 5);

		// Spot light pointing away is culled
		PhosphorSimulationManager.CachedLight spotFacingAway = pointInFront;
		spotFacingAway.Forward = new Vector3(0f, 0f, 1f);
		spotFacingAway.SpotCosThreshold = 0.7f;
		float spotCulled = PhosphorPhysics.SampleIncidentLight(
			pos, normal, doubleSided: false, checkFacing: true,
			solarIntensity: 0f, sunDir: new Vector3(0f, 1f, 0f),
			new[] { spotFacingAway }
		);
		Assert.Equal(0f, spotCulled, precision: 5);

		// Multiple bright lights clamp at MaxLux (1.5)
		PhosphorSimulationManager.CachedLight bright = pointInFront;
		bright.Intensity = 20f;
		float clamped = PhosphorPhysics.SampleIncidentLight(
			pos, normal, doubleSided: false, checkFacing: true,
			solarIntensity: 0f, sunDir: new Vector3(0f, 1f, 0f),
			new[] { bright, bright }
		);
		Assert.Equal(1.5f, clamped, precision: 5);
	}
}
