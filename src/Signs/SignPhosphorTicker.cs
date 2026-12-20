// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Signage.Paint;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Manages phosphor simulation registration and incident-light stepping for a <see cref="SignController"/>.
/// </summary>
internal sealed class SignPhosphorTicker {
	private bool _registered;
	private float _lastRenderedCharge = -1f;
	private float _nextLightSampleTime;
	private float _lastLightSampleTime;

	/// <summary>Records the phosphor charge level that was last pushed to face materials.</summary>
	internal void MarkChargeRendered(float charge) => _lastRenderedCharge = charge;

	/// <summary>Returns <c>true</c> when the next light-sampling interval has elapsed.</summary>
	internal bool IsReadyToStep(float now) => now >= _nextLightSampleTime;

	/// <summary>Delays the next light-sampling step until <paramref name="nextTime"/>.</summary>
	internal void DeferNextStep(float nextTime) => _nextLightSampleTime = nextTime;

	/// <summary>Registers or unregisters the sign with <see cref="PhosphorSimulationManager"/> to match its current state.</summary>
	internal void SyncRegistration(SignController sign) {
		if (GameManager.IsBatchMode) return;
		bool shouldRun = sign.IsPhotoluminescent && sign.OwnerStructure != null && !sign.OwnerStructure.IsCursor;
		if (shouldRun && !_registered) {
			_lastLightSampleTime = Time.time;
			_nextLightSampleTime = Time.time + UnityEngine.Random.Range(0.25f, 1.75f);
			PhosphorSimulationManager.Register(sign);
			_registered = true;
		} else if (!shouldRun && _registered) {
			PhosphorSimulationManager.Unregister(sign);
			_registered = false;
		}
	}

	/// <summary>Unregisters the sign from phosphor simulation on destruction.</summary>
	internal void Unregister(SignController sign) {
		if (!_registered) return;
		PhosphorSimulationManager.Unregister(sign);
		_registered = false;
	}

	/// <summary>Samples incident light, updates phosphor charge, and refreshes emission when charge changes noticeably.</summary>
	internal void Step(
		SignController sign,
		SignVisualBuffers visuals,
		float now,
		float invGameHourSec,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) {
		float dt = Mathf.Clamp(now - _lastLightSampleTime, 0.05f, 30f);
		_lastLightSampleTime = now;
		_nextLightSampleTime = now + 1.5f;

		Vector3 samplePos = sign.transform.position + sign.transform.forward * 0.08f;
		Vector3 normal = sign.IsFlagSign ? sign.transform.right : sign.transform.forward;
		float lux = PhosphorPhysics.SampleIncidentLight(samplePos, normal, sign.IsFlagSign, true, solarIntensity, sunDir, lights);
		sign.PhosphorCharge = PhosphorPhysics.StepCharge(sign.PhosphorCharge, lux, dt * invGameHourSec);

		if (Mathf.Abs(sign.PhosphorCharge - _lastRenderedCharge) > 0.008f) {
			visuals.ApplyPhosphorEmission(sign);
			_lastRenderedCharge = sign.PhosphorCharge;
		}
	}
}
