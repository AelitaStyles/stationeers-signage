using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Loads and caches the embedded/on-disk Signage AssetBundle (Assets/signage.assets)
/// and resolves prefab assets by candidate names.
/// </summary>
internal static class SignageAssetBundle {
	public const string BundleRootName = "Signage_BundleModel";
	private const string BundleFileName = "signage.assets";
	private const string BundleDiskPath = "Assets/" + BundleFileName;
	private const string EmbeddedBundleResource = "Signage.Assets." + BundleFileName;

	private static AssetBundle _cachedBundle;

	/// <summary>
	/// Returns the loaded Signage AssetBundle, loading from memory, disk, or embedded resource once.
	/// </summary>
	public static AssetBundle Load() {
		if (_cachedBundle != null) return _cachedBundle;

		foreach (AssetBundle loaded in AssetBundle.GetAllLoadedAssetBundles()) {
			if (loaded != null && string.Equals(loaded.name, BundleFileName, StringComparison.OrdinalIgnoreCase)) {
				_cachedBundle = loaded;
				return _cachedBundle;
			}
		}

		string modDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
		string diskPath = Path.Combine(modDir, BundleDiskPath);
		if (File.Exists(diskPath)) {
			_cachedBundle = AssetBundle.LoadFromFile(diskPath);
			if (_cachedBundle != null) {
				return _cachedBundle;
			}
		}

		byte[] data = PrefabUtils.ReadEmbeddedResource(Assembly.GetExecutingAssembly(), EmbeddedBundleResource);
		if (data != null) {
			_cachedBundle = AssetBundle.LoadFromMemory(data);
		}

		return _cachedBundle;
	}

	/// <summary>
	/// Finds the first matching GameObject asset in the bundle by direct name or filename match.
	/// </summary>
	public static GameObject FindAssetByNames(AssetBundle bundle, params string[] candidates) {
		if (bundle == null || candidates == null || candidates.Length == 0) return null;

		foreach (string candidate in candidates) {
			GameObject direct = bundle.LoadAsset<GameObject>(candidate);
			if (direct != null) return direct;
		}

		string[] allNames = bundle.GetAllAssetNames();
		foreach (string candidate in candidates) {
			foreach (string full in allNames) {
				string fileName = Path.GetFileNameWithoutExtension(full);
				if (string.Equals(fileName, candidate, StringComparison.OrdinalIgnoreCase)) {
					GameObject found = bundle.LoadAsset<GameObject>(full);
					if (found != null) return found;
				}
			}
		}

		return null;
	}
}
