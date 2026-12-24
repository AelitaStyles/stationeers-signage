// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Util;
using HarmonyLib;
using Signage.Prefabs;
using Stationeers.PrefabKit;

namespace Signage.Patches;

/// <summary>
/// Hooks fabricator recipe list generation so Signage's custom prefabs appear in crafting menus.
/// </summary>
[HarmonyPatch]
public static class CraftingPatches {
	[HarmonyPrefix]
	[HarmonyPatch(typeof(DynamicThingRecipeComparable), nameof(DynamicThingRecipeComparable.GenerateRecipieList))]
	private static void GenerateRecipieListPrefix(DynamicThingRecipeComparable __instance) =>
		RecipeInjector.InjectRecipes(__instance);
}
