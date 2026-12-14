// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Utilities;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Placed marking, hazard, or chevron tape strip.
/// Uses shared cached materials and a per-instance MaterialPropertyBlock for phosphor glow
/// so large bases with hundreds of tape strips remain GPU-batchable.
/// </summary>
public class TapeStrip : MonoBehaviour, ITapeColorChannels, IPhosphorSurface {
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

	private static readonly Dictionary<(TapeStyle style, int colorIdx, int secondaryIdx, PhosphorColorId p1, PhosphorColorId p2, int variant), (Texture2D albedo, Texture2D emissionMask)> PatternCache = new();
	private static readonly Dictionary<(TapeStyle style, int colorIdx, int secondaryIdx, PhosphorColorId p1, PhosphorColorId p2, int variant), Material> SharedMaterialCache = new();

	bool IPhosphorSurface.IsSurfaceAlive => this != null && _owner.IsAlive() && !_owner.IsCursor && IsPhotoluminescent;
	Vector3 IPhosphorSurface.WorldPosition => transform.position;

	/// <summary>
	/// Destroys cached shared tape materials and pattern textures on <see cref="Prefab.Clear"/> or plugin teardown.
	/// </summary>
	internal static void ResetStaticCaches() {
		foreach (Material mat in SharedMaterialCache.Values) {
			if (mat != null) Destroy(mat);
		}
		SharedMaterialCache.Clear();

		foreach (var (albedo, emissionMask) in PatternCache.Values) {
			if (albedo != null) Destroy(albedo);
			if (emissionMask != null) Destroy(emissionMask);
		}
		PatternCache.Clear();
	}

	private void Awake() {
		_owner = GetComponent<Thing>();
		TextureUtility.EnsureRendererPropertyDictionaries(_owner);

		// Free the unused RenderTexture allocated by the cloned Sign base
		if (_owner is Sign sign && sign._textTexture != null) {
			Destroy(sign._textTexture);
			sign._textTexture = null;
		}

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

		int variant = ResolveWorldHazardVariant(ignoreCursor: true);
		_cursorVariant = variant;
		Material template = GetOrCreateSharedTapeMaterial(Style, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None, variant);
		if (template == null) return;

		// Private translucent Fade clone so Stationeers' green/red validity tint shows ghostly stripes/chevrons
		// without ever mutating SharedMaterialCache.
		_cursorMaterial = new Material(template) {
			name = $"SignageTapeCursor_{Style}"
		};
		_cursorMaterial.SetFloat("_Mode", 2f); // Standard shader Fade mode
		_cursorMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
		_cursorMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
		_cursorMaterial.SetInt("_ZWrite", 0);
		_cursorMaterial.DisableKeyword("_ALPHATEST_ON");
		_cursorMaterial.EnableKeyword("_ALPHABLEND_ON");
		_cursorMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
		_cursorMaterial.renderQueue = 3000;
		Color c = _cursorMaterial.color;
		c.a = 0.40f;
		_cursorMaterial.color = c;

		TapeRenderer.sharedMaterial = _cursorMaterial;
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
			_nextLightSampleTime = Time.time + Random.Range(0.25f, 2.25f);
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

		Vector3 samplePos = transform.position + transform.forward * 0.05f;
		float lux = PhosphorPhysics.SampleIncidentLight(
			samplePos,
			transform.forward,
			doubleSided: false,
			checkFacing: false,
			solarIntensity,
			sunDir,
			lights
		);

		PhosphorCharge = PhosphorPhysics.StepCharge(PhosphorCharge, lux, dt * invGameHourSec);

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

		int colorIdx = TextureUtility.GetCustomColorIndex(_owner);
		Color? painted = colorIdx >= 0 ? GameManager.GetColorSwatch(colorIdx)?.Color : null;
		int secIdx = ResolveSecondaryColor(SecondaryColorIndex, out Color? secondary);
		PhosphorColorId p1 = PrimaryPhosphor;
		PhosphorColorId p2 = SupportsSecondary ? SecondaryPhosphor : PhosphorColorId.None;

		int variant = ResolveWorldHazardVariant();
		Material sharedMat = GetOrCreateSharedTapeMaterial(Style, colorIdx, painted, secIdx, secondary, p1, p2, variant);
		if (sharedMat != null && TapeRenderer.sharedMaterial != sharedMat) {
			TapeRenderer.sharedMaterial = sharedMat;
		}

		if (p1 != PhosphorColorId.None || p2 != PhosphorColorId.None) {
			_cachedGlowColor = Style == TapeStyle.Solid
				? PhosphorPalette.GetGlowColor(p1)
				: Color.white;
			ApplyEmissionPropertyBlock();
		} else {
			TapeRenderer.SetPropertyBlock(null);
		}
	}

	/// <summary>
	/// Selects one of four 45-degree hazard stripe texture variants (u+v, u+v+0.5, u-v, u-v+0.5)
	/// so all planar Hazard Tape strips on the same wall or floor share one unbroken world-space
	/// stripe grid regardless of piece rotation.
	/// </summary>
	private int ResolveWorldHazardVariant(bool ignoreCursor = false) {
		if (Style != TapeStyle.HazardStripe
			|| Shape is TapeShape.InnerBend or TapeShape.OuterBend
			|| (!ignoreCursor && _owner != null && _owner.IsCursor)) {
			return 0;
		}

		Vector3 n = transform.forward;
		float ax = Mathf.Abs(n.x);
		float ay = Mathf.Abs(n.y);
		float az = Mathf.Abs(n.z);
		Vector3 axisSum = az >= ax && az >= ay
			? new Vector3(1f, 1f, 0f)
			: (ax >= ay ? new Vector3(0f, 1f, 1f) : new Vector3(1f, 0f, 1f));

		float sx = Vector3.Dot(transform.right, axisSum);
		float sy = Vector3.Dot(transform.up, axisSum);
		float pShift = Mathf.Repeat(Vector3.Dot(transform.position, axisSum) / TapeMeshBuilder.TapeWidth, 1f);
		bool sameSign = (sx >= 0f) == (sy >= 0f);
		bool inverted = (sx < 0f) ^ (pShift >= 0.25f && pShift < 0.75f);
		return (sameSign ? 0 : 2) | (inverted ? 1 : 0);
	}

	/// <summary>
	/// Resolves a secondary paint swatch index to its Color, or returns -1 when unset/invalid.
	/// </summary>
	public static int ResolveSecondaryColor(int secondaryColorIndex, out Color? color) {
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
	) {
		int variant = style == TapeStyle.HazardStripe ? (patternVariant & 3) : 0;
		var key = (style, colorIdx, secondaryIdx, primaryPhosphor, secondaryPhosphor, variant);
		if (SharedMaterialCache.TryGetValue(key, out Material cached) && cached != null) {
			return cached;
		}

		bool isGlow = primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None;
		Shader standard = Shader.Find("Standard");
		Material mat = standard != null ? new Material(standard) : new Material(Shader.Find("Sprites/Default"));
		mat.name = $"SignageTapeShared_{style}_c{colorIdx}_s{secondaryIdx}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}_v{variant}";
		mat.enableInstancing = true;
		if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
		if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.20f);

		if (style == TapeStyle.Solid) {
			mat.mainTexture = null;
			if (primaryPhosphor != PhosphorColorId.None) {
				mat.color = PhosphorPalette.GetDaylightColor(primaryPhosphor);
				TextureUtility.SetEmission(mat, PhosphorPalette.GetGlowColor(primaryPhosphor) * 0.28f);
			} else {
				mat.color = painted ?? DefaultDaylight;
				TextureUtility.ClearEmission(mat);
			}
		} else {
			var (albedo, mask) = GetOrCreatePatternTextures(style, colorIdx, painted, secondaryIdx, secondary, primaryPhosphor, secondaryPhosphor, variant);
			mat.color = Color.white;
			mat.mainTexture = albedo;
			if (isGlow && mask != null) {
				TextureUtility.SetEmission(mat, Color.white * 0.28f, mask);
			} else {
				TextureUtility.ClearEmission(mat);
			}
		}

		SharedMaterialCache[key] = mat;
		return mat;
	}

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
	) {
		int variant = style == TapeStyle.HazardStripe ? (patternVariant & 3) : 0;
		var key = (style, colorIdx, secondaryIdx, primaryPhosphor, secondaryPhosphor, variant);
		if (PatternCache.TryGetValue(key, out var cached) && cached.albedo != null) {
			return cached;
		}

		bool isGlow = primaryPhosphor != PhosphorColorId.None || secondaryPhosphor != PhosphorColorId.None;
		Color baseColor;
		Color stripeColor;
		Color baseGlow = Color.black;
		Color stripeGlow = Color.black;

		if (isGlow) {
			bool hasExplicitSecondary = secondary.HasValue || secondaryPhosphor != PhosphorColorId.None;
			if (hasExplicitSecondary) {
				baseColor = primaryPhosphor != PhosphorColorId.None
					? PhosphorPalette.GetDaylightColor(primaryPhosphor)
					: (painted ?? DefaultDaylight);
				stripeColor = secondaryPhosphor != PhosphorColorId.None
					? PhosphorPalette.GetDaylightColor(secondaryPhosphor)
					: secondary.Value;
				if (primaryPhosphor != PhosphorColorId.None) baseGlow = PhosphorPalette.GetGlowColor(primaryPhosphor);
				if (secondaryPhosphor != PhosphorColorId.None) stripeGlow = PhosphorPalette.GetGlowColor(secondaryPhosphor);
			} else {
				baseColor = PhosphorPalette.GetDaylightColor(primaryPhosphor);
				stripeColor = IsoInkBlack;
				baseGlow = PhosphorPalette.GetGlowColor(primaryPhosphor);
			}
		} else if (secondary.HasValue) {
			baseColor = painted ?? DefaultDaylight;
			stripeColor = secondary.Value;
		} else if (painted.HasValue) {
			Color p = painted.Value;
			if (TextureUtility.GetLuminance(p) > 0.52f) {
				baseColor = p;
				stripeColor = IsoInkBlack;
			} else {
				baseColor = DefaultDaylight;
				stripeColor = p;
			}
		} else {
			baseColor = DefaultDaylight;
			stripeColor = IsoInkBlack;
		}

		const int size = 128;
		Color32[] albedoPixels = new Color32[size * size];
		Color32[] maskPixels = isGlow ? new Color32[size * size] : null;
		Color32 cBase = baseColor; cBase.a = 255;
		Color32 cStripe = stripeColor; cStripe.a = 255;
		Color32 cBaseGlow = baseGlow; cBaseGlow.a = 255;
		Color32 cStripeGlow = stripeGlow; cStripeGlow.a = 255;

		for (int y = 0; y < size; y++) {
			int row = y * size;
			int half = size / 2;
			int dy = Mathf.Abs(y - half);
			for (int x = 0; x < size; x++) {
				bool isStripe;
				if (style == TapeStyle.Chevron) {
					isStripe = ((x - dy + size * 2) % size) < half;
				} else {
					int phase = (variant & 1) != 0 ? half : 0;
					int diag = (variant & 2) != 0 ? (x - y + size * 2) : (x + y);
					isStripe = ((diag + phase) % size) < half;
				}

				albedoPixels[row + x] = isStripe ? cStripe : cBase;
				if (maskPixels != null) {
					maskPixels[row + x] = isStripe ? cStripeGlow : cBaseGlow;
				}
			}
		}

		Texture2D albedoTex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignageTape_{style}_c{colorIdx}_s{secondaryIdx}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}",
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4
		};
		albedoTex.SetPixels32(albedoPixels);
		albedoTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

		Texture2D maskTex = null;
		if (maskPixels != null) {
			maskTex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true) {
				name = $"SignageTapeMask_{style}_p{(int)primaryPhosphor}_{(int)secondaryPhosphor}",
				wrapMode = TextureWrapMode.Repeat,
				filterMode = FilterMode.Trilinear,
				anisoLevel = 4
			};
			maskTex.SetPixels32(maskPixels);
			maskTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		}

		var result = (albedoTex, maskTex);
		PatternCache[key] = result;
		return result;
	}

	private void ApplyEmissionPropertyBlock() {
		if (TapeRenderer == null) return;
		_mpb ??= new MaterialPropertyBlock();
		float intensity = PhosphorPhysics.ComputeEmissionIntensity(PhosphorCharge, 0.38f);
		_mpb.SetColor(TextureUtility.EmissionColorId, _cachedGlowColor * intensity);
		TapeRenderer.SetPropertyBlock(_mpb);
		_lastRenderedCharge = PhosphorCharge;
	}
}
