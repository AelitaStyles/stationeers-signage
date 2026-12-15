// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Util;
using Reagents;
using Signage.Paint;
using Stationeers.PrefabKit;

namespace Signage.Prefabs;

/// <summary>
/// Injects crafting recipes for Signage kits, phosphor spray cans, and console circuitboards
/// into Autolathe, ToolManufactory, and ElectronicsPrinter recipe tables.
/// </summary>
public static class RecipeInjector {
	/// <summary>
	/// Adds Signage recipes to the matching fabricator's recipe table if not already present.
	/// </summary>
	public static void InjectRecipes(DynamicThingRecipeComparable target) {
		if (target == Autolathe.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitPictureFrame, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Silicon = 1,
				Time = 5f,
				Energy = 100f
			});
		} else if (target == HydraulicPipeBender.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitTankLabel, MachineTier.TierOne, new Recipe {
				Iron = 1,
				Time = 5f,
				Energy = 100f
			});
		} else if (target == ToolManufactory.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitTape, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Time = 5f,
				Energy = 500f
			});
			EnsureRecipe(target, PrefabRegistry.KitHazardTape, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Time = 5f,
				Energy = 500f
			});
			EnsureRecipe(target, PrefabRegistry.KitChevronTape, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Time = 5f,
				Energy = 500f
			});

			foreach (PhosphorSpec spec in PhosphorPalette.All) {
				EnsureRecipe(target, spec.PrefabName, MachineTier.TierOne, new Recipe {
					Iron = 1,
					Silicon = 1,
					Copper = 1,
					Time = 5f,
					Energy = 500f
				});
			}
		} else if (target == ElectronicsPrinter.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitSignBacklit, MachineTier.TierOne, new Recipe {
				Iron = 3,
				Copper = 2,
				Gold = 1,
				Time = 10f,
				Energy = 250f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.SignName, MachineTier.TierOne, new Recipe {
				Copper = 5,
				Gold = 5,
				Time = 5f,
				Energy = 100f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.PictureName, MachineTier.TierOne, new Recipe {
				Copper = 5,
				Gold = 5,
				Silicon = 2,
				Time = 5f,
				Energy = 150f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.InfopointName, MachineTier.TierOne, new Recipe {
				Copper = 5,
				Gold = 5,
				Silicon = 2,
				Time = 5f,
				Energy = 150f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.LocalMapName, MachineTier.TierTwo, new Recipe {
				Copper = 5,
				Gold = 5,
				Silicon = 5,
				Electrum = 4,
				Solder = 2,
				Time = 15f,
				Energy = 1000f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.TrainTimetableName, MachineTier.TierTwo, new Recipe {
				Copper = 5,
				Gold = 5,
				Silver = 2,
				Solder = 2,
				Time = 10f,
				Energy = 500f
			});
			EnsureRecipe(target, CircuitboardPrefabBuilder.TransitMapName, MachineTier.TierTwo, new Recipe {
				Copper = 5,
				Gold = 5,
				Silver = 5,
				Electrum = 4,
				Solder = 4,
				Inconel = 2,
				Time = 20f,
				Energy = 1500f
			});
		}
	}

	private static void EnsureRecipe(DynamicThingRecipeComparable target, string prefabName, MachineTier tier, Recipe recipe) =>
		PrefabRecipeHelper.InjectRecipe(target, prefabName, recipe, tier);
}
