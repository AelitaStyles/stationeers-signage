// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Paint;
using UnityEngine;
using Xunit;

namespace Signage.Tests;

public class MetallicPaintMathTests {
	[Fact]
	public void EncodeCompositingSample_EncodesMetallicAndSmoothnessInRGWithOpaqueAlpha() {
		Color metal = MetallicPaintMath.EncodeCompositingSample(isMetallic: true, baseSmoothness: 0.22f);
		Assert.Equal(MetallicPaintMath.MetallicValue, metal.r, 4);
		Assert.Equal(MetallicPaintMath.MetallicSmoothness, metal.g, 4);
		Assert.Equal(0f, metal.b, 4);
		Assert.Equal(1f, metal.a, 4);

		Color matte = MetallicPaintMath.EncodeCompositingSample(isMetallic: false, baseSmoothness: 0.22f, baseMetallic: 0.05f);
		Assert.Equal(0.05f, matte.r, 4);
		Assert.Equal(0.22f, matte.g, 4);
		Assert.Equal(0f, matte.b, 4);
		Assert.Equal(1f, matte.a, 4);
	}

	[Fact]
	public void SwizzleCompositedToGlossMap_MovesGreenSmoothnessToAlphaAndZeroesGB() {
		Color32[] pixels = {
			new(199, 209, 42, 255),
			new(0, 56, 17, 255)
		};

		MetallicPaintMath.SwizzleCompositedToGlossMap(pixels);

		Assert.Equal(new Color32(199, 0, 0, 209), pixels[0]);
		Assert.Equal(new Color32(0, 0, 0, 56), pixels[1]);
	}

	[Fact]
	public void EncodeMapPixel_MatchesSwizzledCompositingSample() {
		Color32 directMetal = MetallicPaintMath.EncodeMapPixel(isMetallic: true, MetallicPaintMath.SignFaceBaseSmoothness);
		Color32 directMatte = MetallicPaintMath.EncodeMapPixel(isMetallic: false, MetallicPaintMath.SignFaceBaseSmoothness);

		Color32[] swizzled = {
			MetallicPaintMath.EncodeCompositingSample(isMetallic: true, MetallicPaintMath.SignFaceBaseSmoothness),
			MetallicPaintMath.EncodeCompositingSample(isMetallic: false, MetallicPaintMath.SignFaceBaseSmoothness)
		};
		MetallicPaintMath.SwizzleCompositedToGlossMap(swizzled);

		Assert.Equal(directMetal, swizzled[0]);
		Assert.Equal(directMatte, swizzled[1]);
	}

	[Theory]
	// Standard opaque sign faces
	[InlineData(false, false, false, false, true,  false, MetallicFinishMode.Matte)]
	[InlineData(false, true,  false, false, false, false, MetallicFinishMode.UniformMetallic)]
	[InlineData(false, true,  false, false, true,  false, MetallicFinishMode.Mapped)]
	[InlineData(false, false, true,  false, true,  false, MetallicFinishMode.Mapped)]
	[InlineData(false, true,  true,  false, true,  false, MetallicFinishMode.UniformMetallic)]
	[InlineData(false, true,  true,  false, true,  true,  MetallicFinishMode.Mapped)]
	[InlineData(false, false, false, true,  true,  true,  MetallicFinishMode.Mapped)]
	// Transparent-background decals
	[InlineData(true,  false, false, false, true,  false, MetallicFinishMode.Matte)]
	[InlineData(true,  false, true,  false, true,  false, MetallicFinishMode.UniformMetallic)]
	[InlineData(true,  false, true,  false, true,  true,  MetallicFinishMode.Mapped)]
	[InlineData(true,  false, false, true,  true,  true,  MetallicFinishMode.Mapped)]
	public void ResolveFaceFinishMode_SelectsExpectedMode(
		bool transparentBg,
		bool bgMetallic,
		bool fgMetallic,
		bool badgeMetallic,
		bool hasForeground,
		bool hasBadgeOrStation,
		MetallicFinishMode expected
	) {
		MetallicFinishMode actual = MetallicPaintMath.ResolveFaceFinishMode(
			transparentBg,
			bgMetallic,
			fgMetallic,
			badgeMetallic,
			hasForeground,
			hasBadgeOrStation
		);
		Assert.Equal(expected, actual);
	}

	[Theory]
	[InlineData(false, false, MetallicFinishMode.Matte)]
	[InlineData(true,  true,  MetallicFinishMode.UniformMetallic)]
	[InlineData(true,  false, MetallicFinishMode.Mapped)]
	[InlineData(false, true,  MetallicFinishMode.Mapped)]
	public void ResolveTwoChannelFinishMode_SelectsExpectedMode(
		bool baseMetallic,
		bool stripeMetallic,
		MetallicFinishMode expected
	) {
		Assert.Equal(expected, MetallicPaintMath.ResolveTwoChannelFinishMode(baseMetallic, stripeMetallic));
	}
}
