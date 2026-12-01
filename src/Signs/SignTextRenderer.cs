// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.GridSystem;
using TMPro;
using UnityEngine;

namespace Signage.Signs;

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
	private static TMP_FontAsset _cachedFont;

	/// <summary>
	/// Destroys the persistent offscreen text rendering rig and clears cached font references on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		if (_rig != null) {
			Object.Destroy(_rig);
			_rig = null;
		}
		_camera = null;
		_tmp = null;
		_cachedFont = null;
	}

	private static bool EnsureRig() {
		if (_rig != null && _camera != null && _tmp != null) {
			return true;
		}

		TMP_FontAsset font = ResolveFont();
		if (font == null) {
			return false;
		}

		_rig = new GameObject("Signage_OffscreenTextRig");
		_rig.layer = RenderLayer;
		_rig.transform.position = new Vector3(0f, -5000f, 0f);
		Object.DontDestroyOnLoad(_rig);

		_camera = _rig.AddComponent<Camera>();
		_camera.enabled = false;
		_camera.orthographic = true;
		_camera.renderingPath = RenderingPath.Forward;
		_camera.depth = -100f;
		_camera.eventMask = 0;
		_camera.nearClipPlane = 0.1f;
		_camera.farClipPlane = 10f;
		_camera.clearFlags = CameraClearFlags.SolidColor;
		_camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
		_camera.cullingMask = 1 << RenderLayer;
		_camera.allowHDR = false;
		_camera.allowMSAA = false;
		_camera.allowDynamicResolution = false;
		_camera.useOcclusionCulling = false;

		GameObject textGo = new GameObject("Signage_OffscreenTextMesh", typeof(TextMeshPro));
		textGo.layer = RenderLayer;
		textGo.transform.SetParent(_rig.transform, false);
		textGo.transform.localPosition = new Vector3(0f, 0f, 2f);
		textGo.transform.localRotation = Quaternion.identity;
		textGo.transform.localScale = Vector3.one;

		_tmp = textGo.GetComponent<TextMeshPro>();
		_tmp.font = font;
		if (font.material != null) {
			_tmp.fontSharedMaterial = font.material;
		}
		_tmp.color = Color.white;
		_tmp.fontStyle = FontStyles.Normal;
		_tmp.enableWordWrapping = true;
		_tmp.overflowMode = TextOverflowModes.Overflow;
		_tmp.enableAutoSizing = true;
		_tmp.characterSpacing = 2.5f;
		_tmp.lineSpacing = 12f;
		_tmp.richText = false;

		_rig.SetActive(false);
		return true;
	}

	private static TMP_FontAsset ResolveFont() {
		if (_cachedFont != null) return _cachedFont;

		if (CursorManager.Instance != null && CursorManager.Instance.LabelTextField != null
			&& CursorManager.Instance.LabelTextField.font != null) {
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

	/// <summary>
	/// Synchronously renders <paramref name="text"/> into a 2x supersampled white-on-transparent Texture2D
	/// (<paramref name="slotWidth"/> * 2 by <paramref name="slotHeight"/> * 2) for 2x2 box-filter downsampling
	/// by the sign compositor. Caller owns and must Destroy the returned Texture2D.
	/// </summary>
	public static Texture2D RenderTextMask(string text, int slotWidth, int slotHeight, TextAlignmentOptions alignment) {
		if (GameManager.IsBatchMode || (WorldSetting.Current == null && GameManager.GameState != GameState.Running) || string.IsNullOrWhiteSpace(text) || slotWidth <= 4 || slotHeight <= 4) {
			return null;
		}

		if (!EnsureRig()) {
			return null;
		}

		string normalized = text.Replace("\\n", "\n");
		// Render at 2x supersampled resolution so BlitTextMask can 2x2 box-filter for razor-sharp anti-aliasing.
		const int SuperSample = 2;
		int rtW = slotWidth * SuperSample;
		int rtH = slotHeight * SuperSample;
		RenderTexture rt = RenderTexture.GetTemporary(rtW, rtH, 0, RenderTextureFormat.ARGB32);
		RenderTexture prevActive = RenderTexture.active;

		try {
			// 3D TextMeshPro uses 0.1 world units per fontSize point, so 0.1 world units == 1 slot pixel
			// makes fontSize map 1:1 to destination pixels while the 2x RenderTexture supersamples every glyph.
			const float WorldUnitsPerPixel = 0.1f;
			float worldW = slotWidth * WorldUnitsPerPixel;
			float worldH = slotHeight * WorldUnitsPerPixel;

			_camera.targetTexture = rt;
			_camera.orthographicSize = worldH * 0.5f;
			_camera.aspect = (float)slotWidth / slotHeight;
			_rig.SetActive(true);

			float padX = Mathf.Max(0.4f, worldW * 0.02f);
			float padY = Mathf.Max(0.4f, worldH * 0.04f);
			_tmp.rectTransform.sizeDelta = new Vector2(worldW, worldH);
			_tmp.margin = new Vector4(padX, padY, padX, padY);
			_tmp.alignment = alignment;
			_tmp.fontSizeMin = 18f;
			_tmp.fontSizeMax = Mathf.Clamp(slotHeight * 0.58f, 44f, 240f);
			_tmp.text = normalized;
			_tmp.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);

			// Ensure any dynamically spawned TMP_SubMesh children render on our private layer.
			for (int i = 0; i < _tmp.transform.childCount; i++) {
				_tmp.transform.GetChild(i).gameObject.layer = RenderLayer;
			}

			_camera.Render();

			RenderTexture.active = rt;
			Texture2D captured = new Texture2D(rtW, rtH, TextureFormat.RGBA32, false);
			captured.ReadPixels(new Rect(0, 0, rtW, rtH), 0, 0);
			captured.Apply(false, false);
			return captured;
		} finally {
			RenderTexture.active = prevActive;
			if (_rig != null) {
				_rig.SetActive(false);
			}
			if (_camera != null) {
				_camera.targetTexture = null;
			}
			RenderTexture.ReleaseTemporary(rt);
		}
	}
}
