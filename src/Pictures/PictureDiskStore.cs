// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Signage.Core;
using Stationeers.MediaKit;

namespace Signage.Pictures;

/// <summary>
/// Thread-safe content-addressed disk store and user artwork folder scanner for custom pictures.
/// </summary>
internal static class PictureDiskStore {
	private static readonly string[] CacheExtensions = { ".bin" };
	private static readonly ContentAddressedDiskCache DiskCache = new(
		SignageConfig.GetCacheDirectory,
		useAccessTimeForLru: true
	);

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
	internal static string GetBlobPath(string sha256Hex) =>
		DiskCache.GetBlobPath(sha256Hex, ".bin");

	/// <summary>Returns <c>true</c> when a cached blob for <paramref name="sha256Hex"/> exists on disk.</summary>
	internal static bool HasCachedBlob(string sha256Hex) =>
		DiskCache.HasBlob(sha256Hex, ".bin");

	/// <summary>Reads a cached blob from disk and updates its last-access timestamp for LRU eviction.</summary>
	internal static bool TryReadCachedBlob(string sha256Hex, out byte[] bytes) =>
		DiskCache.TryReadBlob(sha256Hex, ".bin", out bytes);

	/// <summary>Atomically writes a validated blob to the disk cache, enforcing the configured quota.</summary>
	internal static bool WriteValidatedBlob(string sha256Hex, byte[] bytes) {
		long maxBytes = (long)SignageConfig.MaxPictureCacheMb.Value * 1024L * 1024L;
		return DiskCache.TryWriteBlob(
			sha256Hex,
			".bin",
			bytes,
			maxBytes,
			CacheExtensions,
			out _,
			out _
		);
	}

	/// <summary>Checks whether a cached blob's file header matches a GIF or WebP container.</summary>
	internal static bool IsCachedBlobAnimatedContainer(string sha256Hex) {
		if (!ContentAddressedDiskCache.IsValidSha256Hex(sha256Hex)) {
			return false;
		}
		string path = GetBlobPath(sha256Hex);
		if (!File.Exists(path)) {
			return false;
		}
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
