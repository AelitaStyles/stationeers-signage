// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Signage.Config;
using UnityEngine;
using UnityEngine.Networking;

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

	private sealed class CachedTextureEntry {
		public Texture2D Texture;
		public float LastUsedTime;
	}

	private sealed class CachedAnimationEntry {
		public AnimatedPicture Animation;
		public float LastUsedTime;
	}

	private static readonly Dictionary<string, CachedTextureEntry> LoadedTextures = new();
	private static readonly Dictionary<string, CachedAnimationEntry> LoadedAnimations = new();
	private static readonly Dictionary<string, float> PendingRequests = new();
	private static readonly object DiskLock = new();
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
		Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) {
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Point
		};
		Color32 dark = new(28, 31, 38, 255);
		Color32 grid = new(36, 40, 49, 255);
		Color32[] px = new Color32[size * size];
		for (int y = 0; y < size; y++) {
			for (int x = 0; x < size; x++) {
				bool diag = ((x + y) & 7) == 0;
				px[y * size + x] = diag ? grid : dark;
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
	public static void EnsureFoldersExist() {
		try {
			string userDir = SignageConfig.CustomPicturesFolder.Value;
			Directory.CreateDirectory(userDir);
			string readmePath = Path.Combine(userDir, "README.txt");
			if (!File.Exists(readmePath)) {
				File.WriteAllText(
					readmePath,
					"Place .png, .jpg, or .webp files here for Picture Frames, Picture Signs, Decals, and Picture Circuitboards.\n"
					+ "Animated .gif and animated .webp files placed here are also supported on Picture Circuitboards.\n"
				);
			}
			SignageConfig.GetCacheDirectory();
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Could not initialise CustomPictures folders: {ex.Message}");
		}
	}

	/// <summary>
	/// Lists PNG, JPEG, and WebP files (and optionally GIF files for Picture Circuitboards)
	/// in the user's CustomPictures folder sorted alphabetically.
	/// </summary>
	public static List<FileInfo> ListUserArtworkFiles(bool includeGifs = false) {
		EnsureFoldersExist();
		try {
			DirectoryInfo dir = new DirectoryInfo(SignageConfig.CustomPicturesFolder.Value);
			if (!dir.Exists) return new List<FileInfo>();
			return dir.GetFiles()
				.Where(f => {
					string ext = f.Extension.ToLowerInvariant();
					return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp" || (includeGifs && ext == ".gif");
				})
				.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
				.ToList();
		} catch {
			return new List<FileInfo>();
		}
	}

	/// <summary>
	/// Returns the content-addressed cache file path for a validated SHA-256 hex digest.
	/// </summary>
	public static string GetBlobPath(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) {
			throw new ArgumentException("Invalid SHA-256 hash", nameof(sha256Hex));
		}
		return Path.Combine(SignageConfig.GetCacheDirectory(), $"{sha256Hex}.bin");
	}

	/// <summary>
	/// Returns true when the given SHA-256 blob is present in the local disk cache.
	/// </summary>
	public static bool HasCachedBlob(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return false;
		return File.Exists(GetBlobPath(sha256Hex));
	}

	/// <summary>
	/// Reads a cached blob from disk and updates its last-access timestamp for LRU quota enforcement.
	/// </summary>
	public static bool TryReadCachedBlob(string sha256Hex, out byte[] bytes) {
		bytes = null;
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return false;
		string path = GetBlobPath(sha256Hex);
		lock (DiskLock) {
			if (!File.Exists(path)) return false;
			bytes = File.ReadAllBytes(path);
			try {
				File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
			} catch {
				// Best-effort LRU timestamp update
			}
			return true;
		}
	}

	/// <summary>
	/// Atomically writes a validated artwork blob to disk, clears any in-flight request, and notifies listeners.
	/// </summary>
	public static bool StoreValidatedBlob(string sha256Hex, byte[] bytes) {
		if (!PictureSanitizer.IsValidHash(sha256Hex) || bytes == null || bytes.Length == 0) {
			return false;
		}

		string path = GetBlobPath(sha256Hex);
		lock (DiskLock) {
			if (!File.Exists(path)) {
				EnforceCacheQuota(bytes.Length);
				string tmp = path + ".tmp";
				File.WriteAllBytes(tmp, bytes);
				if (File.Exists(path)) {
					File.Delete(tmp);
				} else {
					File.Move(tmp, path);
				}
			}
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

		string path = GetBlobPath(sha256Hex);
		lock (DiskLock) {
			if (!File.Exists(path)) return false;
			try {
				byte[] header = new byte[12];
				using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
				int read = fs.Read(header, 0, header.Length);
				if (read < 6) return false;
				if (GifDecoder.HasGifSignature(header)) return true;
				return read == 12 && WebPContainer.HasWebPSignature(header);
			} catch {
				return false;
			}
		}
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

		if (bytes == null || bytes.Length == 0) return null;
		if (!PictureSanitizer.TryReadHeaderDimensions(bytes, out DetectedImageFormat fmt, out int w, out int h)
			|| fmt == DetectedImageFormat.Gif
			|| fmt == DetectedImageFormat.WebP
			|| w > PictureSanitizer.MaxProtocolTextureDimension
			|| h > PictureSanitizer.MaxProtocolTextureDimension) {
			return null;
		}

		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(tex, bytes, false)) {
			UnityEngine.Object.Destroy(tex);
			return null;
		}

		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;

		// DXT1/DXT5 GPU compression requires dimensions divisible by 4
		if ((tex.width & 3) == 0 && (tex.height & 3) == 0) {
			tex.Compress(highQuality: false);
		}
		// Release CPU-side pixel buffer immediately after GPU upload
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

		LoadedTextures[sha256Hex] = new CachedTextureEntry {
			Texture = tex,
			LastUsedTime = Time.unscaledTime
		};
		return tex;
	}

	/// <summary>
	/// Evicts least-recently-used VRAM textures and animated GIFs not referenced by any currently nearby target.
	/// </summary>
	public static void EvictUnusedTextures(HashSet<string> activeHashes) {
		if (LoadedTextures.Count > MaxLoadedVramTextures) {
			var candidates = LoadedTextures
				.Where(kv => activeHashes == null || !activeHashes.Contains(kv.Key))
				.OrderBy(kv => kv.Value.LastUsedTime)
				.ToList();

			int toRemove = LoadedTextures.Count - MaxLoadedVramTextures;
			for (int i = 0; i < candidates.Count && toRemove > 0; i++) {
				string key = candidates[i].Key;
				Texture2D tex = candidates[i].Value.Texture;
				LoadedTextures.Remove(key);
				if (tex != null) UnityEngine.Object.Destroy(tex);
				toRemove--;
			}
		}

		if (LoadedAnimations.Count > MaxLoadedAnimatedPictures) {
			var animCandidates = LoadedAnimations
				.Where(kv => activeHashes == null || !activeHashes.Contains(kv.Key))
				.OrderBy(kv => kv.Value.LastUsedTime)
				.ToList();

			int toRemove = LoadedAnimations.Count - MaxLoadedAnimatedPictures;
			for (int i = 0; i < animCandidates.Count && toRemove > 0; i++) {
				string key = animCandidates[i].Key;
				AnimatedPicture anim = animCandidates[i].Value.Animation;
				LoadedAnimations.Remove(key);
				anim?.Dispose();
				toRemove--;
			}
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
	public static async UniTask<(bool ok, byte[] bytes, string hash, string error)> DownloadAndSanitizeUrlAsync(
		string url,
		bool preferAlpha,
		bool allowGif = false
	) {
		var (urlValid, uri, err) = await UniTask.RunOnThreadPool(() => {
			bool valid = PictureSanitizer.TryValidateImportUrl(url, out Uri parsed, out string validationErr);
			return (valid, parsed, validationErr);
		});
		await UniTask.SwitchToMainThread();
		if (!urlValid) {
			return (false, null, null, err);
		}

		using UnityWebRequest req = UnityWebRequest.Get(uri);
		req.timeout = 15;
		req.redirectLimit = 3;

		UnityWebRequestAsyncOperation op = req.SendWebRequest();
		while (!op.isDone) {
			if (req.downloadedBytes > (ulong)PictureSanitizer.MaxRawSourceBytes) {
				req.Abort();
				return (false, null, null, $"Image too large (max {PictureSanitizer.MaxRawSourceBytes / (1024 * 1024)} MB).");
			}
			await UniTask.Yield();
		}

		if (req.result != UnityWebRequest.Result.Success) {
			return (false, null, null, $"Download failed: {req.error}");
		}

		byte[] raw = req.downloadHandler?.data;
		if (raw == null || raw.Length == 0) {
			return (false, null, null, "Empty response.");
		}

		if (!PictureSanitizer.TrySanitizeForUpload(raw, preferAlpha, out byte[] sanitized, out string hash, out string sanErr, allowGif: allowGif)) {
			return (false, null, null, sanErr);
		}

		StoreValidatedBlob(hash, sanitized);
		return (true, sanitized, hash, null);
	}

	private static void EnforceCacheQuota(int incomingBytes) {
		try {
			long maxBytes = (long)SignageConfig.MaxPictureCacheMb.Value * 1024L * 1024L;
			DirectoryInfo dir = new DirectoryInfo(SignageConfig.GetCacheDirectory());
			FileInfo[] files = dir.GetFiles("*.bin");
			long total = files.Sum(f => f.Length) + incomingBytes;
			if (total <= maxBytes) return;

			foreach (FileInfo f in files.OrderBy(f => f.LastAccessTimeUtc)) {
				if (total <= maxBytes) break;
				long len = f.Length;
				try {
					f.Delete();
					total -= len;
				} catch {
					// Ignore locked file
				}
			}
		} catch {
			// Non-fatal
		}
	}
}
