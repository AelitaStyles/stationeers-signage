// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Signage.Config;

namespace Signage.Pictures;

/// <summary>
/// Thread-safe content-addressed disk store and user artwork folder scanner for custom pictures.
/// </summary>
internal static class PictureDiskStore {
	private static readonly object DiskLock = new();

	/// <summary>Ensures the user artwork folder, README, and cache directory exist on disk.</summary>
	internal static void EnsureFoldersExist() {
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

	/// <summary>Lists supported artwork files in the user's custom pictures folder, sorted by name.</summary>
	internal static List<FileInfo> ListUserArtworkFiles(bool includeGifs) {
		EnsureFoldersExist();
		try {
			DirectoryInfo dir = new(SignageConfig.CustomPicturesFolder.Value);
			if (!dir.Exists) return new List<FileInfo>();
			return dir.GetFiles()
				.Where(f => IsSupportedArtworkFile(f.Extension, includeGifs))
				.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
				.ToList();
		} catch {
			return new List<FileInfo>();
		}
	}

	private static bool IsSupportedArtworkFile(string ext, bool includeGifs) {
		string lower = ext.ToLowerInvariant();
		return lower is ".png" or ".jpg" or ".jpeg" or ".webp" || (includeGifs && lower == ".gif");
	}

	/// <summary>Returns the content-addressed disk path for a validated SHA-256 hex blob key.</summary>
	internal static string GetBlobPath(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) {
			throw new ArgumentException("Invalid SHA-256 hash", nameof(sha256Hex));
		}
		return Path.Combine(SignageConfig.GetCacheDirectory(), $"{sha256Hex}.bin");
	}

	/// <summary>Returns <c>true</c> when a cached blob for <paramref name="sha256Hex"/> exists on disk.</summary>
	internal static bool HasCachedBlob(string sha256Hex) =>
		PictureSanitizer.IsValidHash(sha256Hex) && File.Exists(GetBlobPath(sha256Hex));

	/// <summary>Reads a cached blob from disk and updates its last-access timestamp for LRU eviction.</summary>
	internal static bool TryReadCachedBlob(string sha256Hex, out byte[] bytes) {
		bytes = null;
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return false;
		string path = GetBlobPath(sha256Hex);
		lock (DiskLock) {
			if (!File.Exists(path)) return false;
			bytes = File.ReadAllBytes(path);
			TryTouchLastAccess(path);
			return true;
		}
	}

	/// <summary>Atomically writes a validated blob to the disk cache, enforcing the configured quota.</summary>
	internal static bool WriteValidatedBlob(string sha256Hex, byte[] bytes) {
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
		return true;
	}

	/// <summary>Checks whether a cached blob's file header matches a GIF or WebP container.</summary>
	internal static bool IsCachedBlobAnimatedContainer(string sha256Hex) {
		string path = GetBlobPath(sha256Hex);
		lock (DiskLock) {
			if (!File.Exists(path)) return false;
			try {
				byte[] header = new byte[12];
				using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
				int read = fs.Read(header, 0, header.Length);
				if (read < 6) return false;
				return GifDecoder.HasGifSignature(header) || (read == 12 && WebPContainer.HasWebPSignature(header));
			} catch {
				return false;
			}
		}
	}

	private static void TryTouchLastAccess(string path) {
		try {
			File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
		} catch {
			// Best-effort LRU timestamp update
		}
	}

	private static void EnforceCacheQuota(int incomingBytes) {
		try {
			long maxBytes = (long)SignageConfig.MaxPictureCacheMb.Value * 1024L * 1024L;
			DirectoryInfo dir = new(SignageConfig.GetCacheDirectory());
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
