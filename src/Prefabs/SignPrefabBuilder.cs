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
	private struct LayoutSpec {
		public SignLayoutMode Layout;
		public SignMountMode Mount;
		public Sign Source;
		public string NameKey;
		public string Display;
	}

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
		PrefabRegistryHelper.RegisterCraftableDynamicThing(backlitKit, MachineTier.TierOne);
	}

	private static LayoutSpec[] BuildLayoutSpecs(Sign baseSign1x1, Sign baseSign2x1) => new[] {
		new LayoutSpec { Layout = SignLayoutMode.Text1x1,      Mount = SignMountMode.Flat, Source = baseSign1x1, NameKey = "StructureSign1x1",              Display = "Sign 1x1" },
		new LayoutSpec { Layout = SignLayoutMode.Text2x1,      Mount = SignMountMode.Flat, Source = baseSign2x1, NameKey = "StructureSign2x1",              Display = "Sign 2x1" },
		new LayoutSpec { Layout = SignLayoutMode.Icon1x1,      Mount = SignMountMode.Flat, Source = baseSign1x1, NameKey = "StructureSign1x1Icon",          Display = "Icon Sign" },
		new LayoutSpec { Layout = SignLayoutMode.IconArrow2x1, Mount = SignMountMode.Flat, Source = baseSign2x1, NameKey = "StructureSign2x1IconArrow",     Display = "Navigation Sign" },
		new LayoutSpec { Layout = SignLayoutMode.Picture1x1,   Mount = SignMountMode.Flat, Source = baseSign1x1, NameKey = "StructureSign1x1Picture",       Display = "Picture Sign 1x1" },
		new LayoutSpec { Layout = SignLayoutMode.Picture2x1,   Mount = SignMountMode.Flat, Source = baseSign2x1, NameKey = "StructureSign2x1Picture",       Display = "Picture Sign 2x1" },
		new LayoutSpec { Layout = SignLayoutMode.Station2x1,   Mount = SignMountMode.Flat, Source = baseSign2x1, NameKey = "StructureSign2x1Station",       Display = "Station Sign" },
		new LayoutSpec { Layout = SignLayoutMode.Text1x1,      Mount = SignMountMode.Flag, Source = baseSign1x1, NameKey = "StructureSign1x1Flag",          Display = "Flag Sign 1x1" },
		new LayoutSpec { Layout = SignLayoutMode.Text2x1,      Mount = SignMountMode.Flag, Source = baseSign2x1, NameKey = "StructureSign2x1Flag",          Display = "Flag Sign 2x1" },
		new LayoutSpec { Layout = SignLayoutMode.Icon1x1,      Mount = SignMountMode.Flag, Source = baseSign1x1, NameKey = "StructureSign1x1IconFlag",      Display = "Icon Flag Sign" },
		new LayoutSpec { Layout = SignLayoutMode.IconArrow2x1, Mount = SignMountMode.Flag, Source = baseSign2x1, NameKey = "StructureSign2x1IconArrowFlag", Display = "Navigation Flag Sign" },
		new LayoutSpec { Layout = SignLayoutMode.Picture1x1,   Mount = SignMountMode.Flag, Source = baseSign1x1, NameKey = "StructureSign1x1PictureFlag",   Display = "Picture Flag Sign 1x1" },
		new LayoutSpec { Layout = SignLayoutMode.Picture2x1,   Mount = SignMountMode.Flag, Source = baseSign2x1, NameKey = "StructureSign2x1PictureFlag",   Display = "Picture Flag Sign 2x1" },
		new LayoutSpec { Layout = SignLayoutMode.Station2x1,   Mount = SignMountMode.Flag, Source = baseSign2x1, NameKey = "StructureSign2x1StationFlag",   Display = "Station Flag Sign" }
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

			Sign entry = IsVanillaBaseSign(lighting, spec)
				? ConfigureVanillaSign(spec)
				: CreateVariant(spec.Source, kit, spec.NameKey + suffix, FormatDisplayName(labelPrefix, spec.Display), spec.Layout, spec.Mount, lighting);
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

		PrefabRegistryHelper.RegisterStructurePrefab(sign);
		return sign;
	}
}
