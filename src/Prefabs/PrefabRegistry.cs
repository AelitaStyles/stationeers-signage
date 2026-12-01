// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Objects;
using HarmonyLib;
using Signage.Compat;
using Signage.Pictures;
using Signage.Tape;
using KitThumbnailRenderer = Stationeers.PrefabKit.PrefabThumbnailRenderer;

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

	private static bool _registered;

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
		KitThumbnailRenderer.Reset();
		SignCasingAtlas.Reset();
		SignModelLoader.Reset();
		TapeStrip.ResetStaticCaches();
		TapeRoll.ResetThumbnailCache();
		BuiltinPictureRegistry.ClearDecodedTextures();
	}
}

/// <summary>
/// Resets Signage's prefab registration and generated caches whenever Stationeers clears its prefab table.
/// </summary>
[HarmonyPatch(typeof(Prefab), nameof(Prefab.Clear))]
internal static class PrefabRegistryClearPatch {
	[HarmonyPostfix]
	private static void Postfix() =>
		SignagePlugin.Lifecycle.RunClearPrefabs(ex => SignagePlugin.Log?.LogError($"Error during Prefab.Clear: {ex}"));
}
