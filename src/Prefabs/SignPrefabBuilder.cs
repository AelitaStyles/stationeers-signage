// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Compat;
using Signage.Signs;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers Standard and Backlit Sign kits and all flat/flag layout variants.
/// </summary>
internal static class SignPrefabBuilder {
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
		List<Structure> stdConstructables = new();
		List<Structure> backlitConstructables = new();

		var lightingSets = new (SignLightingMode mode, string suffix, string labelPrefix, MultiConstructor kit, List<Structure> list)[] {
			(SignLightingMode.Standard, "", "", baseKit, stdConstructables),
			(SignLightingMode.Backlit, "Backlit", "Backlit ", backlitKit, backlitConstructables)
		};

		var layouts = new (SignLayoutMode layout, SignMountMode mount, Sign source, string nameKey, string display)[] {
			(SignLayoutMode.Text1x1,      SignMountMode.Flat, baseSign1x1, "StructureSign1x1",          "Sign 1x1"),
			(SignLayoutMode.Text2x1,      SignMountMode.Flat, baseSign2x1, "StructureSign2x1",          "Sign 2x1"),
			(SignLayoutMode.Icon1x1,      SignMountMode.Flat, baseSign1x1, "StructureSign1x1Icon",      "Icon Sign"),
			(SignLayoutMode.IconArrow2x1, SignMountMode.Flat, baseSign2x1, "StructureSign2x1IconArrow", "Navigation Sign"),
			(SignLayoutMode.Picture1x1,   SignMountMode.Flat, baseSign1x1, "StructureSign1x1Picture",   "Picture Sign 1x1"),
			(SignLayoutMode.Picture2x1,   SignMountMode.Flat, baseSign2x1, "StructureSign2x1Picture",   "Picture Sign 2x1"),
			(SignLayoutMode.Station2x1,   SignMountMode.Flat, baseSign2x1, "StructureSign2x1Station",   "Station Sign"),
			(SignLayoutMode.Text1x1,      SignMountMode.Flag, baseSign1x1, "StructureSign1x1Flag",          "Flag Sign 1x1"),
			(SignLayoutMode.Text2x1,      SignMountMode.Flag, baseSign2x1, "StructureSign2x1Flag",          "Flag Sign 2x1"),
			(SignLayoutMode.Icon1x1,      SignMountMode.Flag, baseSign1x1, "StructureSign1x1IconFlag",      "Icon Flag Sign"),
			(SignLayoutMode.IconArrow2x1, SignMountMode.Flag, baseSign2x1, "StructureSign2x1IconArrowFlag", "Navigation Flag Sign"),
			(SignLayoutMode.Picture1x1,   SignMountMode.Flag, baseSign1x1, "StructureSign1x1PictureFlag",   "Picture Flag Sign 1x1"),
			(SignLayoutMode.Picture2x1,   SignMountMode.Flag, baseSign2x1, "StructureSign2x1PictureFlag",   "Picture Flag Sign 2x1"),
			(SignLayoutMode.Station2x1,   SignMountMode.Flag, baseSign2x1, "StructureSign2x1StationFlag",   "Station Flag Sign")
		};

		bool hasMonorail = MonorailCompat.IsInstalled;
		foreach (var (lighting, suffix, labelPrefix, kit, targetList) in lightingSets) {
			foreach (var (layout, mount, source, nameKey, display) in layouts) {
				if (layout == SignLayoutMode.Station2x1 && !hasMonorail) {
					continue;
				}
				if (lighting == SignLightingMode.Standard && mount == SignMountMode.Flat
					&& (layout == SignLayoutMode.Text1x1 || layout == SignLayoutMode.Text2x1)) {
					SignController vanillaCtrl = source.GetComponent<SignController>() ?? source.gameObject.AddComponent<SignController>();
					vanillaCtrl.LayoutMode = layout;
					vanillaCtrl.MountMode = SignMountMode.Flat;
					vanillaCtrl.LightingMode = SignLightingMode.Standard;
					targetList.Add(source);
					continue;
				}

				string prefabName = nameKey + suffix;
				string displayName = string.IsNullOrEmpty(labelPrefix) ? display : $"{labelPrefix}{display}";
				Sign variant = CreateVariant(source, kit, prefabName, displayName, layout, mount, lighting);
				if (variant != null) {
					targetList.Add(variant);
				}
			}
		}

		baseKit.Constructables = stdConstructables;
		backlitKit.Constructables = backlitConstructables;
		PrefabRegistryHelper.RegisterCraftableDynamicThing(backlitKit, MachineTier.TierOne);
	}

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
		GameObject go = sign.gameObject;

		SignController controller = go.GetComponent<SignController>() ?? go.AddComponent<SignController>();
		controller.LayoutMode = layout;
		controller.MountMode = mount;
		controller.LightingMode = lighting;

		if (mount == SignMountMode.Flag || lighting == SignLightingMode.Backlit) {
			SignModelLoader.TryApplyBundleModel(sign, controller, layout, mount, lighting);
		}

		if (lighting == SignLightingMode.Backlit) {
			ConfigureBacklitPower(sign, controller, layout, mount);
		}

		PrefabRegistryHelper.RegisterStructurePrefab(sign);
		return sign;
	}

	private static void ConfigureBacklitPower(Sign sign, SignController controller, SignLayoutMode layout, SignMountMode mount) {
		sign.UsedPower = 5f;
		controller.BacklitPower.MaxBatteryCharge = SignBacklitPower.DefaultMaxBatteryCharge;
		controller.BacklitPower.BatteryChargeRate = SignBacklitPower.DefaultBatteryChargeRate;
		controller.BacklitPower.InternalBatteryCharge = SignBacklitPower.DefaultMaxBatteryCharge;

		// Flat 1x2 backlit signs connect on the -X edge; all other backlit signs connect on the bottom (-Y) edge.
		bool isFlatWide = mount == SignMountMode.Flat
			&& layout is SignLayoutMode.Text2x1 or SignLayoutMode.IconArrow2x1 or SignLayoutMode.Picture2x1 or SignLayoutMode.Station2x1;
		PrefabRegistryHelper.AddFaceConnection(sign, isFlatWide ? Vector3.left : Vector3.down);

		GameObject lightGo = new GameObject("BacklightGlow");
		lightGo.transform.SetParent(sign.transform, false);
		lightGo.transform.localPosition = mount == SignMountMode.Flag
			? new Vector3(0f, 0f, 0.30f)
			: new Vector3(0f, 0f, 0.14f);

		Light light = lightGo.AddComponent<Light>();
		light.type = LightType.Point;
		light.range = 2.5f;
		light.intensity = 0.65f;
		light.shadows = LightShadows.None;
		light.enabled = false;
		controller.BacklightGlow = light;
	}
}
