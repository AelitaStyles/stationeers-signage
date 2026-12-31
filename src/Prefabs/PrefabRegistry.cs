// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Compat;
using Signage.Pictures;
using Signage.TankLabels;
using Signage.Tape;
using Stationeers.PrefabKit;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Coordinates one-time registration of all Signage prefabs (sign variants, tape kits,
/// phosphor spray cans, picture decals, and console circuitboards) once vanilla prefabs have loaded.
/// </summary>
public static class PrefabRegistry {
	public const string KitSignStandard = "ItemKitSign";
	public const string KitSignBacklit = "ItemKitSignBacklit";
	public const string KitPictureFrame = "ItemKitPictureFrame";
	public const string KitTape = "ItemKitTape";
	public const string KitHazardTape = "ItemKitHazardTape";
	public const string KitChevronTape = "ItemKitChevronTape";
	public const string KitTankLabel = "ItemTankLabel";

	private static readonly List<Object> GeneratedAssets = new();
	private static bool _registered;

	/// <summary>
	/// Records a prefab-owned procedural mesh, material, or texture so <see cref="Reset"/> destroys it cleanly.
	/// </summary>
	internal static T TrackGeneratedAsset<T>(T asset) where T : Object {
		if (asset != null) {
			GeneratedAssets.Add(asset);
		}
		return asset;
	}

	/// <summary>
	/// Registers all Signage prefabs if vanilla prefabs are loaded. Safe to invoke multiple times.
	/// </summary>
	public static void RegisterAllPrefabs() {
		if (_registered) return;
		if (Prefab.Find<MultiConstructor>(KitSignStandard) == null) return;
		_registered = true;

		try {
			CableLabelsCompat.TryInstall(SignagePlugin.HarmonyInstance);
			ModularConsoleCompat.TryInstall(SignagePlugin.HarmonyInstance);
			SignPrefabBuilder.BuildAll();
			SignDecalPrefabBuilder.BuildAll();
			BannerFlagPrefabBuilder.BuildAll();
			TankLabelPrefabBuilder.BuildAll();
			TapePrefabBuilder.BuildAll();
			PhosphorCanPrefabBuilder.BuildAll();
			PictureDecalPrefabBuilder.BuildAll();
			CircuitboardPrefabBuilder.BuildAll();

			SignagePlugin.Log?.LogInfo("Registered all sign variants, tape kits, phosphor spray cans, picture decals, and console circuitboards.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogError($"Failed while registering prefabs: {ex}");
		}
	}

	/// <summary>
	/// Resets prefab registration and destroys generated thumbnail and casing caches on <see cref="Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() {
		_registered = false;
		PrefabCloneHelper.Reset();
		SignCasingAtlas.Reset();
		TapeStrip.ResetStaticCaches();
		TapeRoll.ResetThumbnailCache();
		TankLabelMeshBuilder.ResetCache();
		TankLabelPrefabBuilder.Reset();
		BannerFlagPrefabBuilder.Reset();
		CircuitboardPrefabBuilder.Reset();
		BuiltinPictureRegistry.ClearDecodedTextures();
		PrefabCacheCleanup.DestroyAndClear(GeneratedAssets);
	}
}
