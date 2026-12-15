// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Reflection;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Loads and caches the embedded Signage <c>.glb</c> models and <c>.dds.gz</c>/<c>.png</c> textures
/// via <see cref="EmbeddedAssetPack"/>.
/// </summary>
internal static class SignageAssetBundle {
	public const string BundleRootName = "Signage_BundleModel";

	private static readonly EmbeddedAssetPack AssetPack = new(
		Assembly.GetExecutingAssembly(),
		"Signage.Assets."
	);

	/// <summary>Resolves and caches a dormant template <see cref="GameObject"/> from an embedded <c>.glb</c> model.</summary>
	public static GameObject LoadModel(params string[] candidates) => AssetPack.LoadModel(candidates);

	/// <summary>Resolves an embedded <c>.glb</c> model and returns its first <see cref="Mesh"/>.</summary>
	public static Mesh LoadMesh(params string[] candidates) => AssetPack.LoadMesh(candidates);

	/// <summary>Loads and caches an embedded texture (<c>.dds.gz</c>, <c>.dds</c>, or <c>.png</c>).</summary>
	public static Texture2D LoadTexture(params string[] candidates) => AssetPack.LoadTexture(candidates);

	/// <summary>Unloads cached embedded assets on plugin teardown.</summary>
	internal static void Shutdown() => AssetPack.Unload();
}
