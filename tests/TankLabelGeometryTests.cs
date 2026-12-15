// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.TankLabels;
using Xunit;

namespace Signage.Tests;

public sealed class TankLabelGeometryTests {
	[Theory]
	[InlineData("StructureTankSmall", 0.738f)]
	[InlineData("StructureTankSmallAir", 0.738f)]
	[InlineData("StructureTankSmallFuel", 0.738f)]
	[InlineData("StructureTankSmallInLine", 0.738f)]
	[InlineData("StructureLiquidTankSmall", 0.738f)]
	[InlineData("StructureLiquidTankSmallInLine", 0.738f)]
	[InlineData("StructureTankSmallInsulated", 0.772f)]
	[InlineData("StructureLiquidTankSmallInsulatedInLine", 0.772f)]
	[InlineData("StructureTankBig", 1.858f)]
	[InlineData("StructureTankBigInLine", 1.858f)]
	[InlineData("StructureLiquidTankBig", 1.858f)]
	[InlineData("StructureTankBigInsulated", 1.868f)]
	[InlineData("StructureLiquidTankBigInsulated", 1.948f)]
	public void ResolveProfile_MatchesAllVanillaTankVariants(string prefabName, float expectedOuterRadius) {
		TankProfile p = TankLabelGeometry.ResolveProfile(prefabName);
		Assert.Equal(expectedOuterRadius, p.OuterRadius, precision: 3);
		Assert.True(p.InnerRadius < p.OuterRadius);
		Assert.InRange(p.Aspect, 2.4f, 2.6f);
	}

	[Fact]
	public void ResolveProfile_FallsBackProportionallyForModdedTank() {
		TankProfile p = TankLabelGeometry.ResolveProfile(
			"StructureModdedMegaTank",
			measuredRadius: 1.2f,
			measuredMinY: 0f,
			measuredMaxY: 3.0f
		);
		Assert.True(p.InnerRadius < 1.2f && p.OuterRadius > 1.2f);
		Assert.InRange(p.Aspect, 2.45f, 2.55f);
		Assert.True(p.BellyMinY > 0f && p.BellyMaxY < 3.0f);
	}

	[Fact]
	public void ClampBellyY_KeepsLabelEdgesInsideCylindricalBelly() {
		TankProfile big = TankLabelGeometry.BigTank;
		float halfTotal = big.Height * 0.5f + TankLabelGeometry.BezelMargin;

		float low = TankLabelGeometry.ClampBellyY(-5f, big);
		float high = TankLabelGeometry.ClampBellyY(10f, big);
		float mid = TankLabelGeometry.ClampBellyY(1.8f, big);

		Assert.True(low - halfTotal >= big.BellyMinY - 0.0001f);
		Assert.True(high + halfTotal <= big.BellyMaxY + 0.0001f);
		Assert.Equal(1.8f, mid, precision: 3);
	}

	[Fact]
	public void EvaluateCylinderPoint_PlacesApexAtRadiusWithUnitOutwardNormal() {
		TankLabelGeometry.EvaluateCylinderPoint(
			radius: 1.85f,
			angleRad: 0f,
			centerZ: -2.0f,
			out float x,
			out float z,
			out float nx,
			out float nz
		);
		Assert.Equal(0f, x, precision: 4);
		Assert.Equal(-0.15f, z, precision: 4);
		Assert.Equal(0f, nx, precision: 4);
		Assert.Equal(1f, nz, precision: 4);

		// At +30 degrees, point curves back towards the tank (smaller Z) and right (+X)
		TankLabelGeometry.EvaluateCylinderPoint(
			radius: 1.85f,
			angleRad: (float)(Math.PI / 6.0),
			centerZ: -2.0f,
			out float x30,
			out float z30,
			out float nx30,
			out float nz30
		);
		Assert.True(x30 > 0f);
		Assert.True(z30 < z);
		Assert.Equal(1f, nx30 * nx30 + nz30 * nz30, precision: 4);
	}

	[Fact]
	public void ComputeHalfAngleRad_ClampsExtremeArcWidths() {
		float huge = TankLabelGeometry.ComputeHalfAngleRad(radius: 0.5f, arcWidth: 10f);
		Assert.True(huge <= 55.01f * (float)(Math.PI / 180.0));
		Assert.True(huge >= 0.08f);
	}
}
