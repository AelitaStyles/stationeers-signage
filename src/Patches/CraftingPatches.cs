// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using Signage.Prefabs;
using Stationeers.PrefabKit;

namespace Signage.Patches;

/// <summary>
/// Hooks fabricator UI population, Stationpedia initialisation, and recipe list generation
/// so Signage's custom prefabs, thumbnails, and recipes are always registered in time.
/// </summary>
[HarmonyPatch]
public static class CraftingPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(InputPrefabs), nameof(InputPrefabs.PopulateList))]
	private static void InputPrefabsPopulatePrefix() => PrefabRegistry.RegisterAllPrefabs();

	[HarmonyPostfix]
	[HarmonyPatch(typeof(InputPrefabs), nameof(InputPrefabs.PopulateList))]
	private static void InputPrefabsPopulatePostfix() => PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails();

	[HarmonyPrefix]
	[HarmonyPatch(typeof(Stationpedia), nameof(Stationpedia.Initialize))]
	private static void StationpediaInitializePrefix() {
		PrefabRegistry.RegisterAllPrefabs();
		PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails();
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DynamicThingRecipeComparable), nameof(DynamicThingRecipeComparable.GenerateRecipieList))]
	private static void GenerateRecipieListPrefix(DynamicThingRecipeComparable __instance) =>
		RecipeInjector.InjectRecipes(__instance);
}
