// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using Signage.Compat;
using Signage.Icons;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Discovers embedded Signage builtin artwork, vanilla StreamingAssets PictureFrame images,
/// and optional Mon-O-Rail station advertisement textures.
/// </summary>
internal static class BuiltinPictureLoader {
	private const string EmbeddedBuiltinResourcePrefix = "Signage.Assets.Images.Builtins.";

	/// <summary>Loads all embedded built-in artwork resources from the mod assembly and passes each to <paramref name="registerCallback"/>.</summary>
	internal static void LoadEmbeddedBuiltins(Func<string, byte[], bool> registerCallback) {
		Assembly asm = typeof(BuiltinPictureLoader).Assembly;
		string[] resources = asm.GetManifestResourceNames();
		if (resources == null || resources.Length == 0) return;

		Array.Sort(resources, StringComparer.OrdinalIgnoreCase);
		int loaded = 0;
		for (int i = 0; i < resources.Length; i++) {
			if (TryLoadSingleEmbedded(asm, resources[i], registerCallback)) {
				loaded++;
			}
		}

		if (loaded > 0) {
			SignagePlugin.Log?.LogInfo($"Loaded {loaded} built-in Signage image(s).");
		}
	}

	private static bool TryLoadSingleEmbedded(Assembly asm, string resName, Func<string, byte[], bool> registerCallback) {
		string key = BuildEmbeddedArtworkKey(resName);
		if (string.IsNullOrEmpty(key)) return false;

		byte[] bytes = EmbeddedAssetPack.ReadEmbeddedResource(asm, resName);
		return bytes != null && bytes.Length > 0 && registerCallback(key, bytes);
	}

	private static string BuildEmbeddedArtworkKey(string resourceName) {
		if (string.IsNullOrEmpty(resourceName)
			|| !resourceName.StartsWith(EmbeddedBuiltinResourcePrefix, StringComparison.OrdinalIgnoreCase)) {
			return string.Empty;
		}

		string fileName = resourceName.Substring(EmbeddedBuiltinResourcePrefix.Length);
		string ext = Path.GetExtension(fileName);
		if (!IsSupportedBuiltinExtension(ext)) return string.Empty;

		string stem = fileName.Substring(0, fileName.Length - ext.Length);
		if (string.IsNullOrWhiteSpace(stem)) return string.Empty;

		return IconRegistry.SanitizeKey(IconRegistry.BuiltinPrefix + SanitizeStem(stem));
	}

	private static bool IsSupportedBuiltinExtension(string ext) =>
		string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase);

	private static string SanitizeStem(string stem) {
		StringBuilder sb = new(stem.Length);
		for (int i = 0; i < stem.Length; i++) {
			char c = stem[i];
			sb.Append(char.IsControl(c) || c == '|' || c == ',' || char.IsWhiteSpace(c) ? '_' : c);
		}
		return sb.ToString();
	}

	/// <summary>Populates <paramref name="destination"/> with vanilla Stationeers PictureFrame PNG bytes from StreamingAssets.</summary>
	internal static void LoadVanillaPictures(List<byte[]> destination) {
		destination.Clear();
		string root = Path.Combine(Application.streamingAssetsPath, "PictureFrameImages");
		LoadVanillaFolder(Path.Combine(root, "LandScape"), destination);
		LoadVanillaFolder(Path.Combine(root, "Portrait"), destination);
	}

	private static void LoadVanillaFolder(string folderPath, List<byte[]> destination) {
		try {
			if (!Directory.Exists(folderPath)) return;
			foreach (string file in Directory.GetFiles(folderPath, "*.png").OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
				byte[] bytes = File.ReadAllBytes(file);
				if (bytes != null && bytes.Length > 0) {
					destination.Add(bytes);
				}
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Could not read vanilla PictureFrameImages from '{folderPath}': {ex.Message}");
		}
	}

	/// <summary>Attempts to extract optional Mon-O-Rail advertisement PNGs into <paramref name="destination"/>.</summary>
	internal static bool TryDiscoverModPictures(List<byte[]> destination) {
		if (GameManager.IsBatchMode || MonorailCompat.FindBundle() == null) return false;
		try {
			destination.AddRange(MonorailAdExtractor.ExtractAdPngs());
			return true;
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Optional Mon-O-Rail ad discovery failed (safe to ignore): {ex.Message}");
			return true;
		}
	}
}
