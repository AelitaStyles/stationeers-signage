// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Reflection;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Loads and caches the embedded Signage AssetBundle (<c>Signage.Assets.signage.assets</c>)
/// via <see cref="EmbeddedBundleLoader"/>.
/// </summary>
internal static class SignageAssetBundle {
	public const string BundleRootName = "Signage_BundleModel";
	private const string BundleFileName = "signage.assets";
	private const string EmbeddedBundleResource = "Signage.Assets." + BundleFileName;

	private static AssetBundle _cachedBundle;

	/// <summary>
	/// Returns the loaded Signage AssetBundle, loading from the embedded assembly resource once.
	/// </summary>
	public static AssetBundle Load() {
		if (_cachedBundle != null) return _cachedBundle;
		_cachedBundle = EmbeddedBundleLoader.LoadEmbedded(Assembly.GetExecutingAssembly(), BundleFileName, EmbeddedBundleResource);
		return _cachedBundle;
	}

	/// <summary>
	/// Unloads the cached AssetBundle on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		if (_cachedBundle != null) {
			_cachedBundle.Unload(false);
			_cachedBundle = null;
		}
	}

	/// <summary>
	/// Finds the first matching GameObject asset in the bundle by direct name or filename match.
	/// </summary>
	public static GameObject FindAssetByNames(AssetBundle bundle, params string[] candidates) =>
		EmbeddedBundleLoader.FindAssetByNames(bundle, candidates);
}
