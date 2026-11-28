using System;
using Assets.Scripts.Objects;
using Signage.Compat;

namespace Signage.Prefabs;

/// <summary>
/// Coordinates one-time registration of all Signage prefabs (sign variants, tape kits,
/// photoluminescent spray cans, and picture decals) once vanilla prefabs have loaded.
/// </summary>
public static class PrefabRegistry {
	public const string KitSignStandardName = "ItemKitSign";
	public const string KitSignBacklitName = "ItemKitSignBacklit";
	public const string KitPictureFrameName = "ItemKitPictureFrame";
	public const string KitTapeName = "ItemKitTape";
	public const string KitHazardTapeName = "ItemKitHazardTape";
	public const string KitChevronTapeName = "ItemKitChevronTape";

	private static bool _registered;

	/// <summary>
	/// Registers all Signage prefabs if vanilla prefabs are loaded. Safe to invoke multiple times.
	/// </summary>
	public static void RegisterAllPrefabs() {
		if (_registered) return;
		if (Prefab.Find<MultiConstructor>(KitSignStandardName) == null) return;
		_registered = true;

		try {
			CableLabelsCompat.TryInstall(SignagePlugin.HarmonyInstance);
			SignPrefabBuilder.BuildAll();
			TapePrefabBuilder.BuildAll();
			PhosphorCanPrefabBuilder.BuildAll();
			PictureDecalPrefabBuilder.BuildAll();

			SignagePlugin.Log?.LogInfo("Registered all sign variants, tape kits, phosphor spray cans, and picture decals.");
		} catch (Exception ex) {
			SignagePlugin.Log?.LogError($"Failed while registering prefabs: {ex}");
		}
	}
}
