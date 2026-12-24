// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Manages local user artwork discovery, content-addressed SHA-256 disk caching,
/// client-side URL import, and DXT-compressed VRAM texture caching with LRU eviction.
/// </summary>
public static class PictureCache {
	/// <summary>
	/// Maximum number of decoded custom artwork textures retained in VRAM before LRU eviction.
	/// </summary>
	public const int MaxLoadedVramTextures = 48;

	/// <summary>
	/// Maximum number of decoded animated GIFs retained in memory before LRU eviction.
	/// </summary>
	public const int MaxLoadedAnimatedPictures = 8;

	private const float RequestTimeoutSeconds = 15f;

	/// <summary>LRU-tracked static texture cached in VRAM.</summary>
	private sealed class CachedTextureEntry {
		public Texture2D Texture;
		public float LastUsedTime;
	}

	/// <summary>LRU-tracked animated picture handle cached in memory.</summary>
	private sealed class CachedAnimationEntry {
		public AnimatedPicture Animation;
		public float LastUsedTime;
	}

	private static readonly Dictionary<string, CachedTextureEntry> LoadedTextures = new();
	private static readonly Dictionary<string, CachedAnimationEntry> LoadedAnimations = new();
	private static readonly Dictionary<string, float> PendingRequests = new();
	private static Texture2D _placeholderTexture;

	/// <summary>
	/// Raised on the caller thread after a validated custom artwork blob is written to the local disk cache.
	/// </summary>
	public static event Action<string> OnBlobAvailable;

	/// <summary>
	/// Shared lightweight placeholder texture shown while custom artwork is downloading or queued for decode.
	/// </summary>
	public static Texture2D GetPlaceholderTexture() {
		if (_placeholderTexture != null) return _placeholderTexture;
		const int size = 32;
		Texture2D tex = new(size, size, TextureFormat.RGBA32, false) {
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Point,
			hideFlags = HideFlags.HideAndDontSave
		};
		Color32 dark = new(28, 31, 38, 255);
		Color32 grid = new(36, 40, 49, 255);
		Color32[] px = new Color32[size * size];
		for (int y = 0; y < size; y++) {
			for (int x = 0; x < size; x++) {
				px[y * size + x] = ((x + y) & 7) == 0 ? grid : dark;
			}
		}
		tex.SetPixels32(px);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		_placeholderTexture = tex;
		return _placeholderTexture;
	}

	/// <summary>
	/// Creates the user CustomPictures directory, README, and cache folder on disk if missing.
	/// </summary>
	public static void EnsureFoldersExist() => PictureDiskStore.EnsureFoldersExist();

	/// <summary>
	/// Lists PNG, JPEG, and WebP files (and optionally GIF files for Picture Circuitboards)
	/// in the user's CustomPictures folder sorted alphabetically.
	/// </summary>
	public static List<FileInfo> ListUserArtworkFiles(bool includeGifs = false) =>
		PictureDiskStore.ListUserArtworkFiles(includeGifs);

	/// <summary>
	/// Returns the content-addressed cache file path for a validated SHA-256 hex digest.
	/// </summary>
	public static string GetBlobPath(string sha256Hex) => PictureDiskStore.GetBlobPath(sha256Hex);

	/// <summary>
	/// Returns true when the given SHA-256 blob is present in the local disk cache.
	/// </summary>
	public static bool HasCachedBlob(string sha256Hex) => PictureDiskStore.HasCachedBlob(sha256Hex);

	/// <summary>
	/// Reads a cached blob from disk and updates its last-access timestamp for LRU quota enforcement.
	/// </summary>
	public static bool TryReadCachedBlob(string sha256Hex, out byte[] bytes) =>
		PictureDiskStore.TryReadCachedBlob(sha256Hex, out bytes);

	/// <summary>
	/// Atomically writes a validated artwork blob to disk, clears any in-flight request, and notifies listeners.
	/// </summary>
	public static bool StoreValidatedBlob(string sha256Hex, byte[] bytes) {
		if (!PictureDiskStore.WriteValidatedBlob(sha256Hex, bytes)) {
			return false;
		}
		PendingRequests.Remove(sha256Hex);
		OnBlobAvailable?.Invoke(sha256Hex);
		return true;
	}

	/// <summary>
	/// Returns true when the cached blob for <paramref name="sha256Hex"/> is a GIF or WebP container
	/// (restricted to Picture Circuitboards for animated playback).
	/// Checks loaded animations first, then peeks only the first 12 bytes on disk.
	/// </summary>
	public static bool IsCachedBlobGif(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return false;
		if (LoadedAnimations.ContainsKey(sha256Hex)) return true;
		return PictureDiskStore.IsCachedBlobAnimatedContainer(sha256Hex);
	}

	/// <summary>
	/// Returns a previously decoded VRAM texture if cached and touches its LRU timestamp.
	/// </summary>
	public static Texture2D TryGetLoadedTexture(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return null;
		if (LoadedTextures.TryGetValue(sha256Hex, out CachedTextureEntry entry) && entry.Texture != null) {
			entry.LastUsedTime = Time.unscaledTime;
			return entry.Texture;
		}
		return null;
	}

	/// <summary>
	/// Returns a previously decoded animated GIF handle if cached and touches its LRU timestamp.
	/// </summary>
	public static AnimatedPicture TryGetLoadedAnimation(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return null;
		if (LoadedAnimations.TryGetValue(sha256Hex, out CachedAnimationEntry entry)
			&& entry.Animation != null
			&& entry.Animation.Texture != null) {
			entry.LastUsedTime = Time.unscaledTime;
			return entry.Animation;
		}
		return null;
	}

	/// <summary>
	/// Uploads a pre-decoded GIF into a single-texture <see cref="AnimatedPicture"/> and caches it.
	/// Must be called on the Unity main thread.
	/// </summary>
	public static AnimatedPicture CacheDecodedAnimation(string sha256Hex, DecodedGif decoded) {
		AnimatedPicture existing = TryGetLoadedAnimation(sha256Hex);
		if (existing != null) return existing;

		if (!PictureSanitizer.IsValidHash(sha256Hex) || decoded == null || decoded.FrameCount == 0) {
			return null;
		}

		AnimatedPicture anim = new(decoded);
		LoadedAnimations[sha256Hex] = new CachedAnimationEntry {
			Animation = anim,
			LastUsedTime = Time.unscaledTime
		};
		return anim;
	}

	/// <summary>
	/// Decodes pre-read blob bytes into a DXT-compressed, non-CPU-readable Texture2D (minimal RAM/VRAM footprint).
	/// </summary>
	public static Texture2D DecodeAndCacheTexture(string sha256Hex, byte[] bytes) {
		Texture2D existing = TryGetLoadedTexture(sha256Hex);
		if (existing != null) return existing;
		if (!IsDecodableStaticBlob(bytes)) return null;

		Texture2D tex = new(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(tex, bytes, false)) {
			UnityEngine.Object.Destroy(tex);
			return null;
		}

		FinalizeStaticTexture(tex);
		LoadedTextures[sha256Hex] = new CachedTextureEntry {
			Texture = tex,
			LastUsedTime = Time.unscaledTime
		};
		return tex;
	}

	private static bool IsDecodableStaticBlob(byte[] bytes) =>
		bytes != null
		&& bytes.Length > 0
		&& PictureSanitizer.TryReadHeaderDimensions(bytes, out DetectedImageFormat fmt, out int w, out int h)
		&& fmt != DetectedImageFormat.Gif
		&& fmt != DetectedImageFormat.WebP
		&& w <= PictureSanitizer.MaxProtocolTextureDimension
		&& h <= PictureSanitizer.MaxProtocolTextureDimension;

	private static void FinalizeStaticTexture(Texture2D tex) {
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		tex.hideFlags = HideFlags.HideAndDontSave;
		// DXT1/DXT5 GPU compression requires dimensions divisible by 4
		if ((tex.width & 3) == 0 && (tex.height & 3) == 0) {
			tex.Compress(highQuality: false);
		}
		// Release CPU-side pixel buffer immediately after GPU upload
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
	}

	/// <summary>
	/// Evicts least-recently-used VRAM textures and animated GIFs not referenced by any currently nearby target.
	/// </summary>
	public static void EvictUnusedTextures(HashSet<string> activeHashes) {
		EvictOldestTextures(activeHashes);
		EvictOldestAnimations(activeHashes);
	}

	private static void EvictOldestTextures(HashSet<string> activeHashes) {
		if (LoadedTextures.Count <= MaxLoadedVramTextures) return;

		var candidates = LoadedTextures
			.Where(kv => activeHashes == null || !activeHashes.Contains(kv.Key))
			.OrderBy(kv => kv.Value.LastUsedTime)
			.ToList();

		int toRemove = LoadedTextures.Count - MaxLoadedVramTextures;
		for (int i = 0; i < candidates.Count && toRemove > 0; i++) {
			LoadedTextures.Remove(candidates[i].Key);
			Texture2D tex = candidates[i].Value.Texture;
			if (tex != null) UnityEngine.Object.Destroy(tex);
			toRemove--;
		}
	}

	private static void EvictOldestAnimations(HashSet<string> activeHashes) {
		if (LoadedAnimations.Count <= MaxLoadedAnimatedPictures) return;

		var candidates = LoadedAnimations
			.Where(kv => activeHashes == null || !activeHashes.Contains(kv.Key))
			.OrderBy(kv => kv.Value.LastUsedTime)
			.ToList();

		int toRemove = LoadedAnimations.Count - MaxLoadedAnimatedPictures;
		for (int i = 0; i < candidates.Count && toRemove > 0; i++) {
			LoadedAnimations.Remove(candidates[i].Key);
			candidates[i].Value.Animation?.Dispose();
			toRemove--;
		}
	}

	/// <summary>
	/// Records a network blob request as in-flight; returns false if a non-expired request is already pending.
	/// </summary>
	public static bool MarkRequestInFlight(string sha256Hex) {
		float now = Time.unscaledTime;
		if (PendingRequests.TryGetValue(sha256Hex, out float sentAt) && now - sentAt < RequestTimeoutSeconds) {
			return false;
		}
		PendingRequests[sha256Hex] = now;
		return true;
	}

	/// <summary>
	/// Clears an in-flight network blob request once received or cancelled.
	/// </summary>
	public static void ClearRequestInFlight(string sha256Hex) => PendingRequests.Remove(sha256Hex);

	/// <summary>
	/// Destroys all decoded custom artwork textures in VRAM and clears pending network requests on world unload.
	/// </summary>
	internal static void ClearSessionState() {
		foreach (CachedTextureEntry entry in LoadedTextures.Values) {
			if (entry?.Texture != null) {
				UnityEngine.Object.Destroy(entry.Texture);
			}
		}
		LoadedTextures.Clear();

		foreach (CachedAnimationEntry entry in LoadedAnimations.Values) {
			entry?.Animation?.Dispose();
		}
		LoadedAnimations.Clear();

		PendingRequests.Clear();
	}

	/// <summary>
	/// Releases all cached VRAM textures and the shared placeholder texture on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		ClearSessionState();
		if (_placeholderTexture != null) {
			UnityEngine.Object.Destroy(_placeholderTexture);
			_placeholderTexture = null;
		}
		OnBlobAvailable = null;
	}

	/// <summary>
	/// Downloads an image from an HTTP/HTTPS URL on the client, validates &amp; sanitises it,
	/// and returns the resulting safe bytes + SHA-256 hash ready for local caching &amp; server upload.
	/// </summary>
	public static UniTask<(bool ok, byte[] bytes, string hash, string error)> DownloadAndSanitizeUrlAsync(
		string url,
		bool preferAlpha,
		bool allowGif = false
	) => PictureUrlDownloader.DownloadAndSanitizeUrlAsync(url, preferAlpha, allowGif);
}
