// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using UnityEngine;
using KitRenderer = Stationeers.PrefabKit.PrefabThumbnailRenderer;
using KitRegistry = Stationeers.PrefabKit.PrefabRegistryHelper;

namespace Signage.Prefabs;

/// <summary>
/// Thin facade delegating Signage custom prefab thumbnail rendering to <see cref="Stationeers.PrefabKit.PrefabThumbnailRenderer"/>.
/// </summary>
public static class PrefabThumbnailRenderer {
	/// <summary>
	/// Renders an alpha-cropped 3D thumbnail sprite for <paramref name="target"/> from <paramref name="viewDir"/>.
	/// </summary>
	public static Sprite RenderSprite(
		Thing target,
		Vector3 viewDir,
		float cameraRollDeg = 0f,
		float padRatio = 0.04f,
		int renderSize = 256
	) => KitRenderer.RenderSprite(
		target,
		viewDir,
		cameraRollDeg,
		padRatio,
		renderSize,
		softShadows: true,
		ambientLight: new Color(0.14f, 0.14f, 0.16f)
	);

	/// <summary>
	/// Renders and assigns a 512px thumbnail sprite to <paramref name="prefab"/> and syncs fabricator UI entries.
	/// </summary>
	public static void AssignRenderedThumbnail(
		Thing prefab,
		Vector3 viewDir,
		float cameraRollDeg = 0f,
		float padRatio = 0.04f
	) => KitRenderer.AssignRenderedThumbnail(prefab, viewDir, cameraRollDeg, padRatio, renderSize: 512);

	/// <summary>
	/// Re-applies rendered sprites for all tracked custom prefabs once fabricator UI entries exist.
	/// </summary>
	public static void SyncAllInputPrefabsThumbnails() => KitRenderer.SyncAllInputPrefabsThumbnails();

	/// <summary>
	/// Updates the matching InputPrefabs UI entry sprite for <paramref name="prefab"/> if present.
	/// </summary>
	public static void SyncInputPrefabsThumbnail(Thing prefab) => KitRegistry.SyncInputPrefabsThumbnail(prefab);
}
