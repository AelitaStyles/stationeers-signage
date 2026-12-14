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

	private static readonly EmbeddedBundleHandle Handle = new(
		Assembly.GetExecutingAssembly(),
		BundleFileName,
		EmbeddedBundleResource
	);

	/// <summary>
	/// Returns the loaded Signage AssetBundle, loading from the embedded assembly resource once.
	/// </summary>
	public static AssetBundle Load() => Handle.Load();

	/// <summary>
	/// Unloads the cached AssetBundle on plugin teardown.
	/// </summary>
	internal static void Shutdown() => Handle.Unload(unloadAllLoadedObjects: false);
}
