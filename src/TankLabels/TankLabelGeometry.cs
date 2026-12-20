// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;

namespace Signage.TankLabels;

/// <summary>
/// Cylindrical hull dimensions and proportional strip-label sizing for a Stationeers tank prefab.
/// </summary>
public readonly struct TankProfile {
	/// <summary>Inner radius in metres where the back of the label casing embeds cleanly into the flat tank facets.</summary>
	public readonly float InnerRadius;
	/// <summary>Outer radius in metres of the backing face, clearing the tank's polygon corner ridges.</summary>
	public readonly float OuterRadius;
	/// <summary>Lowest local Y along the tank's cylindrical belly where the label's bottom edge may sit.</summary>
	public readonly float BellyMinY;
	/// <summary>Highest local Y along the tank's cylindrical belly where the label's top edge may sit.</summary>
	public readonly float BellyMaxY;
	/// <summary>Curved arc width of the label face in metres.</summary>
	public readonly float ArcWidth;
	/// <summary>Vertical height of the label face in metres.</summary>
	public readonly float Height;

	public TankProfile(float innerRadius, float outerRadius, float bellyMinY, float bellyMaxY, float arcWidth, float height) {
		InnerRadius = innerRadius;
		OuterRadius = outerRadius;
		BellyMinY = bellyMinY;
		BellyMaxY = bellyMaxY;
		ArcWidth = arcWidth;
		Height = height;
	}

	/// <summary>Nominal outer radius of the curved label plate.</summary>
	public float Radius => OuterRadius;

	/// <summary>Nominal width-to-height aspect ratio of the curved label face.</summary>
	public float Aspect => Height > 0.001f ? ArcWidth / Height : 2.5f;
}

/// <summary>
/// Pure C# tank profile lookup, belly clamping, and cylinder arc math for <see cref="TankLabel"/>
/// so it can be unit-tested directly.
/// </summary>
public static class TankLabelGeometry {
	/// <summary>Border margin in metres extending the backing bezel around the front label face.</summary>
	public const float BezelMargin = 0.014f;

	/// <summary>Forward offset in metres placing the front label face proud of the backing outer arc.</summary>
	public const float FaceProudOffset = 0.0015f;

	/// <summary>Target width-to-height aspect ratio matching Signage's Pipe and Cable strip labels.</summary>
	public const float TargetStripAspect = 2.5f;

	/// <summary>Small Tank (Gas, Liquid, Air, Fuel, and Small InLine): flat facet 0.723 m, ridge 0.732 m.</summary>
	public static readonly TankProfile SmallTank = new(
		innerRadius: 0.718f,
		outerRadius: 0.738f,
		bellyMinY: -0.82f,
		bellyMaxY: 0.42f,
		arcWidth: 0.78f,
		height: 0.31f
	);

	/// <summary>Small Insulated Tank (Gas, Liquid, and Small Insulated InLine): flat facet 0.756 m, ridge 0.765 m.</summary>
	public static readonly TankProfile SmallInsulatedTank = new(
		innerRadius: 0.750f,
		outerRadius: 0.772f,
		bellyMinY: -0.82f,
		bellyMaxY: 0.42f,
		arcWidth: 0.80f,
		height: 0.32f
	);

	/// <summary>Big Tank (Gas, Liquid, and Big InLine): flat facet 1.827 m, ridge 1.850 m.</summary>
	public static readonly TankProfile BigTank = new(
		innerRadius: 1.820f,
		outerRadius: 1.858f,
		bellyMinY: 0.55f,
		bellyMaxY: 3.20f,
		arcWidth: 1.60f,
		height: 0.64f
	);

	/// <summary>Big Insulated Gas Tank (and Big Insulated InLine): flat facet 1.837 m, ridge ~1.860 m.</summary>
	public static readonly TankProfile BigInsulatedTank = new(
		innerRadius: 1.830f,
		outerRadius: 1.868f,
		bellyMinY: 0.55f,
		bellyMaxY: 3.15f,
		arcWidth: 1.62f,
		height: 0.65f
	);

	/// <summary>Big Insulated Liquid Tank (and Big Insulated Liquid InLine): flat facet 1.918 m, ridge 1.941 m.</summary>
	public static readonly TankProfile BigInsulatedLiquidTank = new(
		innerRadius: 1.910f,
		outerRadius: 1.948f,
		bellyMinY: 0.55f,
		bellyMaxY: 3.15f,
		arcWidth: 1.64f,
		height: 0.65f
	);

	/// <summary>
	/// Resolves the cylindrical profile for a vanilla or modded tank prefab.
	/// Known vanilla tank prefabs return exact measured profiles; unknown modded tanks fall back to
	/// proportional sizing derived from their measured mesh bounds.
	/// </summary>
	public static TankProfile ResolveProfile(
		string prefabName,
		float measuredRadius = 0f,
		float measuredMinY = 0f,
		float measuredMaxY = 0f
	) {
		if (TryResolveKnownTankProfile(prefabName, out TankProfile known)) {
			return known;
		}
		return BuildFallbackProfile(measuredRadius, measuredMinY, measuredMaxY);
	}

	private static bool TryResolveKnownTankProfile(string prefabName, out TankProfile profile) {
		profile = default;
		if (string.IsNullOrEmpty(prefabName) || !ContainsIgnoreCase(prefabName, "Tank")) {
			return false;
		}

		bool isInsulated = ContainsIgnoreCase(prefabName, "Insulated");
		if (ContainsIgnoreCase(prefabName, "Big")) {
			if (!isInsulated) {
				profile = BigTank;
				return true;
			}
			profile = ContainsIgnoreCase(prefabName, "Liquid") ? BigInsulatedLiquidTank : BigInsulatedTank;
			return true;
		}

		if (ContainsIgnoreCase(prefabName, "Small")) {
			profile = isInsulated ? SmallInsulatedTank : SmallTank;
			return true;
		}

		return false;
	}

	private static TankProfile BuildFallbackProfile(float measuredRadius, float measuredMinY, float measuredMaxY) {
		float radius = Clamp(measuredRadius > 0.15f ? measuredRadius : SmallTank.Radius, 0.25f, 4.0f);
		float arcWidth = Clamp(radius * 0.95f, 0.45f, 1.80f);
		float height = arcWidth / TargetStripAspect;

		float spanY = measuredMaxY - measuredMinY;
		float bellyMinY = SmallTank.BellyMinY;
		float bellyMaxY = SmallTank.BellyMaxY;
		if (spanY > height + 0.1f) {
			float capInset = spanY * 0.18f;
			bellyMinY = measuredMinY + capInset;
			bellyMaxY = measuredMaxY - capInset;
		}

		return new TankProfile(radius - 0.008f, radius + 0.012f, bellyMinY, bellyMaxY, arcWidth, height);
	}

	private static bool ContainsIgnoreCase(string value, string token) =>
		value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

	/// <summary>
	/// Clamps a candidate label centre height in tank-local Y so the label's top and bottom edges
	/// remain strictly inside the cylindrical belly and never overhang the domed end caps.
	/// </summary>
	public static float ClampBellyY(float candidateLocalY, TankProfile profile) {
		float halfH = profile.Height * 0.5f + BezelMargin;
		float minCenter = profile.BellyMinY + halfH;
		float maxCenter = profile.BellyMaxY - halfH;
		if (minCenter >= maxCenter) {
			return (profile.BellyMinY + profile.BellyMaxY) * 0.5f;
		}
		return Clamp(candidateLocalY, minCenter, maxCenter);
	}

	/// <summary>
	/// Computes the half-angle in radians spanned by a curved arc of length <paramref name="arcWidth"/>
	/// on a cylinder of <paramref name="radius"/>, clamped to a sensible maximum sweep.
	/// </summary>
	public static float ComputeHalfAngleRad(float radius, float arcWidth) {
		float safeRadius = Math.Max(radius, 0.15f);
		float halfAngle = (arcWidth * 0.5f) / safeRadius;
		// Never wrap more than +/-55 degrees (110 deg total sweep)
		const float maxHalfAngle = 55f * (float)(Math.PI / 180.0);
		return Clamp(halfAngle, 0.08f, maxHalfAngle);
	}

	/// <summary>
	/// Evaluates a point and outward radial normal on a vertical cylinder centred at <c>(0, *, centerZ)</c>
	/// in label-local space where <c>+Z</c> is the outward apex normal and <c>+X</c> is tangent left.
	/// </summary>
	public static void EvaluateCylinderPoint(
		float radius,
		float angleRad,
		float centerZ,
		out float x,
		out float z,
		out float nx,
		out float nz
	) {
		nx = (float)Math.Sin(angleRad);
		nz = (float)Math.Cos(angleRad);
		x = nx * radius;
		z = centerZ + nz * radius;
	}

	private static float Clamp(float value, float min, float max) {
		if (value < min) return min;
		if (value > max) return max;
		return value;
	}
}
