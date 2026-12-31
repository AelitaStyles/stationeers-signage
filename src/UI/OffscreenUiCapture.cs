// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

using Stationeers.ScreenKit;
using Stationeers.UiKit;

namespace Signage.UI;

/// <summary>
/// Off-screen Unity camera and <see cref="RenderTexture"/> helpers for capturing UI prefabs
/// and cropped textures to PNG bytes. Safe to call on headless servers (returns an empty array).
/// </summary>
public static class OffscreenUiCapture {
	private static readonly Color DefaultBackgroundColor = new(0.05f, 0.06f, 0.08f, 1f);

	/// <summary>
	/// Encodes the full <paramref name="src"/> texture to PNG bytes via a temporary
	/// <see cref="RenderTexture"/>, or returns an empty array on headless builds.
	/// </summary>
	public static byte[] EncodeTextureToPng(Texture2D src) =>
		src == null ? Array.Empty<byte>() : EncodeTextureToPng(src, new Rect(0f, 0f, src.width, src.height));

	/// <summary>
	/// Copies a rectangular region of <paramref name="src"/> (in top-left pixel coordinates)
	/// to a temporary <see cref="RenderTexture"/> and encodes it as PNG bytes.
	/// Returns an empty array on headless builds or when <paramref name="src"/> is <c>null</c>.
	/// </summary>
	public static byte[] EncodeTextureToPng(Texture2D src, Rect cropRect) {
		if (UiPrimitives.IsHeadless || src == null || src.width <= 0 || src.height <= 0) {
			return Array.Empty<byte>();
		}

		int x = Mathf.Clamp(Mathf.RoundToInt(cropRect.x), 0, src.width - 1);
		int yTop = Mathf.Clamp(Mathf.RoundToInt(cropRect.y), 0, src.height - 1);
		int w = Mathf.Clamp(Mathf.RoundToInt(cropRect.width), 1, src.width - x);
		int h = Mathf.Clamp(Mathf.RoundToInt(cropRect.height), 1, src.height - yTop);
		int yBottom = src.height - yTop - h;

		RenderTexture rt = RenderTexture.GetTemporary(
			src.width,
			src.height,
			0,
			RenderTextureFormat.ARGB32,
			RenderTextureReadWrite.sRGB
		);
		RenderTexture prev = RenderTexture.active;
		Texture2D readable = null;
		try {
			Graphics.Blit(src, rt);
			RenderTexture.active = rt;
			readable = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
			readable.ReadPixels(new Rect(x, yBottom, w, h), 0, 0);
			readable.Apply(updateMipmaps: false);
			return ImageConversion.EncodeToPNG(readable) ?? Array.Empty<byte>();
		} finally {
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(rt);
			if (readable != null) {
				Object.DestroyImmediate(readable);
			}
		}
	}

	/// <summary>
	/// Instantiates <paramref name="prefab"/> onto an isolated off-screen canvas and renders it
	/// to PNG bytes at the requested pixel dimensions.
	/// Returns an empty array on headless builds or if capture fails.
	/// </summary>
	public static byte[] RenderUiPrefabToPng(
		GameObject prefab,
		int width,
		int height,
		Color? backgroundColor = null,
		int captureLayer = 31
	) {
		if (UiPrimitives.IsHeadless || prefab == null || width <= 0 || height <= 0) {
			return Array.Empty<byte>();
		}

		GameObject rig = null;
		Camera cam = null;
		RenderTexture rt = null;
		Texture2D readable = null;
		RenderTexture prevActive = RenderTexture.active;
		try {
			rig = new GameObject("UiKit_OffscreenCaptureRig");
			rig.transform.position = new Vector3(0f, -9500f, 0f);

			cam = CreateCaptureCamera(
				rig.transform,
				captureLayer,
				width,
				height,
				backgroundColor ?? DefaultBackgroundColor,
				out rt
			);
			GameObject canvasGo = CreateCaptureCanvas(rig.transform, cam, width, height);
			InstantiateFullStretch(prefab, canvasGo.transform);
			SetLayerRecursively(canvasGo.transform, captureLayer);

			Canvas.ForceUpdateCanvases();
			LayoutRebuilder.ForceRebuildLayoutImmediate(canvasGo.transform as RectTransform);
			Canvas.ForceUpdateCanvases();

			cam.Render();

			RenderTexture.active = rt;
			readable = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false);
			readable.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
			readable.Apply(updateMipmaps: false);
			return ImageConversion.EncodeToPNG(readable) ?? Array.Empty<byte>();
		} catch (Exception) {
			return Array.Empty<byte>();
		} finally {
			CleanupCaptureRig(cam, rt, readable, rig, prevActive);
		}
	}

	private static void CleanupCaptureRig(
		Camera cam,
		RenderTexture rt,
		Texture2D readable,
		GameObject rig,
		RenderTexture prevActive
	) {
		if (cam != null) {
			cam.targetTexture = null;
		}
		RenderTexture.active = prevActive;
		if (rt != null) {
			RenderTexture.ReleaseTemporary(rt);
		}
		if (readable != null) {
			Object.DestroyImmediate(readable);
		}
		if (rig != null) {
			Object.DestroyImmediate(rig);
		}
	}

	private static Camera CreateCaptureCamera(
		Transform parent,
		int captureLayer,
		int width,
		int height,
		Color backgroundColor,
		out RenderTexture rt
	) {
		GameObject camGo = new("Camera");
		camGo.transform.SetParent(parent, false);
		camGo.transform.localPosition = new Vector3(0f, 0f, -10f);
		Camera cam = camGo.AddComponent<Camera>();
		cam.enabled = false;
		cam.orthographic = true;
		cam.orthographicSize = 5f;
		cam.nearClipPlane = 0.1f;
		cam.farClipPlane = 100f;
		cam.clearFlags = CameraClearFlags.SolidColor;
		cam.backgroundColor = backgroundColor;
		cam.cullingMask = 1 << captureLayer;

		rt = RenderTexture.GetTemporary(width, height, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
		cam.targetTexture = rt;
		cam.aspect = (float)width / height;
		return cam;
	}

	private static GameObject CreateCaptureCanvas(Transform parent, Camera cam, int width, int height) {
		GameObject canvasGo = new("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
		canvasGo.transform.SetParent(parent, false);
		Canvas canvas = canvasGo.GetComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceCamera;
		canvas.worldCamera = cam;
		canvas.planeDistance = 5f;

		CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = new Vector2(width, height);
		scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
		return canvasGo;
	}

	private static void InstantiateFullStretch(GameObject prefab, Transform parent) {
		GameObject instance = Object.Instantiate(prefab, parent, false);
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
	}

	private static void SetLayerRecursively(Transform root, int layer) {
		root.gameObject.layer = layer;
		for (int i = 0; i < root.childCount; i++) {
			SetLayerRecursively(root.GetChild(i), layer);
		}
	}
}
