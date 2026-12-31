// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Placed marking, hazard, or chevron tape strip.
/// Uses shared cached materials and a per-instance MaterialPropertyBlock for phosphor glow
/// so large bases with hundreds of tape strips remain GPU-batchable.
/// </summary>
public class TapeStrip : MonoBehaviour, ITapeColourChannels, IPhosphorSurface {
	public TapeShape Shape = TapeShape.Straight;
	public TapeStyle Style = TapeStyle.Solid;
	public MeshRenderer TapeRenderer;

	public int SecondaryColorIndex { get; set; } = -1;
	public PhosphorColorId PrimaryPhosphor { get; set; } = PhosphorColorId.None;
	public PhosphorColorId SecondaryPhosphor { get; set; } = PhosphorColorId.None;

	public bool SupportsSecondary => Style != TapeStyle.Solid;
	public bool IsPhotoluminescent => PrimaryPhosphor != PhosphorColorId.None || SecondaryPhosphor != PhosphorColorId.None;

	public float PhosphorCharge = 0.75f;

	private Thing _owner;
	private MaterialPropertyBlock _mpb;
	private Material _cursorMaterial;
	private int _cursorVariant = -1;
	private bool _phosphorRegistered;
	private float _lastRenderedCharge = -1f;
	private float _nextLightSampleTime;
	private float _lastLightSampleTime;
	private Color _cachedGlowColor = Color.white;

	public static readonly Color DefaultDaylight = new(0.92f, 0.93f, 0.95f, 1f);
	public static readonly Color IsoInkBlack = new(0.06f, 0.07f, 0.08f, 1f);

	bool IPhosphorSurface.IsSurfaceAlive => this != null && _owner.IsAlive() && !_owner.IsCursor && IsPhotoluminescent;
	Vector3 IPhosphorSurface.WorldPosition => transform.position;

	/// <summary>
	/// Destroys cached shared tape materials and pattern textures on <see cref="Prefab.Clear"/> or plugin teardown.
	/// </summary>
	internal static void ResetStaticCaches() => TapeMaterialCache.ResetStaticCaches();

	private void Awake() {
		_owner = GetComponent<Thing>();
		PrefabRegistryHelper.EnsureRendererPropertyDictionaries(_owner);
		TapeCursorHelper.ReleaseInheritedSignTexture(_owner);

		if (TapeRenderer == null) {
			TapeRenderer = GetComponentInChildren<MeshRenderer>(true);
		}

		RefreshColors();
	}

	private void Start() {
		if (_owner != null && _owner.IsCursor) {
			InitCursorPreviewMaterial();
			return;
		}
		if (Style == TapeStyle.HazardStripe) {
			RefreshColors();
		}
		// LateUpdate is only needed for live construction cursors; disable on placed strips to avoid per-frame overhead.
		enabled = false;
	}

	private void LateUpdate() {
		if (_cursorMaterial == null || _owner == null || !_owner.IsCursor) {
			return;
		}
		// Keep the cursor ghost translucent even if Stationeers overwrites colour alpha with 1.0
		Color c = _cursorMaterial.color;
		if (c.a > 0.42f) {
			c.a = 0.40f;
			_cursorMaterial.color = c;
		}
		if (Style != TapeStyle.HazardStripe) {
			return;
		}
		int variant = ResolveWorldHazardVariant(ignoreCursor: true);
		if (variant != _cursorVariant) {
			_cursorVariant = variant;
			var (albedo, _) = GetOrCreatePatternTextures(Style, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None, variant);
			if (albedo != null) {
				_cursorMaterial.mainTexture = albedo;
			}
		}
	}

	private void InitCursorPreviewMaterial() {
		if (GameManager.IsBatchMode || TapeRenderer == null || Style == TapeStyle.Solid) return;

		_cursorVariant = ResolveWorldHazardVariant(ignoreCursor: true);
		_cursorMaterial = TapeCursorHelper.CreateFadeCursorMaterial(Style, _cursorVariant);
		if (_cursorMaterial != null) {
			TapeRenderer.sharedMaterial = _cursorMaterial;
		}
	}

	private void OnDestroy() {
		if (_phosphorRegistered) {
			_phosphorRegistered = false;
			PhosphorSimulationManager.Unregister(this);
		}
		if (_cursorMaterial != null) {
			Destroy(_cursorMaterial);
			_cursorMaterial = null;
		}
	}

	private void SyncPhosphorRegistration() {
		bool shouldRegister = IsPhotoluminescent && !GameManager.IsBatchMode && (_owner == null || !_owner.IsCursor);
		if (shouldRegister && !_phosphorRegistered) {
			_phosphorRegistered = true;
			_lastLightSampleTime = Time.time;
			_nextLightSampleTime = Time.time + TapeCursorHelper.NextPhosphorJitter();
			PhosphorSimulationManager.Register(this);
		} else if (!shouldRegister && _phosphorRegistered) {
			_phosphorRegistered = false;
			PhosphorSimulationManager.Unregister(this);
		}
	}

	bool IPhosphorSurface.IsReadyToStep(float now) => now >= _nextLightSampleTime && _owner != null && !_owner.IsCursor;

	void IPhosphorSurface.DeferNextStep(float nextTime) {
		_lastLightSampleTime = Time.time;
		_nextLightSampleTime = nextTime;
	}

	void IPhosphorSurface.StepPhosphor(
		float now,
		float invGameHourSec,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) {
		float dt = Mathf.Clamp(now - _lastLightSampleTime, 0.05f, 30f);
		_lastLightSampleTime = now;
		_nextLightSampleTime = now + 2.0f;

		PhosphorCharge = TapeCursorHelper.StepPhosphorCharge(transform, PhosphorCharge, dt * invGameHourSec, solarIntensity, sunDir, lights);
		if (Mathf.Abs(PhosphorCharge - _lastRenderedCharge) > 0.015f) {
			ApplyEmissionPropertyBlock();
		}
	}

	/// <summary>
	/// Rebinds the strip's shared material and phosphor emission block to match current paint channels.
	/// </summary>
	public void RefreshColors() {
		SyncPhosphorRegistration();
		if (GameManager.IsBatchMode || TapeRenderer == null || (_owner != null && _owner.IsCursor)) return;

		int colorIdx = PrefabTextureHelper.GetCustomColorIndex(_owner);
		Color? painted = ResolveSwatchColor(colorIdx);
		int secIdx = ResolveSecondaryColor(SecondaryColorIndex, out Color? secondary);
		PhosphorColorId p1 = PrimaryPhosphor;
		PhosphorColorId p2 = SupportsSecondary ? SecondaryPhosphor : PhosphorColorId.None;

		Material sharedMat = GetOrCreateSharedTapeMaterial(Style, colorIdx, painted, secIdx, secondary, p1, p2, ResolveWorldHazardVariant());
		if (sharedMat != null && TapeRenderer.sharedMaterial != sharedMat) {
			TapeRenderer.sharedMaterial = sharedMat;
		}

		ApplyPhosphorState(p1, p2);
	}

	private static Color? ResolveSwatchColor(int colorIdx) =>
		colorIdx >= 0 && GameManager.IsValidColor(colorIdx) ? GameManager.GetColorSwatch(colorIdx)?.Color : null;

	private void ApplyPhosphorState(PhosphorColorId p1, PhosphorColorId p2) {
		if (p1 != PhosphorColorId.None || p2 != PhosphorColorId.None) {
			_cachedGlowColor = TapeCursorHelper.ResolveGlowColor(Style, p1);
			ApplyEmissionPropertyBlock();
		} else {
			TapeRenderer.SetPropertyBlock(null);
		}
	}

	private int ResolveWorldHazardVariant(bool ignoreCursor = false) {
		if (!UsesWorldHazardVariant(ignoreCursor)) return 0;
		return TapeCursorHelper.ResolveWorldHazardVariant(transform);
	}

	private bool UsesWorldHazardVariant(bool ignoreCursor) =>
		Style == TapeStyle.HazardStripe
		&& Shape is not TapeShape.InnerBend and not TapeShape.OuterBend
		&& (ignoreCursor || _owner == null || !_owner.IsCursor);

	/// <summary>
	/// Resolves a secondary paint swatch index to its colour, or returns -1 when unset or invalid.
	/// </summary>
	public static int ResolveSecondaryColor(int secondaryColorIndex, out Color? color) =>
		TapeCursorHelper.ResolveSecondaryColor(secondaryColorIndex, out color);

	/// <summary>
	/// Returns a cached GPU-instanced material for the given tape style and paint/phosphor combination.
	/// </summary>
	public static Material GetOrCreateSharedTapeMaterial(
		TapeStyle style,
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		int patternVariant = 0
	) => TapeMaterialCache.GetOrCreateSharedTapeMaterial(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, patternVariant);

	/// <summary>
	/// Generates and caches tiling albedo and optional emission-mask textures for Hazard and Chevron tape.
	/// </summary>
	public static (Texture2D albedo, Texture2D emissionMask) GetOrCreatePatternTextures(
		TapeStyle style,
		int colorIdx,
		Color? painted,
		int secondaryIdx,
		Color? secondary,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		int patternVariant = 0
	) => TapeMaterialCache.GetOrCreatePatternTextures(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, patternVariant);

	private void ApplyEmissionPropertyBlock() {
		if (TapeRenderer == null) return;
		_mpb ??= new MaterialPropertyBlock();
		float intensity = PhosphorPhysics.ComputeEmissionIntensity(PhosphorCharge, 0.38f);
		_mpb.SetColor(PrefabTextureHelper.EmissionColorId, _cachedGlowColor * intensity);
		TapeRenderer.SetPropertyBlock(_mpb);
		_lastRenderedCharge = PhosphorCharge;
	}
}

/// <summary>
/// Helper for tape strip construction cursor preview materials and world-aligned hazard stripe variant selection.
/// </summary>
internal static class TapeCursorHelper {
	/// <summary>Returns a small random stagger delay so newly placed phosphor strips do not all sample light on the same frame.</summary>
	internal static float NextPhosphorJitter() => Random.Range(0.25f, 2.25f);

	/// <summary>Returns the phosphor emission colour tint for a solid or patterned tape strip.</summary>
	internal static Color ResolveGlowColor(TapeStyle style, PhosphorColorId primary) =>
		style == TapeStyle.Solid ? PhosphorPalette.GetGlowColor(primary) : Color.white;

	/// <summary>Samples incident light at <paramref name="tf"/> and advances normalised phosphor charge.</summary>
	internal static float StepPhosphorCharge(
		Transform tf,
		float currentCharge,
		float gameHours,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) {
		Vector3 samplePos = tf.position + tf.forward * 0.05f;
		float lux = PhosphorPhysics.SampleIncidentLight(
			samplePos,
			tf.forward,
			doubleSided: false,
			checkFacing: false,
			solarIntensity,
			sunDir,
			lights
		);
		return PhosphorPhysics.StepCharge(currentCharge, lux, gameHours);
	}

	/// <summary>Resolves a secondary paint swatch index to its colour, or returns <c>-1</c> when unset or invalid.</summary>
	internal static int ResolveSecondaryColor(int secondaryColorIndex, out Color? color) {
		if (secondaryColorIndex >= 0 && GameManager.IsValidColor(secondaryColorIndex)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(secondaryColorIndex);
			if (swatch != null) {
				color = swatch.Color;
				return secondaryColorIndex;
			}
		}
		color = null;
		return -1;
	}

	/// <summary>Releases any unused <c>Sign._textTexture</c> allocated by the vanilla Sign base class on tape clones.</summary>
	internal static void ReleaseInheritedSignTexture(Thing owner) {
		if (owner is Sign sign && sign._textTexture != null) {
			Object.Destroy(sign._textTexture);
			sign._textTexture = null;
		}
	}

	/// <summary>Creates a translucent Fade-mode preview material for a live tape construction cursor.</summary>
	internal static Material CreateFadeCursorMaterial(TapeStyle style, int variant) {
		Material template = TapeMaterialCache.GetOrCreateSharedTapeMaterial(style, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None, variant);
		if (template == null) return null;

		Material mat = new Material(template) {
			name = $"SignageTapeCursor_{style}",
			hideFlags = HideFlags.HideAndDontSave
		};
		PrefabMaterialHelper.ConfigureStandardBlendMode(mat, StandardBlendMode.Fade);
		Color c = mat.color;
		c.a = 0.40f;
		mat.color = c;
		return mat;
	}

	/// <summary>Computes the 2-bit world-aligned diagonal phase and slope variant for seamless hazard stripe joins.</summary>
	internal static int ResolveWorldHazardVariant(Transform tf) {
		Vector3 axisSum = ResolveSurfaceAxisSum(tf.forward);
		float sx = Vector3.Dot(tf.right, axisSum);
		float sy = Vector3.Dot(tf.up, axisSum);
		float pShift = Mathf.Repeat(Vector3.Dot(tf.position, axisSum) / TapeMeshBuilder.TapeWidth, 1f);
		bool sameSign = (sx >= 0f) == (sy >= 0f);
		bool inverted = (sx < 0f) ^ (pShift >= 0.25f && pShift < 0.75f);
		return (sameSign ? 0 : 2) | (inverted ? 1 : 0);
	}

	private static Vector3 ResolveSurfaceAxisSum(Vector3 normal) {
		float ax = Mathf.Abs(normal.x);
		float ay = Mathf.Abs(normal.y);
		float az = Mathf.Abs(normal.z);
		if (az >= ax && az >= ay) return new Vector3(1f, 1f, 0f);
		return ax >= ay ? new Vector3(0f, 1f, 1f) : new Vector3(1f, 0f, 1f);
	}
}
