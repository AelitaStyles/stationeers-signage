// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Compat;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Pictures;

/// <summary>
/// Builtin picture pool combining vanilla PictureFrame artwork with optional ads
/// extracted from compatible mods (such as Mon-O-Rail).
/// </summary>
public static class BuiltinPictureRegistry {
	private static readonly List<byte[]> BaseVanillaBytes = new();
	private static readonly List<byte[]> ModExtraBytes = new();
	private static readonly List<byte[]> CombinedBytes = new();
	private static readonly Dictionary<int, Texture2D> DecodedTextureCache = new();
	private static bool _vanillaPicturesScanned;
	private static bool _modPicturesScanned;

	/// <summary>
	/// Captures vanilla PictureFrame image bytes from StreamingAssets and discovers optional mod ads.
	/// </summary>
	public static void Initialize(IEnumerable<PictureFrame> allPictureFrames) {
		ClearDecodedTextures();
		EnsureVanillaPicturesLoaded();
		EnsureModPicturesDiscovered();
		RebuildCombinedList();

		if (allPictureFrames != null) {
			foreach (PictureFrame pf in allPictureFrames) {
				AppendModPicturesToFrame(pf);
			}
		}
	}

	/// <summary>
	/// Destroys all decoded builtin picture textures and clears the cache on prefab reset or teardown.
	/// </summary>
	internal static void ClearDecodedTextures() {
		foreach (Texture2D tex in DecodedTextureCache.Values) {
			if (tex != null) {
				Object.Destroy(tex);
			}
		}
		DecodedTextureCache.Clear();
	}

	/// <summary>
	/// Appends any discovered mod ads onto a live PictureFrame's list without shifting vanilla indices.
	/// Called from PictureFrame.Start because vanilla replaces PicturesToChooseFrom at Start time.
	/// </summary>
	public static void AppendModPicturesToFrame(PictureFrame frame) {
		EnsureModPicturesDiscovered();
		if (frame?.PicturesToChooseFrom == null || ModExtraBytes.Count == 0) return;
		foreach (byte[] extra in ModExtraBytes) {
			if (extra != null && extra.Length > 0 && !frame.PicturesToChooseFrom.Contains(extra)) {
				frame.PicturesToChooseFrom.Add(extra);
			}
		}
	}

	/// <summary>
	/// Returns the ordered list of encoded builtin picture bytes for the given frame or global pool.
	/// </summary>
	public static IReadOnlyList<byte[]> GetAllBuiltinPictures(PictureFrame frame = null) {
		EnsureVanillaPicturesLoaded();
		EnsureModPicturesDiscovered();
		if (frame != null && frame.PicturesToChooseFrom != null && frame.PicturesToChooseFrom.Count > 0) {
			AppendModPicturesToFrame(frame);
			return frame.PicturesToChooseFrom;
		}
		return CombinedBytes;
	}

	/// <summary>
	/// Decodes and caches a builtin picture texture by index.
	/// </summary>
	public static Texture2D GetBuiltinTexture(int index) {
		IReadOnlyList<byte[]> list = GetAllBuiltinPictures();
		if (list == null || list.Count == 0) return null;
		int clamped = ((index % list.Count) + list.Count) % list.Count;

		if (DecodedTextureCache.TryGetValue(clamped, out Texture2D cached) && cached != null) {
			return cached;
		}

		byte[] bytes = list[clamped];
		if (bytes == null || bytes.Length == 0) return null;

		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignageBuiltin_{clamped}",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4
		};
		if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: true)) {
			Object.Destroy(tex);
			return null;
		}

		DecodedTextureCache[clamped] = tex;
		return tex;
	}

	private static void RebuildCombinedList() {
		CombinedBytes.Clear();
		CombinedBytes.AddRange(BaseVanillaBytes);
		foreach (byte[] bytes in ModExtraBytes) {
			if (bytes != null && bytes.Length > 0) {
				CombinedBytes.Add(bytes);
			}
		}
	}

	private static void EnsureVanillaPicturesLoaded() {
		if (_vanillaPicturesScanned) return;
		_vanillaPicturesScanned = true;

		BaseVanillaBytes.Clear();
		string root = Path.Combine(Application.streamingAssetsPath, "PictureFrameImages");
		LoadVanillaFolder(Path.Combine(root, "LandScape"));
		LoadVanillaFolder(Path.Combine(root, "Portrait"));
		RebuildCombinedList();
	}

	private static void LoadVanillaFolder(string folderPath) {
		try {
			if (!Directory.Exists(folderPath)) return;
			foreach (string file in Directory.GetFiles(folderPath, "*.png").OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
				byte[] bytes = File.ReadAllBytes(file);
				if (bytes != null && bytes.Length > 0) {
					BaseVanillaBytes.Add(bytes);
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Could not read vanilla PictureFrameImages from '{folderPath}': {ex.Message}");
		}
	}

	private static void EnsureModPicturesDiscovered() {
		if (_modPicturesScanned || GameManager.IsBatchMode) return;
		if (MonorailCompat.FindBundle() == null) return;
		_modPicturesScanned = true;

		try {
			ModExtraBytes.AddRange(MonorailAdExtractor.ExtractAdPngs());
			RebuildCombinedList();
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Optional Mon-O-Rail ad discovery failed (safe to ignore): {ex.Message}");
		}
	}
}
