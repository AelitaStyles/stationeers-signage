// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Compat;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.PrefabKit;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers Standard and Backlit Sign kits and all flat/flag layout variants.
/// </summary>
internal static class SignPrefabBuilder {
	/// <summary>Descriptor pairing a sign layout and mount style with its source prefab and Stationpedia copy.</summary>
	private struct LayoutSpec {
		public SignLayoutMode Layout;
		public SignMountMode Mount;
		public Sign Source;
		public string NameKey;
		public string Display;
		public string StandardDescription;
		public string BacklitDescription;
	}

	private const string BacklitKitDescription =
		"Illuminated wall and flag signs. Draws 5 W with a small backup cell for dust storms and blackouts.";

	/// <summary>
	/// Builds and registers all standard and backlit sign kits and layout variants.
	/// </summary>
	public static void BuildAll() {
		MultiConstructor baseKit = Prefab.Find<MultiConstructor>(PrefabRegistry.KitSignStandard);
		Sign baseSign1x1 = Prefab.Find<Sign>("StructureSign1x1");
		Sign baseSign2x1 = Prefab.Find<Sign>("StructureSign2x1");

		if (baseKit == null || baseSign1x1 == null || baseSign2x1 == null) {
			SignagePlugin.Log?.LogError("Could not find vanilla ItemKitSign / StructureSign1x1 / StructureSign2x1.");
			return;
		}

		MultiConstructor backlitKit = PrefabRegistryHelper.CloneKit(baseKit, PrefabRegistry.KitSignBacklit, "Kit (Backlit Sign)");
		LayoutSpec[] layouts = BuildLayoutSpecs(baseSign1x1, baseSign2x1);
		bool hasMonorail = MonorailCompat.IsInstalled;

		baseKit.Constructables = PopulateKitVariants(baseKit, layouts, SignLightingMode.Standard, "", "", hasMonorail);
		backlitKit.Constructables = PopulateKitVariants(backlitKit, layouts, SignLightingMode.Backlit, "Backlit", "Backlit ", hasMonorail);
		PrefabLocalization.RegisterThing(backlitKit.PrefabHash, "Kit (Backlit Sign)", BacklitKitDescription);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(backlitKit, MachineTier.TierOne);
	}

	private static LayoutSpec[] BuildLayoutSpecs(Sign baseSign1x1, Sign baseSign2x1) => new[] {
		new LayoutSpec {
			Layout = SignLayoutMode.Text1x1, Mount = SignMountMode.Flat, Source = baseSign1x1,
			NameKey = "StructureSign1x1", Display = "Sign 1x1",
			StandardDescription = null,
			BacklitDescription = "Illuminated text sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Text2x1, Mount = SignMountMode.Flat, Source = baseSign2x1,
			NameKey = "StructureSign2x1", Display = "Sign 2x1",
			StandardDescription = null,
			BacklitDescription = "Illuminated text sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Icon1x1, Mount = SignMountMode.Flat, Source = baseSign1x1,
			NameKey = "StructureSign1x1Icon", Display = "Icon Sign",
			StandardDescription = "ISO hazard and facility pictogram plate. Readable through a scratched visor; set with a Labeller.",
			BacklitDescription = "Illuminated ISO pictogram sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.IconArrow2x1, Mount = SignMountMode.Flat, Source = baseSign2x1,
			NameKey = "StructureSign2x1IconArrow", Display = "Navigation Sign",
			StandardDescription = "Directional wayfinding plate with pictogram and arrow. Built to keep crews out of the wrong airlock.",
			BacklitDescription = "Illuminated directional wayfinding sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Picture1x1, Mount = SignMountMode.Flat, Source = baseSign1x1,
			NameKey = "StructureSign1x1Picture", Display = "Picture Sign 1x1",
			StandardDescription = "Square plate for diagrams, checklists, or station posters. Set with a Labeller.",
			BacklitDescription = "Illuminated graphic plate. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Picture2x1, Mount = SignMountMode.Flat, Source = baseSign2x1,
			NameKey = "StructureSign2x1Picture", Display = "Picture Sign 2x1",
			StandardDescription = "Wide plate for schematics, maps, or colony posters. Set with a Labeller.",
			BacklitDescription = "Illuminated graphic plate. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Station2x1, Mount = SignMountMode.Flat, Source = baseSign2x1,
			NameKey = "StructureSign2x1Station", Display = "Station Sign",
			StandardDescription = "Mon-o-Rail platform nameplate with station name and line badges.",
			BacklitDescription = "Illuminated Mon-o-Rail platform nameplate. Draws 5 W with a backup cell."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Text1x1, Mount = SignMountMode.Flag, Source = baseSign1x1,
			NameKey = "StructureSign1x1Flag", Display = "Flag Sign 1x1",
			StandardDescription = "Double-sided corridor sign mounted perpendicular to bulkheads. Front, back, and bracket paint separately.",
			BacklitDescription = "Double-sided illuminated corridor text sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Text2x1, Mount = SignMountMode.Flag, Source = baseSign2x1,
			NameKey = "StructureSign2x1Flag", Display = "Flag Sign 2x1",
			StandardDescription = "Double-sided corridor sign mounted perpendicular to bulkheads. Front, back, and bracket paint separately.",
			BacklitDescription = "Double-sided illuminated corridor text sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Icon1x1, Mount = SignMountMode.Flag, Source = baseSign1x1,
			NameKey = "StructureSign1x1IconFlag", Display = "Icon Flag Sign",
			StandardDescription = "Double-sided projecting pictogram marker for corridors and airlock approaches.",
			BacklitDescription = "Double-sided illuminated pictogram corridor sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.IconArrow2x1, Mount = SignMountMode.Flag, Source = baseSign2x1,
			NameKey = "StructureSign2x1IconArrowFlag", Display = "Navigation Flag Sign",
			StandardDescription = "Double-sided projecting directional sign for junctions and shafts.",
			BacklitDescription = "Double-sided illuminated directional corridor sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Picture1x1, Mount = SignMountMode.Flag, Source = baseSign1x1,
			NameKey = "StructureSign1x1PictureFlag", Display = "Picture Flag Sign 1x1",
			StandardDescription = "Double-sided projecting graphic plate visible from either end of a corridor.",
			BacklitDescription = "Double-sided illuminated graphic corridor sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Picture2x1, Mount = SignMountMode.Flag, Source = baseSign2x1,
			NameKey = "StructureSign2x1PictureFlag", Display = "Picture Flag Sign 2x1",
			StandardDescription = "Double-sided projecting graphic plate visible from either end of a corridor.",
			BacklitDescription = "Double-sided illuminated graphic corridor sign. Draws 5 W with a backup cell for power cuts."
		},
		new LayoutSpec {
			Layout = SignLayoutMode.Station2x1, Mount = SignMountMode.Flag, Source = baseSign2x1,
			NameKey = "StructureSign2x1StationFlag", Display = "Station Flag Sign",
			StandardDescription = "Double-sided Mon-o-Rail platform marker for concourses and transfers.",
			BacklitDescription = "Double-sided illuminated Mon-o-Rail platform sign. Draws 5 W with a backup cell."
		}
	};

	private static List<Structure> PopulateKitVariants(
		MultiConstructor kit,
		LayoutSpec[] layouts,
		SignLightingMode lighting,
		string suffix,
		string labelPrefix,
		bool hasMonorail
	) {
		List<Structure> targetList = new();
		foreach (LayoutSpec spec in layouts) {
			if (spec.Layout == SignLayoutMode.Station2x1 && !hasMonorail) continue;

			string description = lighting == SignLightingMode.Backlit ? spec.BacklitDescription : spec.StandardDescription;
			Sign entry = IsVanillaBaseSign(lighting, spec)
				? ConfigureVanillaSign(spec)
				: CreateVariant(
					spec.Source,
					kit,
					spec.NameKey + suffix,
					FormatDisplayName(labelPrefix, spec.Display),
					description,
					spec.Layout,
					spec.Mount,
					lighting
				);
			if (entry != null) {
				targetList.Add(entry);
			}
		}
		return targetList;
	}

	private static bool IsVanillaBaseSign(SignLightingMode lighting, LayoutSpec spec) =>
		lighting == SignLightingMode.Standard
		&& spec.Mount == SignMountMode.Flat
		&& (spec.Layout == SignLayoutMode.Text1x1 || spec.Layout == SignLayoutMode.Text2x1);

	private static Sign ConfigureVanillaSign(LayoutSpec spec) {
		SignController vanillaCtrl = ComponentLookup.GetOrAdd<SignController>(spec.Source.gameObject);
		vanillaCtrl.LayoutMode = spec.Layout;
		vanillaCtrl.MountMode = SignMountMode.Flat;
		vanillaCtrl.LightingMode = SignLightingMode.Standard;
		return spec.Source;
	}

	private static string FormatDisplayName(string labelPrefix, string display) =>
		string.IsNullOrEmpty(labelPrefix) ? display : $"{labelPrefix}{display}";

	private static Sign CreateVariant(
		Sign source,
		MultiConstructor owningKit,
		string prefabName,
		string displayName,
		string description,
		SignLayoutMode layout,
		SignMountMode mount,
		SignLightingMode lighting
	) {
		Sign sign = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.CustomName = displayName;
			if (clone.BuildStates != null && clone.BuildStates.Count > 0 && clone.BuildStates[0]?.Tool != null) {
				clone.BuildStates[0].Tool.ToolEntry = owningKit;
			}
		});
		if (sign == null) return null;

		SignController controller = ComponentLookup.GetOrAdd<SignController>(sign.gameObject);
		controller.LayoutMode = layout;
		controller.MountMode = mount;
		controller.LightingMode = lighting;

		if (mount == SignMountMode.Flag || lighting == SignLightingMode.Backlit) {
			SignModelLoader.TryApplyBundleModel(sign, controller, layout, mount, lighting);
		}

		if (lighting == SignLightingMode.Backlit) {
			SignBacklitSetup.Configure(sign, controller, layout, mount);
		}

		PrefabLocalization.RegisterThing(sign.PrefabHash, displayName, description);
		PrefabRegistryHelper.RegisterStructurePrefab(sign);
		return sign;
	}
}
