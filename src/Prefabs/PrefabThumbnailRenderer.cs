// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Renders alpha-cropped 3D inventory/crafting/Stationpedia thumbnails for custom Signage prefabs
/// (Phosphor Spray Cans, Marking Tape, Hazard Tape, Chevron Tape) using an isolated off-screen camera.
/// </summary>
public static class PrefabThumbnailRenderer {
	private static readonly List<Thing> CustomThumbnailPrefabs = new();

	/// <summary>
	/// Renders an alpha-cropped 3D thumbnail sprite for <paramref name="target"/> from <paramref name="viewDir"/>.
	/// </summary>
	public static Sprite RenderSprite(
		Thing target,
		Vector3 viewDir,
		float cameraRollDeg = 0f,
		float padRatio = 0.04f,
		int renderSize = 256
	) {
		if (target == null || GameManager.IsBatchMode) return null;
		try {
			Texture2D tex = RenderThumbnailTexture(target, viewDir, cameraRollDeg, padRatio, renderSize);
			if (tex != null) {
				return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Thumbnail render failed for {target.PrefabName}: {ex.Message}");
		}
		return null;
	}

	/// <summary>
	/// Renders and assigns a 512px thumbnail sprite to <paramref name="prefab"/> and syncs fabricator UI entries.
	/// </summary>
	public static void AssignRenderedThumbnail(
		Thing prefab,
		Vector3 viewDir,
		float cameraRollDeg = 0f,
		float padRatio = 0.04f
	) {
		if (prefab == null || GameManager.IsBatchMode) return;
		if (!CustomThumbnailPrefabs.Contains(prefab)) {
			CustomThumbnailPrefabs.Add(prefab);
		}

		Sprite sprite = RenderSprite(prefab, viewDir, cameraRollDeg, padRatio, renderSize: 512);
		if (sprite != null) {
			prefab.Thumbnail = sprite;
			prefab.Thumbnails = new[] { sprite };
			SyncInputPrefabsThumbnail(prefab);
		}
	}

	/// <summary>
	/// Re-applies rendered sprites for all tracked custom prefabs once fabricator UI entries exist.
	/// </summary>
	public static void SyncAllInputPrefabsThumbnails() {
		foreach (Thing prefab in CustomThumbnailPrefabs) {
			SyncInputPrefabsThumbnail(prefab);
		}
	}

	/// <summary>
	/// Updates the matching InputPrefabs UI entry sprite for <paramref name="prefab"/> if present.
	/// </summary>
	public static void SyncInputPrefabsThumbnail(Thing prefab) {
		if (prefab?.Thumbnail == null || InputPrefabs.PrefabReferences == null) {
			return;
		}
		if (InputPrefabs.PrefabReferences.TryGetValue(prefab.PrefabHash, out PrefabReference prefabRef)
			&& prefabRef != null
			&& prefabRef.Thumbnail != null) {
			prefabRef.Thumbnail.sprite = prefab.Thumbnail;
		}
	}

	private static Texture2D RenderThumbnailTexture(Thing prefab, Vector3 viewDir, float cameraRollDeg, float padRatio, int size) {
		const int previewLayer = 30;

		if (!TryClonePrefabToStage(prefab, previewLayer, out GameObject stage, out Bounds worldBounds)) {
			return null;
		}

		GameObject camGo = new GameObject("Signage_ThumbCam");
		Camera cam = camGo.AddComponent<Camera>();
		cam.enabled = false;
		cam.cullingMask = 1 << previewLayer;
		cam.clearFlags = CameraClearFlags.SolidColor;
		cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
		cam.orthographic = false;
		cam.fieldOfView = 32f;
		cam.allowMSAA = true;
		cam.allowHDR = false;
		cam.nearClipPlane = 0.01f;
		cam.farClipPlane = 20f;

		Vector3 dir = viewDir.sqrMagnitude > 0.001f ? viewDir.normalized : new Vector3(-0.52f, 0.32f, 0.79f).normalized;
		float radius = Mathf.Max(0.01f, worldBounds.extents.magnitude);
		float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
		camGo.transform.position = worldBounds.center + dir * dist;
		camGo.transform.LookAt(worldBounds.center, Vector3.up);
		if (Mathf.Abs(cameraRollDeg) > 0.01f) {
			camGo.transform.Rotate(0f, 0f, cameraRollDeg, Space.Self);
		}

		GameObject keyLightGo = new GameObject("Signage_ThumbKeyLight");
		Light keyLight = keyLightGo.AddComponent<Light>();
		keyLight.type = LightType.Directional;
		keyLight.color = new Color(1f, 0.98f, 0.95f);
		keyLight.intensity = 1.15f;
		keyLight.shadows = LightShadows.Soft;
		keyLight.shadowStrength = 0.85f;
		keyLight.cullingMask = 1 << previewLayer;
		keyLightGo.transform.rotation = Quaternion.LookRotation((worldBounds.center - camGo.transform.position + new Vector3(0.4f, -0.5f, 0.1f)).normalized);

		List<(Light Light, int PrevMask)> maskedLights = MaskSceneLights(previewLayer, keyLight);

		RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
		RenderTexture prevRt = RenderTexture.active;
		AmbientMode prevAmbientMode = RenderSettings.ambientMode;
		Color prevAmbientLight = RenderSettings.ambientLight;
		float prevReflectionIntensity = RenderSettings.reflectionIntensity;
		try {
			RenderSettings.ambientMode = AmbientMode.Flat;
			RenderSettings.ambientLight = new Color(0.14f, 0.14f, 0.16f);
			RenderSettings.reflectionIntensity = 0.2f;

			cam.targetTexture = rt;
			RenderTexture.active = rt;
			cam.Render();

			Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
			tex.ReadPixels(new Rect(0f, 0f, size, size), 0, 0);
			tex.Apply(false);

			Rect crop = ComputeAlphaCropRect(tex, padRatio);
			int cropW = (int)crop.width;
			int cropH = (int)crop.height;
			Texture2D croppedTex = new Texture2D(cropW, cropH, TextureFormat.RGBA32, true);
			croppedTex.SetPixels(tex.GetPixels((int)crop.x, (int)crop.y, cropW, cropH));
			croppedTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			Object.DestroyImmediate(tex);

			return croppedTex;
		} finally {
			foreach (var (other, prevMask) in maskedLights) {
				if (other != null) {
					other.cullingMask = prevMask;
				}
			}
			RenderSettings.ambientMode = prevAmbientMode;
			RenderSettings.ambientLight = prevAmbientLight;
			RenderSettings.reflectionIntensity = prevReflectionIntensity;
			cam.targetTexture = null;
			RenderTexture.active = prevRt;
			RenderTexture.ReleaseTemporary(rt);
			Object.DestroyImmediate(keyLightGo);
			Object.DestroyImmediate(camGo);
			Object.DestroyImmediate(stage);
		}
	}

	private static bool TryClonePrefabToStage(Thing prefab, int previewLayer, out GameObject stage, out Bounds worldBounds) {
		stage = new GameObject("Signage_ThumbStage") { layer = previewLayer };
		stage.transform.position = new Vector3(-5200f, -5200f, -5200f);
		worldBounds = default;
		bool hasBounds = false;

		foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true)) {
			if (mf.sharedMesh == null) continue;
			MeshRenderer mr = mf.GetComponent<MeshRenderer>();
			if (mr == null || !mr.enabled) continue;

			GameObject copy = new GameObject("ThumbPart") { layer = previewLayer };
			copy.transform.SetParent(stage.transform, false);
			copy.transform.localPosition = prefab.transform.InverseTransformPoint(mf.transform.position);
			copy.transform.localRotation = Quaternion.Inverse(prefab.transform.rotation) * mf.transform.rotation;
			copy.transform.localScale = mf.transform.lossyScale;

			copy.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
			MeshRenderer copyMr = copy.AddComponent<MeshRenderer>();
			copyMr.sharedMaterials = mr.sharedMaterials;

			if (!hasBounds) {
				worldBounds = copyMr.bounds;
				hasBounds = true;
			} else {
				worldBounds.Encapsulate(copyMr.bounds);
			}
		}

		if (!hasBounds) {
			Object.DestroyImmediate(stage);
			stage = null;
			return false;
		}
		return true;
	}

	private static List<(Light Light, int PrevMask)> MaskSceneLights(int previewLayer, Light excludeLight) {
		int layerBit = 1 << previewLayer;
		List<(Light Light, int PrevMask)> masked = new();
		foreach (Light other in Object.FindObjectsOfType<Light>()) {
			if (other != excludeLight && (other.cullingMask & layerBit) != 0) {
				masked.Add((other, other.cullingMask));
				other.cullingMask &= ~layerBit;
			}
		}
		return masked;
	}

	private static Rect ComputeAlphaCropRect(Texture2D tex, float padRatio) {
		int w = tex.width;
		int h = tex.height;
		Color32[] pixels = tex.GetPixels32();

		int minX = w;
		int minY = h;
		int maxX = -1;
		int maxY = -1;

		for (int y = 0; y < h; y++) {
			int row = y * w;
			for (int x = 0; x < w; x++) {
				if (pixels[row + x].a > 12) {
					if (x < minX) minX = x;
					if (x > maxX) maxX = x;
					if (y < minY) minY = y;
					if (y > maxY) maxY = y;
				}
			}
		}

		if (maxX < minX || maxY < minY) {
			return new Rect(0f, 0f, w, h);
		}

		int contentW = maxX - minX + 1;
		int contentH = maxY - minY + 1;
		int side = Mathf.CeilToInt(Mathf.Max(contentW, contentH) * (1f + padRatio * 2f));
		side = Mathf.Clamp(side, 16, Mathf.Min(w, h));

		float cx = (minX + maxX) * 0.5f;
		float cy = (minY + maxY) * 0.5f;
		int rx = Mathf.Clamp(Mathf.RoundToInt(cx - side * 0.5f), 0, w - side);
		int ry = Mathf.Clamp(Mathf.RoundToInt(cy - side * 0.5f), 0, h - side);
		return new Rect(rx, ry, side, side);
	}
}
