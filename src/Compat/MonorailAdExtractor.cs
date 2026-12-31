// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.UI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Assets.Scripts;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Compat;

/// <summary>
/// Discovers optional Mon-O-Rail station advertisement prefabs and extracts or snapshots
/// them into PNG bytes for the Builtin picture pool. Zero hard dependency on TrainMod.
/// </summary>
public static class MonorailAdExtractor {
	private static readonly Regex ContentNumberRegex = new(
		@"modularstationcontent(\d+)",
		RegexOptions.IgnoreCase | RegexOptions.Compiled,
		TimeSpan.FromMilliseconds(250)
	);

	/// <summary>
	/// Extracts all Mon-O-Rail ad textures from monorail.assets if loaded, returning PNG byte arrays.
	/// </summary>
	public static List<byte[]> ExtractAdPngs() {
		List<byte[]> results = new();
		if (GameManager.IsBatchMode) return results;
		AssetBundle bundle = MonorailCompat.FindBundle();
		if (bundle == null) return results;

		List<(int sortNum, string assetName)> contentAssets = FindSortedAdAssets(bundle);
		for (int i = 0; i < contentAssets.Count; i++) {
			GameObject prefab = bundle.LoadAsset<GameObject>(contentAssets[i].assetName);
			if (prefab == null) continue;

			byte[] pngBytes = MonorailAdCapture.ExtractOrRenderAdPng(prefab);
			if (pngBytes.Length > 0) {
				results.Add(pngBytes);
			}
		}

		if (results.Count > 0) {
			SignagePlugin.Log?.LogInfo($"Discovered {results.Count} Mon-O-Rail ad textures for the Builtin picture pool.");
		}
		return results;
	}

	private static List<(int sortNum, string assetName)> FindSortedAdAssets(AssetBundle bundle) {
		List<(int sortNum, string assetName)> assets = new();
		string[] allNames = bundle.GetAllAssetNames();
		for (int i = 0; i < allNames.Length; i++) {
			string name = allNames[i];
			if (name.IndexOf("modularstationcontent", StringComparison.OrdinalIgnoreCase) < 0
				|| !name.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) {
				continue;
			}
			Match m = ContentNumberRegex.Match(name);
			int num = m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : int.MaxValue;
			assets.Add((num, name));
		}

		assets.Sort((a, b) => a.sortNum != b.sortNum
			? a.sortNum.CompareTo(b.sortNum)
			: string.Compare(a.assetName, b.assetName, StringComparison.OrdinalIgnoreCase));
		return assets;
	}
}

/// <summary>Captures or encodes artwork textures from Mon-O-Rail station ad prefabs.</summary>
internal static class MonorailAdCapture {
	/// <summary>Extracts a direct artwork texture or renders an offscreen UI snapshot of <paramref name="prefab"/> to PNG bytes.</summary>
	internal static byte[] ExtractOrRenderAdPng(GameObject prefab) {
		RawImage[] rawImages = prefab.GetComponentsInChildren<RawImage>(true);
		Image[] images = prefab.GetComponentsInChildren<Image>(true);
		bool hasText = prefab.GetComponentsInChildren<TMP_Text>(true).Length > 0
			|| prefab.GetComponentsInChildren<Text>(true).Length > 0;

		// Pure image ad: copy the largest texture directly so no offscreen canvas clipping occurs
		if (!hasText && TryFindLargestTexture(rawImages, images, minDim: 128, out Texture2D directTex, out Rect directRect)) {
			return OffscreenUiCapture.EncodeTextureToPng(directTex, directRect);
		}

		ComputeRenderDimensions(prefab, out int renderW, out int renderH);
		byte[] rendered = OffscreenUiCapture.RenderUiPrefabToPng(prefab, renderW, renderH);
		if (rendered.Length > 0) {
			return rendered;
		}

		return TryFindLargestTexture(rawImages, images, minDim: 1, out Texture2D fallbackTex, out Rect fallbackRect)
			? OffscreenUiCapture.EncodeTextureToPng(fallbackTex, fallbackRect)
			: Array.Empty<byte>();
	}

	private static void ComputeRenderDimensions(GameObject prefab, out int renderW, out int renderH) {
		renderW = 1024;
		renderH = 512;
		if (prefab.transform is not RectTransform prefabRt) return;

		Vector2 sz = prefabRt.rect.size;
		if (sz.x < 32f || sz.y < 32f) return;

		float aspect = sz.x / sz.y;
		if (aspect >= 1f) {
			renderW = 1024;
			renderH = Mathf.Clamp(Mathf.RoundToInt(1024f / aspect), 256, 1024);
		} else {
			renderH = 1024;
			renderW = Mathf.Clamp(Mathf.RoundToInt(1024f * aspect), 256, 1024);
		}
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

		ConsiderRawImages(rawImages, minDim, ref bestTex, ref bestRect, ref bestArea);
		ConsiderSprites(images, minDim, ref bestTex, ref bestRect, ref bestArea);
		return bestTex != null;
	}

	private static void ConsiderRawImages(RawImage[] rawImages, int minDim, ref Texture2D bestTex, ref Rect bestRect, ref int bestArea) {
		for (int i = 0; i < rawImages.Length; i++) {
			if (rawImages[i].texture is not Texture2D t || t.width < minDim || t.height < minDim) continue;
			int area = t.width * t.height;
			if (area > bestArea) {
				bestTex = t;
				bestRect = new Rect(0f, 0f, t.width, t.height);
				bestArea = area;
			}
		}
	}

	private static void ConsiderSprites(Image[] images, int minDim, ref Texture2D bestTex, ref Rect bestRect, ref int bestArea) {
		for (int i = 0; i < images.Length; i++) {
			Sprite sprite = images[i].sprite;
			if (sprite == null || sprite.texture == null) continue;
			Rect r = sprite.textureRect;
			if (r.width < minDim || r.height < minDim) continue;
			int area = Mathf.RoundToInt(r.width * r.height);
			if (area > bestArea) {
				bestTex = sprite.texture;
				bestRect = r;
				bestArea = area;
			}
		}
	}
}
