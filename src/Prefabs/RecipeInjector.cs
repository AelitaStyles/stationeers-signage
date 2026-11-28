using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Util;
using Reagents;
using Signage.Paint;

namespace Signage.Prefabs;

/// <summary>
/// Injects crafting recipes for Signage kits and Photoluminescent Spray Cans into
/// Autolathe, ToolManufactory, and ElectronicsPrinter recipe tables.
/// </summary>
public static class RecipeInjector {
	public static void InjectRecipes(DynamicThingRecipeComparable target) {
		if (target == Autolathe.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitPictureFrameName, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Silicon = 1,
				Time = 5f,
				Energy = 100f
			});
		} else if (target == ToolManufactory.RecipeComparable) {
			EnsureRecipe(target, PrefabRegistry.KitTapeName, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Time = 5f,
				Energy = 500f
			});
			EnsureRecipe(target, PrefabRegistry.KitHazardTapeName, MachineTier.TierOne, new Recipe {
				Iron = 2,
				Time = 5f,
				Energy = 500f
			});
			EnsureRecipe(target, PrefabRegistry.KitChevronTapeName, MachineTier.TierOne, new Recipe {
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
			EnsureRecipe(target, PrefabRegistry.KitSignBacklitName, MachineTier.TierOne, new Recipe {
				Iron = 3,
				Copper = 2,
				Gold = 1,
				Time = 10f,
				Energy = 250f
			});
		}
	}

	private static void EnsureRecipe(DynamicThingRecipeComparable target, string prefabName, MachineTier tier, Recipe recipe) {
		DynamicThing prefab = Prefab.Find<DynamicThing>(prefabName);
		if (prefab == null || target.AllRecipes.ContainsKey(prefab)) {
			return;
		}

		target.AddRecipe(new WorldManager.RecipeData {
			PrefabName = prefabName,
			RecipeTier = tier,
			Recipe = recipe
		}, null);
	}
}
