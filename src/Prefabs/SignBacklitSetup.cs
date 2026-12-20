// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Signage.Signs;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Configures power draw, backup battery defaults, cable connection face, and backlight point light
/// on backlit sign prefabs.
/// </summary>
internal static class SignBacklitSetup {
	/// <summary>
	/// Wires backlit power parameters, cable face connection, and point light onto <paramref name="sign"/>.
	/// </summary>
	public static void Configure(Sign sign, SignController controller, SignLayoutMode layout, SignMountMode mount) {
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
