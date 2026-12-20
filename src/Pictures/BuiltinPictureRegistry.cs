// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Icons;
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
	private static readonly Dictionary<string, byte[]> RegisteredModArtwork = new(StringComparer.Ordinal);
	private static readonly List<string> RegisteredModArtworkOrder = new();
	private static readonly Dictionary<string, Texture2D> DecodedModArtworkCache = new(StringComparer.Ordinal);
	private static bool _vanillaPicturesScanned;
	private static bool _modPicturesScanned;
	private static bool _embeddedBuiltinsLoaded;

	/// <summary>
	/// Loads all images embedded under <c>Assets/Images/Builtins/</c> into the keyed builtin artwork collection.
	/// Safe to call multiple times and on headless servers.
	/// </summary>
	public static void EnsureEmbeddedBuiltinsLoaded() {
		if (_embeddedBuiltinsLoaded) return;
		_embeddedBuiltinsLoaded = true;
		BuiltinPictureLoader.LoadEmbeddedBuiltins(RegisterModArtwork);
	}

	/// <summary>
	/// Registers a keyed mod artwork image (e.g. <c>"mymod:poster"</c>) that stays stable across mod load orders.
	/// </summary>
	public static bool RegisterModArtwork(string key, byte[] imageBytes) {
		string cleanKey = IconRegistry.SanitizeKey(key);
		if (string.IsNullOrEmpty(cleanKey) || imageBytes == null || imageBytes.Length == 0) {
			return false;
		}
		byte[] copy = new byte[imageBytes.Length];
		Buffer.BlockCopy(imageBytes, 0, copy, 0, imageBytes.Length);

		if (!RegisteredModArtwork.ContainsKey(cleanKey)) {
			RegisteredModArtworkOrder.Add(cleanKey);
		}
		RegisteredModArtwork[cleanKey] = copy;
		if (DecodedModArtworkCache.TryGetValue(cleanKey, out Texture2D oldTex) && oldTex != null) {
			Object.Destroy(oldTex);
		}
		DecodedModArtworkCache.Remove(cleanKey);
		return true;
	}

	/// <summary>Returns <c>true</c> when <paramref name="key"/> is a registered mod artwork entry.</summary>
	public static bool HasModArtwork(string key) {
		EnsureEmbeddedBuiltinsLoaded();
		return !string.IsNullOrEmpty(key) && RegisteredModArtwork.ContainsKey(key);
	}

	/// <summary>Returns the ordered keys of all mod-registered artwork entries.</summary>
	public static IReadOnlyList<string> GetAllModArtworkKeys() {
		EnsureEmbeddedBuiltinsLoaded();
		return RegisteredModArtworkOrder;
	}

	/// <summary>Tries to read the raw encoded image bytes for a mod-registered artwork key.</summary>
	public static bool TryGetModArtworkBytes(string key, out byte[] bytes) {
		EnsureEmbeddedBuiltinsLoaded();
		if (!string.IsNullOrEmpty(key) && RegisteredModArtwork.TryGetValue(key, out bytes) && bytes != null && bytes.Length > 0) {
			return true;
		}
		bytes = null;
		return false;
	}

	/// <summary>Lazily decodes and caches a texture for a mod-registered artwork key.</summary>
	public static Texture2D GetModArtworkTexture(string key) {
		if (GameManager.IsBatchMode || string.IsNullOrEmpty(key)) return null;
		EnsureEmbeddedBuiltinsLoaded();
		if (DecodedModArtworkCache.TryGetValue(key, out Texture2D cached) && cached != null) {
			return cached;
		}
		if (!TryGetModArtworkBytes(key, out byte[] bytes)) {
			return null;
		}
		Texture2D tex = DecodeTexture($"SignageModArt_{key}", bytes);
		if (tex != null) {
			DecodedModArtworkCache[key] = tex;
		}
		return tex;
	}

	/// <summary>
	/// Captures vanilla PictureFrame image bytes from StreamingAssets and discovers optional mod ads.
	/// </summary>
	public static void Initialize(IEnumerable<PictureFrame> allPictureFrames) {
		ClearDecodedTextures();
		EnsureEmbeddedBuiltinsLoaded();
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
		DestroyTextureCache(DecodedTextureCache);
		DestroyTextureCache(DecodedModArtworkCache);
	}

	private static void DestroyTextureCache<TKey>(Dictionary<TKey, Texture2D> cache) {
		foreach (Texture2D tex in cache.Values.Where(t => t != null)) {
			Object.Destroy(tex);
		}
		cache.Clear();
	}

	/// <summary>
	/// Appends any discovered mod ads onto a live PictureFrame's list without shifting vanilla indices.
	/// Called from PictureFrame.Start because vanilla replaces PicturesToChooseFrom at Start time.
	/// </summary>
	public static void AppendModPicturesToFrame(PictureFrame frame) {
		EnsureModPicturesDiscovered();
		if (frame == null || frame.PicturesToChooseFrom == null || ModExtraBytes.Count == 0) return;
		for (int i = 0; i < ModExtraBytes.Count; i++) {
			byte[] extra = ModExtraBytes[i];
			if (extra != null && extra.Length > 0 && !frame.PicturesToChooseFrom.Contains(extra)) {
				frame.PicturesToChooseFrom.Add(extra);
			}
		}
	}

	/// <summary>
	/// Returns <c>true</c> when <paramref name="index"/> refers to one of vanilla Stationeers'
	/// pre-squashed 1024x1024 <c>PictureFrameImages</c> rather than an appended mod ad.
	/// </summary>
	public static bool IsVanillaFramePicture(PictureFrame frame, int index) {
		if (frame == null || frame.PicturesToChooseFrom == null || frame.PicturesToChooseFrom.Count == 0) return false;
		int count = frame.PicturesToChooseFrom.Count;
		int clamped = ((index % count) + count) % count;
		byte[] entry = frame.PicturesToChooseFrom[clamped];
		return entry != null && !ModExtraBytes.Contains(entry);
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
		if (GameManager.IsBatchMode) return null;
		IReadOnlyList<byte[]> list = GetAllBuiltinPictures();
		if (list == null || list.Count == 0) return null;
		int clamped = ((index % list.Count) + list.Count) % list.Count;

		if (DecodedTextureCache.TryGetValue(clamped, out Texture2D cached) && cached != null) {
			return cached;
		}

		byte[] bytes = list[clamped];
		if (bytes == null || bytes.Length == 0) return null;

		Texture2D tex = DecodeTexture($"SignageBuiltin_{clamped}", bytes);
		if (tex != null) {
			DecodedTextureCache[clamped] = tex;
		}
		return tex;
	}

	private static Texture2D DecodeTexture(string name, byte[] bytes) {
		Texture2D tex = new(2, 2, TextureFormat.RGBA32, mipChain: true) {
			name = name,
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.HideAndDontSave
		};
		if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: true)) {
			Object.Destroy(tex);
			return null;
		}
		return tex;
	}

	private static void RebuildCombinedList() {
		CombinedBytes.Clear();
		CombinedBytes.AddRange(BaseVanillaBytes);
		for (int i = 0; i < ModExtraBytes.Count; i++) {
			byte[] bytes = ModExtraBytes[i];
			if (bytes != null && bytes.Length > 0) {
				CombinedBytes.Add(bytes);
			}
		}
	}

	private static void EnsureVanillaPicturesLoaded() {
		if (_vanillaPicturesScanned) return;
		_vanillaPicturesScanned = true;
		BuiltinPictureLoader.LoadVanillaPictures(BaseVanillaBytes);
		RebuildCombinedList();
	}

	private static void EnsureModPicturesDiscovered() {
		if (_modPicturesScanned) return;
		if (BuiltinPictureLoader.TryDiscoverModPictures(ModExtraBytes)) {
			_modPicturesScanned = true;
			RebuildCombinedList();
		}
	}
}
