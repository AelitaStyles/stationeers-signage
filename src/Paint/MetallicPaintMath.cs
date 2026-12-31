// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;

namespace Signage.Paint;

/// <summary>
/// Rendering mode selected for metallic PBR finish on a physically painted surface.
/// </summary>
public enum MetallicFinishMode : byte {
	/// <summary>No metallic paint on this surface; standard matte/satin finish.</summary>
	Matte = 0,
	/// <summary>Every visible pixel shares the metallic finish; scalar shader properties suffice.</summary>
	UniformMetallic = 1,
	/// <summary>Surface mixes metallic and matte regions; requires a linear <c>_MetallicGlossMap</c>.</summary>
	Mapped = 2
}

/// <summary>
/// Pure-data metallic PBR encoding and finish-mode selection shared by signs, casings, decals,
/// and tape (compiled directly into <c>Signage.Tests</c>).
/// </summary>
public static class MetallicPaintMath {
	/// <summary>Metallic factor applied to Metallic Paints DLC swatches on Unity's Standard shader.</summary>
	public const float MetallicValue = 0.68f;

	/// <summary>Smoothness (<c>_Glossiness</c>) applied to Metallic Paints DLC swatches on Unity's Standard shader.</summary>
	public const float MetallicSmoothness = 0.82f;

	/// <summary>Default matte smoothness for standard sign faces, banners, and strip labels.</summary>
	public const float SignFaceBaseSmoothness = 0.22f;

	/// <summary>Default matte smoothness for flush cutout sign decals.</summary>
	public const float DecalBaseSmoothness = 0.12f;

	/// <summary>Default matte smoothness for placed tape strips.</summary>
	public const float TapeBaseSmoothness = 0.20f;

	/// <summary>Default matte smoothness for held tape rolls.</summary>
	public const float TapeRollBaseSmoothness = 0.22f;

	/// <summary>
	/// Encodes a surface's linear metallic (<c>R</c>) and smoothness (<c>G</c>) as an opaque compositing
	/// colour so standard RGB alpha-blending primitives smoothly anti-alias metallic/matte edges.
	/// </summary>
	public static Color EncodeCompositingSample(bool isMetallic, float baseSmoothness, float baseMetallic = 0f) =>
		isMetallic
			? new Color(MetallicValue, MetallicSmoothness, 0f, 1f)
			: new Color(Mathf.Clamp01(baseMetallic), Mathf.Clamp01(baseSmoothness), 0f, 1f);

	/// <summary>
	/// Packs a metallic/smoothness pair directly into Unity's <c>_MetallicGlossMap</c> layout
	/// (<c>R</c> = metallic, <c>A</c> = smoothness).
	/// </summary>
	public static Color32 EncodeMapPixel(bool isMetallic, float baseSmoothness, float baseMetallic = 0f) {
		float m = isMetallic ? MetallicValue : Mathf.Clamp01(baseMetallic);
		float s = isMetallic ? MetallicSmoothness : Mathf.Clamp01(baseSmoothness);
		return new Color32(ToByte(m), 0, 0, ToByte(s));
	}

	/// <summary>
	/// Swizzles composited <c>(R = metallic, G = smoothness, B = 0, A = 255)</c> pixels in-place into
	/// Unity's <c>_MetallicGlossMap</c> format <c>(R = metallic, G = 0, B = 0, A = smoothness)</c>.
	/// </summary>
	public static void SwizzleCompositedToGlossMap(Color32[] pixels) {
		if (pixels == null) return;
		for (int i = 0; i < pixels.Length; i++) {
			Color32 p = pixels[i];
			pixels[i] = new Color32(p.r, 0, 0, p.g);
		}
	}

	/// <summary>
	/// Chooses whether a painted sign face needs matte properties, uniform metallic scalar properties,
	/// or a per-pixel <c>_MetallicGlossMap</c>.
	/// </summary>
	public static MetallicFinishMode ResolveFaceFinishMode(
		bool transparentBackground,
		bool bgMetallic,
		bool fgMetallic,
		bool badgeMetallic,
		bool hasForegroundContent,
		bool hasBadgeOrStationStripe
	) {
		if (transparentBackground) {
			if (!fgMetallic && !badgeMetallic) return MetallicFinishMode.Matte;
			if (fgMetallic && !hasBadgeOrStationStripe) return MetallicFinishMode.UniformMetallic;
			return MetallicFinishMode.Mapped;
		}

		if (!bgMetallic && !fgMetallic && !badgeMetallic) {
			return MetallicFinishMode.Matte;
		}
		if (bgMetallic && (!hasForegroundContent || (fgMetallic && !hasBadgeOrStationStripe))) {
			return MetallicFinishMode.UniformMetallic;
		}
		return MetallicFinishMode.Mapped;
	}

	/// <summary>
	/// Chooses the metallic finish mode for a two-channel patterned surface (e.g. Hazard or Chevron tape).
	/// </summary>
	public static MetallicFinishMode ResolveTwoChannelFinishMode(bool baseMetallic, bool stripeMetallic) {
		if (!baseMetallic && !stripeMetallic) return MetallicFinishMode.Matte;
		if (baseMetallic && stripeMetallic) return MetallicFinishMode.UniformMetallic;
		return MetallicFinishMode.Mapped;
	}

	private static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);
}
