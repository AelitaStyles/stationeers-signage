// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using UnityEngine;

namespace Signage.Paint;

/// <summary>
/// Long-afterglow photoluminescent spray paint pigments:
/// Green (SrAl2O4:Eu,Dy), Aqua (Sr4Al14O25:Eu,Dy), Blue (CaAl2O4:Eu,Nd),
/// Amber (Sr3SiO5:Eu,Dy), Red (Y2O2S:Eu,Mg,Ti), and White (Ca2MgSi2O7:Eu,Dy).
/// </summary>
public enum PhosphorColorId : byte {
	None = 0,
	Green = 1,
	Aqua = 2,
	Blue = 3,
	Amber = 4,
	Red = 5,
	White = 6
}

/// <summary>
/// Definition for a single photoluminescent spray paint variant.
/// </summary>
public readonly struct PhosphorSpec {
	public readonly PhosphorColorId Id;
	public readonly string PrefabName;
	public readonly string DisplayName;
	public readonly Color DaylightColor;
	public readonly Color GlowColor;

	public PhosphorSpec(PhosphorColorId id, string prefabName, string displayName, Color daylight, Color glow) {
		Id = id;
		PrefabName = prefabName;
		DisplayName = displayName;
		DaylightColor = daylight;
		GlowColor = glow;
	}
}

/// <summary>
/// Registry of all photoluminescent spray paint colours and their daylight/afterglow hues.
/// </summary>
public static class PhosphorPalette {
	public static readonly PhosphorSpec[] All = {
		new(PhosphorColorId.Green, "ItemSprayCanPhosphorGreen", "Spray Paint (Green Phosphor)", new Color(0.86f, 0.91f, 0.80f, 1f), new Color(0.78f, 1.00f, 0.48f, 1f)),
		new(PhosphorColorId.Aqua,  "ItemSprayCanPhosphorAqua",  "Spray Paint (Aqua Phosphor)",  new Color(0.81f, 0.92f, 0.91f, 1f), new Color(0.36f, 1.00f, 0.90f, 1f)),
		new(PhosphorColorId.Blue,  "ItemSprayCanPhosphorBlue",  "Spray Paint (Blue Phosphor)",  new Color(0.81f, 0.87f, 0.95f, 1f), new Color(0.30f, 0.62f, 1.00f, 1f)),
		new(PhosphorColorId.Amber, "ItemSprayCanPhosphorAmber", "Spray Paint (Amber Phosphor)", new Color(0.95f, 0.87f, 0.78f, 1f), new Color(1.00f, 0.66f, 0.22f, 1f)),
		new(PhosphorColorId.Red,   "ItemSprayCanPhosphorRed",   "Spray Paint (Red Phosphor)",   new Color(0.94f, 0.82f, 0.81f, 1f), new Color(1.00f, 0.32f, 0.28f, 1f)),
		new(PhosphorColorId.White, "ItemSprayCanPhosphorWhite", "Spray Paint (White Phosphor)", new Color(0.94f, 0.95f, 0.94f, 1f), new Color(0.91f, 0.96f, 1.00f, 1f))
	};

	/// <summary>
	/// Looks up a phosphor definition by ID.
	/// </summary>
	public static bool TryGet(PhosphorColorId id, out PhosphorSpec spec) {
		for (int i = 0; i < All.Length; i++) {
			if (All[i].Id == id) {
				spec = All[i];
				return true;
			}
		}
		spec = default;
		return false;
	}

	/// <summary>
	/// Returns the pale daylight albedo colour for the given phosphor pigment.
	/// </summary>
	public static Color GetDaylightColor(PhosphorColorId id) =>
		TryGet(id, out PhosphorSpec spec) ? spec.DaylightColor : All[0].DaylightColor;

	/// <summary>
	/// Returns the dark-adapted afterglow emission colour for the given phosphor pigment.
	/// </summary>
	public static Color GetGlowColor(PhosphorColorId id) =>
		TryGet(id, out PhosphorSpec spec) ? spec.GlowColor : All[0].GlowColor;

	/// <summary>
	/// Clamps a raw serialized or network phosphor ID to a valid <see cref="PhosphorColorId"/>.
	/// </summary>
	public static PhosphorColorId Sanitize(int raw) =>
		raw >= 0 && raw <= byte.MaxValue && Enum.IsDefined(typeof(PhosphorColorId), (byte)raw)
			? (PhosphorColorId)raw
			: PhosphorColorId.None;
}

/// <summary>
/// Marker component attached to photoluminescent spray can prefabs.
/// </summary>
public class PhosphorSprayCan : MonoBehaviour {
	public PhosphorColorId PhosphorId = PhosphorColorId.Green;
}
