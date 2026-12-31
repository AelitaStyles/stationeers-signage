// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Resolves the active TextMeshPro font asset and checks world-running readiness for <see cref="SignTextRenderer"/>.
/// </summary>
internal static class SignTextFontResolver {
	private static TMP_FontAsset _cachedFont;

	/// <summary>Clears the cached TextMeshPro font asset on teardown.</summary>
	internal static void Reset() => _cachedFont = null;

	/// <summary>Returns <c>true</c> when running on a client with an active world safe for offscreen TMP rendering.</summary>
	internal static bool IsWorldReadyForRendering() =>
		!GameManager.IsBatchMode && (WorldSetting.Current != null || GameManager.GameState == GameState.Running);

	/// <summary>Locates and caches Stationeers' active TextMeshPro font asset.</summary>
	internal static TMP_FontAsset ResolveFont() {
		if (_cachedFont != null) return _cachedFont;

		if (CursorManager.Instance != null && CursorManager.Instance.LabelTextField != null && CursorManager.Instance.LabelTextField.font != null) {
			_cachedFont = CursorManager.Instance.LabelTextField.font;
			return _cachedFont;
		}
		if (Localization.CurrentFont != null) {
			_cachedFont = Localization.CurrentFont;
			return _cachedFont;
		}

		TextMeshProUGUI anyTmp = Object.FindObjectOfType<TextMeshProUGUI>();
		if (anyTmp != null && anyTmp.font != null) {
			_cachedFont = anyTmp.font;
		}
		return _cachedFont;
	}
}

/// <summary>
/// Self-contained, synchronous offscreen text rasteriser using a private 3D TMPro.TextMeshPro
/// and orthographic Camera on layer 31. Avoids CursorManager.TextCamera contention, Sign.HasDrawn
/// deadlocks, and UGUI CanvasUpdateRegistry timing delays.
/// </summary>
public static class SignTextRenderer {
	private const int RenderLayer = 31;

	private static GameObject _rig;
	private static Camera _camera;
	private static TextMeshPro _tmp;
	private static TMP_FontAsset _defaultFont;
	private static Material _defaultMaterial;

	/// <summary>
	/// Destroys the persistent offscreen text rendering rig and clears cached font references on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		if (_rig != null) {
			Object.Destroy(_rig);
			_rig = null;
		}
		if (_defaultMaterial != null) {
			Object.Destroy(_defaultMaterial);
			_defaultMaterial = null;
		}
		_defaultFont = null;
		_camera = null;
		_tmp = null;
		SignTextFontResolver.Reset();
	}

	/// <summary>
	/// Creates a clean SDF material instance from <paramref name="font"/> with underlay shadow,
	/// outline, bevel, and glow keywords disabled. Caller owns and must destroy the returned Material.
	/// </summary>
	internal static Material CreateCleanFontMaterial(TMP_FontAsset font) =>
		UiAssets.CreateCleanFontMaterial(font);

	private static bool EnsureRig() {
		if (_rig != null && _camera != null && _tmp != null) {
			return true;
		}

		TMP_FontAsset font = SignTextFontResolver.ResolveFont();
		if (font == null) {
			return false;
		}

		_rig = new GameObject("Signage_OffscreenTextRig") { layer = RenderLayer };
		_rig.transform.position = new Vector3(0f, -5000f, 0f);
		Object.DontDestroyOnLoad(_rig);

		_camera = ConfigureCamera(_rig.AddComponent<Camera>());
		_defaultFont = font;
		_defaultMaterial = CreateCleanFontMaterial(font);
		_tmp = CreateTextMesh(_rig.transform, font, _defaultMaterial);

		_rig.SetActive(false);
		return true;
	}

	private static Camera ConfigureCamera(Camera cam) {
		cam.enabled = false;
		cam.orthographic = true;
		cam.renderingPath = RenderingPath.Forward;
		cam.depth = -100f;
		cam.eventMask = 0;
		cam.nearClipPlane = 0.1f;
		cam.farClipPlane = 10f;
		cam.clearFlags = CameraClearFlags.SolidColor;
		cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
		cam.cullingMask = 1 << RenderLayer;
		cam.allowHDR = false;
		cam.allowMSAA = false;
		cam.allowDynamicResolution = false;
		cam.useOcclusionCulling = false;
		return cam;
	}

	private static TextMeshPro CreateTextMesh(Transform parent, TMP_FontAsset font, Material cleanMaterial) {
		GameObject textGo = new("Signage_OffscreenTextMesh", typeof(TextMeshPro)) { layer = RenderLayer };
		textGo.transform.SetParent(parent, false);
		textGo.transform.localPosition = new Vector3(0f, 0f, 2f);
		textGo.transform.localRotation = Quaternion.identity;
		textGo.transform.localScale = Vector3.one;

		TextMeshPro tmp = textGo.GetComponent<TextMeshPro>();
		tmp.font = font;
		if (cleanMaterial != null) {
			tmp.fontSharedMaterial = cleanMaterial;
		} else if (font.material != null) {
			tmp.fontSharedMaterial = font.material;
		}
		tmp.color = Color.white;
		tmp.fontStyle = FontStyles.Normal;
		tmp.enableWordWrapping = true;
		tmp.overflowMode = TextOverflowModes.Overflow;
		tmp.enableAutoSizing = true;
		tmp.characterSpacing = 2.5f;
		tmp.lineSpacing = 12f;
		tmp.richText = true;
		return tmp;
	}

	/// <summary>
	/// Synchronously renders <paramref name="text"/> into a 2x supersampled white-on-transparent Texture2D
	/// (<paramref name="slotWidth"/> * 2 by <paramref name="slotHeight"/> * 2) for 2x2 box-filter downsampling
	/// by the sign compositor. Caller owns and must Destroy the returned Texture2D.
	/// </summary>
	public static Texture2D RenderTextMask(
		string text,
		int slotWidth,
		int slotHeight,
		TextAlignmentOptions alignment,
		TMP_FontAsset fontOverride = null,
		Material materialOverride = null
	) {
		if (!SignTextFontResolver.IsWorldReadyForRendering()
			|| string.IsNullOrWhiteSpace(text)
			|| slotWidth <= 4
			|| slotHeight <= 4
			|| !EnsureRig()) {
			return null;
		}

		// Render at 2x supersampled resolution so BlitTextMask can 2x2 box-filter for razor-sharp anti-aliasing.
		const int SuperSample = 2;
		int rtW = slotWidth * SuperSample;
		int rtH = slotHeight * SuperSample;
		RenderTexture rt = RenderTexture.GetTemporary(rtW, rtH, 0, RenderTextureFormat.ARGB32);
		RenderTexture prevActive = RenderTexture.active;

		try {
			ApplyFontOverride(fontOverride, materialOverride);
			string normalized = SignMarkdown.NormalizeNewlines(text);
			return RenderAndCapture(normalized, slotWidth, slotHeight, alignment, rt, rtW, rtH);
		} finally {
			RestoreDefaultFont();
			RenderTexture.active = prevActive;
			if (_rig != null) _rig.SetActive(false);
			if (_camera != null) _camera.targetTexture = null;
			RenderTexture.ReleaseTemporary(rt);
		}
	}

	private static void ApplyFontOverride(TMP_FontAsset fontOverride, Material materialOverride) {
		if (_tmp == null || fontOverride == null) return;
		_tmp.font = fontOverride;
		if (materialOverride != null) {
			_tmp.fontSharedMaterial = materialOverride;
		} else if (fontOverride.material != null) {
			_tmp.fontSharedMaterial = fontOverride.material;
		}
	}

	private static void RestoreDefaultFont() {
		if (_tmp == null || _defaultFont == null) return;
		if (_tmp.font != _defaultFont) {
			_tmp.font = _defaultFont;
		}
		if (_defaultMaterial != null && _tmp.fontSharedMaterial != _defaultMaterial) {
			_tmp.fontSharedMaterial = _defaultMaterial;
		}
	}

	private static Texture2D RenderAndCapture(
		string normalized,
		int slotWidth,
		int slotHeight,
		TextAlignmentOptions alignment,
		RenderTexture rt,
		int rtW,
		int rtH
	) {
		// 3D TextMeshPro uses 0.1 world units per fontSize point, so 0.1 world units == 1 slot pixel
		// makes fontSize map 1:1 to destination pixels while the 2x RenderTexture supersamples every glyph.
		const float WorldUnitsPerPixel = 0.1f;
		float worldW = slotWidth * WorldUnitsPerPixel;
		float worldH = slotHeight * WorldUnitsPerPixel;

		_camera.targetTexture = rt;
		_camera.orthographicSize = worldH * 0.5f;
		_camera.aspect = (float)slotWidth / slotHeight;
		_rig.SetActive(true);

		bool isMultiLine = normalized.IndexOf('\n') >= 0;
		bool hasHeading = SignMarkdown.HasHeading(normalized);
		TextAlignmentOptions effectiveAlignment = SignMarkdown.ResolveDisplayAlignment(normalized, alignment);
		float maxRatio = hasHeading ? 0.50f : 0.58f;

		float padXRatio = effectiveAlignment != alignment ? 0.055f : 0.02f;
		float padX = Mathf.Max(0.4f, worldW * padXRatio);
		float padY = Mathf.Max(0.4f, worldH * 0.04f);
		_tmp.rectTransform.sizeDelta = new Vector2(worldW, worldH);
		_tmp.margin = new Vector4(padX, padY, padX, padY);
		_tmp.alignment = effectiveAlignment;
		_tmp.lineSpacing = isMultiLine ? 4f : 12f;
		_tmp.fontSizeMin = Mathf.Clamp(slotHeight * 0.05f, 8f, 16f);
		_tmp.fontSizeMax = Mathf.Clamp(slotHeight * maxRatio, 40f, 240f);
		_tmp.text = SignMarkdown.FormatForDisplay(normalized, effectiveAlignment);
		_tmp.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);

		for (int i = 0; i < _tmp.transform.childCount; i++) {
			_tmp.transform.GetChild(i).gameObject.layer = RenderLayer;
		}

		_camera.Render();

		RenderTexture.active = rt;
		Texture2D captured = new(rtW, rtH, TextureFormat.RGBA32, false);
		captured.ReadPixels(new Rect(0, 0, rtW, rtH), 0, 0);
		captured.Apply(false, false);
		return captured;
	}
}
