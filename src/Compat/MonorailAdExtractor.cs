// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Signage.Prefabs;
using Stationeers.PrefabKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.Compat;

/// <summary>
/// Discovers optional Mon-O-Rail station advertisement prefabs and extracts or snapshots
/// them into PNG bytes for the Builtin picture pool. Zero hard dependency on TrainMod.
/// </summary>
public static class MonorailAdExtractor {
	/// <summary>
	/// Extracts all Mon-O-Rail ad textures from monorail.assets if loaded, returning PNG byte arrays.
	/// </summary>
	public static List<byte[]> ExtractAdPngs() {
		List<byte[]> results = new();
		AssetBundle bundle = MonorailCompat.FindBundle();
		if (bundle == null) return results;

		var contentAssets = new List<(int sortNum, string assetName)>();
		foreach (string name in bundle.GetAllAssetNames()) {
			if (name.IndexOf("modularstationcontent", StringComparison.OrdinalIgnoreCase) < 0) continue;
			if (!name.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;

			Match m = Regex.Match(name, @"modularstationcontent(\d+)", RegexOptions.IgnoreCase);
			int num = m.Success && int.TryParse(m.Groups[1].Value, out int parsed) ? parsed : int.MaxValue;
			contentAssets.Add((num, name));
		}

		if (contentAssets.Count == 0) return results;
		contentAssets.Sort((a, b) => a.sortNum != b.sortNum
			? a.sortNum.CompareTo(b.sortNum)
			: string.Compare(a.assetName, b.assetName, StringComparison.OrdinalIgnoreCase));

		foreach (var (_, assetName) in contentAssets) {
			GameObject prefab = bundle.LoadAsset<GameObject>(assetName);
			if (prefab == null) continue;

			byte[] pngBytes = ExtractOrRenderAdPng(prefab);
			if (pngBytes != null && pngBytes.Length > 0) {
				results.Add(pngBytes);
			}
		}

		if (results.Count > 0) {
			SignagePlugin.Log?.LogInfo($"Discovered {results.Count} Mon-O-Rail ad textures for the Builtin picture pool.");
		}
		return results;
	}

	private static byte[] ExtractOrRenderAdPng(GameObject prefab) {
		RawImage[] rawImages = prefab.GetComponentsInChildren<RawImage>(true);
		Image[] images = prefab.GetComponentsInChildren<Image>(true);
		bool hasText = prefab.GetComponentsInChildren<TMP_Text>(true).Length > 0
			|| prefab.GetComponentsInChildren<Text>(true).Length > 0;

		// Pure image ad: copy the largest texture directly so no offscreen canvas clipping occurs
		if (!hasText && TryFindLargestTexture(rawImages, images, minDim: 128, out Texture2D directTex, out Rect directRect)) {
			return EncodeTextureToPng(directTex, directRect);
		}

		int renderW = 1024;
		int renderH = 512;
		if (prefab.transform is RectTransform prefabRt) {
			Vector2 sz = prefabRt.rect.size;
			if (sz.x >= 32f && sz.y >= 32f) {
				float aspect = sz.x / sz.y;
				if (aspect >= 1f) {
					renderW = 1024;
					renderH = Mathf.Clamp(Mathf.RoundToInt(1024f / aspect), 256, 1024);
				} else {
					renderH = 1024;
					renderW = Mathf.Clamp(Mathf.RoundToInt(1024f * aspect), 256, 1024);
				}
			}
		}

		byte[] rendered = RenderUiPrefabToPng(prefab, renderW, renderH);
		if (rendered != null && rendered.Length > 0) {
			return rendered;
		}

		return TryFindLargestTexture(rawImages, images, minDim: 1, out Texture2D fallbackTex, out Rect fallbackRect)
			? EncodeTextureToPng(fallbackTex, fallbackRect)
			: null;
	}

	private static bool TryFindLargestTexture(
		RawImage[] rawImages,
		Image[] images,
		int minDim,
		out Texture2D bestTex,
		out Rect bestRect
	) {
		bestTex = null;
		bestRect = default;
		int bestArea = 0;

		foreach (RawImage ri in rawImages) {
			if (ri.texture is Texture2D t && t.width >= minDim && t.height >= minDim) {
				int area = t.width * t.height;
				if (area > bestArea) {
					bestTex = t;
					bestRect = new Rect(0f, 0f, t.width, t.height);
					bestArea = area;
				}
			}
		}

		foreach (Image img in images) {
			if (img.sprite != null && img.sprite.texture != null) {
				Rect r = img.sprite.textureRect;
				if (r.width >= minDim && r.height >= minDim) {
					int area = Mathf.RoundToInt(r.width * r.height);
					if (area > bestArea) {
						bestTex = img.sprite.texture;
						bestRect = r;
						bestArea = area;
					}
				}
			}
		}

		return bestTex != null;
	}

	private static byte[] EncodeTextureToPng(Texture2D src, Rect cropRect) {
		int w = Mathf.Max(1, Mathf.RoundToInt(cropRect.width));
		int h = Mathf.Max(1, Mathf.RoundToInt(cropRect.height));

		RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		RenderTexture prev = RenderTexture.active;
		Texture2D readable = null;
		try {
			Graphics.Blit(src, rt);
			RenderTexture.active = rt;
			readable = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
			readable.ReadPixels(new Rect(cropRect.x, src.height - cropRect.y - cropRect.height, w, h), 0, 0);
			readable.Apply(updateMipmaps: false);
			return ImageConversion.EncodeToPNG(readable);
		} finally {
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(rt);
			if (readable != null) Object.DestroyImmediate(readable);
		}
	}

	private static byte[] RenderUiPrefabToPng(GameObject prefab, int width, int height) {
		const int captureLayer = 31;
		GameObject rig = null;
		RenderTexture rt = null;
		Texture2D readable = null;
		RenderTexture prevActive = RenderTexture.active;
		try {
			rig = new GameObject("Signage_AdCaptureRig");
			rig.transform.position = new Vector3(0f, -9500f, 0f);

			GameObject camGo = new GameObject("Camera");
			camGo.transform.SetParent(rig.transform, false);
			camGo.transform.localPosition = new Vector3(0f, 0f, -10f);
			Camera cam = camGo.AddComponent<Camera>();
			cam.enabled = false;
			cam.orthographic = true;
			cam.orthographicSize = 5f;
			cam.nearClipPlane = 0.1f;
			cam.farClipPlane = 100f;
			cam.clearFlags = CameraClearFlags.SolidColor;
			cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
			cam.cullingMask = 1 << captureLayer;

			rt = RenderTexture.GetTemporary(width, height, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			cam.targetTexture = rt;
			cam.aspect = (float)width / height;

			GameObject canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
			canvasGo.transform.SetParent(rig.transform, false);
			Canvas canvas = canvasGo.GetComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceCamera;
			canvas.worldCamera = cam;
			canvas.planeDistance = 5f;
			CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(width, height);
			scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

			GameObject instance = Object.Instantiate(prefab, canvasGo.transform, false);
			instance.SetActive(true);
			if (instance.transform is RectTransform rtInst) {
				rtInst.anchorMin = Vector2.zero;
				rtInst.anchorMax = Vector2.one;
				rtInst.pivot = new Vector2(0.5f, 0.5f);
				rtInst.offsetMin = Vector2.zero;
				rtInst.offsetMax = Vector2.zero;
				rtInst.anchoredPosition = Vector2.zero;
				rtInst.localPosition = Vector3.zero;
				rtInst.localScale = Vector3.one;
			}
			PrefabRegistryHelper.SetLayerRecursively(canvasGo, captureLayer);

			Canvas.ForceUpdateCanvases();
			LayoutRebuilder.ForceRebuildLayoutImmediate(canvasGo.transform as RectTransform);
			Canvas.ForceUpdateCanvases();

			cam.Render();

			RenderTexture.active = rt;
			readable = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
			readable.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
			readable.Apply(updateMipmaps: false);
			cam.targetTexture = null;
			return ImageConversion.EncodeToPNG(readable);
		} catch {
			return null;
		} finally {
			RenderTexture.active = prevActive;
			if (rt != null) RenderTexture.ReleaseTemporary(rt);
			if (readable != null) Object.DestroyImmediate(readable);
			if (rig != null) Object.DestroyImmediate(rig);
		}
	}
}
