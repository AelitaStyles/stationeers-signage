// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using BepInEx.Configuration;

namespace Signage.Config;

/// <summary>
/// BepInEx configuration entries for custom picture uploads, caching, and local artwork folders.
/// </summary>
public static class SignageConfig {
	public static ConfigEntry<bool> AllowCustomUploads { get; private set; }
	public static ConfigEntry<int> MaxUploadBytes { get; private set; }
	public static ConfigEntry<int> MaxTextureDimension { get; private set; }
	public static ConfigEntry<int> MaxPictureCacheMb { get; private set; }
	public static ConfigEntry<int> MaxUploadsPerMinute { get; private set; }
	public static ConfigEntry<string> CustomPicturesFolder { get; private set; }

	/// <summary>
	/// Binds all Signage configuration entries to the plugin's BepInEx ConfigFile.
	/// </summary>
	public static void Bind(ConfigFile config) {
		AllowCustomUploads = config.Bind(
			"Pictures",
			"AllowCustomUploads",
			true,
			"Allow players to upload custom images (server only)."
		);

		MaxUploadBytes = config.Bind(
			"Pictures",
			"MaxUploadBytes",
			512 * 1024,
			new ConfigDescription(
				"Max uploaded image size in bytes (up to 960 KB).",
				new AcceptableValueRange<int>(32 * 1024, 960 * 1024)
			)
		);

		MaxTextureDimension = config.Bind(
			"Pictures",
			"MaxTextureDimension",
			1024,
			new ConfigDescription(
				"Max width or height in pixels for uploaded images.",
				new AcceptableValueRange<int>(128, 2048)
			)
		);

		MaxPictureCacheMb = config.Bind(
			"Pictures",
			"MaxPictureCacheMb",
			128,
			new ConfigDescription(
				"Max disk cache size in MB for synced images.",
				new AcceptableValueRange<int>(16, 1024)
			)
		);

		MaxUploadsPerMinute = config.Bind(
			"Pictures",
			"MaxUploadsPerMinute",
			8,
			new ConfigDescription(
				"Max custom image uploads per player per minute (server only).",
				new AcceptableValueRange<int>(1, 60)
			)
		);

		string defaultFolder = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
			"My Games",
			"Stationeers",
			"CustomPictures"
		);

		CustomPicturesFolder = config.Bind(
			"Pictures",
			"CustomPicturesFolder",
			defaultFolder,
			"Local folder scanned for custom PNG/JPG images."
		);
	}

	/// <summary>
	/// Returns (and creates if needed) the content-addressed disk cache directory for custom picture blobs.
	/// </summary>
	public static string GetCacheDirectory() {
		string baseDir = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
			"My Games",
			"Stationeers",
			"CustomPicturesCache"
		);
		Directory.CreateDirectory(baseDir);
		return baseDir;
	}
}
