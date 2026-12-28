// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Icons;
using Signage.Signs;
using TMPro;
using UnityEngine;
using Xunit;

namespace Signage.Tests;

public sealed class SignLayoutCalculatorTests {
	private static void AssertInsideBounds(RectInt rect, int width, int height) {
		Assert.True(rect.width > 0, $"Expected positive width, got {rect}");
		Assert.True(rect.height > 0, $"Expected positive height, got {rect}");
		Assert.True(rect.xMin >= 0, $"Expected xMin >= 0, got {rect}");
		Assert.True(rect.yMin >= 0, $"Expected yMin >= 0, got {rect}");
		Assert.True(rect.xMax <= width, $"Expected xMax <= {width}, got {rect}");
		Assert.True(rect.yMax <= height, $"Expected yMax <= {height}, got {rect}");
	}

	[Theory]
	[InlineData(0, 256, true)]
	[InlineData(256, 0, true)]
	[InlineData(-10, 256, true)]
	[InlineData(256, -10, true)]
	[InlineData(256, 256, false)]
	public void Compute_DisabledOrNonPositiveSize_ReturnsDefault(int width, int height, bool enabled) {
		SignFaceState face = SignFaceState.Blank;
		face.Enabled = enabled;
		face.Text = "TEST";

		SignFaceLayout layout = SignLayoutCalculator.Compute(width, height, SignLayoutMode.Text1x1, face);

		Assert.False(layout.HasText);
		Assert.False(layout.HasHero);
		Assert.False(layout.HasArrow);
		Assert.False(layout.HasBadgeText);
		Assert.False(layout.HasStationStripe);
	}

	[Fact]
	public void Compute_1x1_TextOnly_CentresTextInsideBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "O2";

		SignFaceLayout layout = SignLayoutCalculator.Compute(256, 256, SignLayoutMode.Text1x1, face);

		Assert.True(layout.HasText);
		Assert.False(layout.HasHero);
		Assert.Equal(TextAlignmentOptions.Center, layout.TextAlignment);
		AssertInsideBounds(layout.TextRect, 256, 256);
	}

	[Fact]
	public void Compute_1x1_HeroWithLineBadgeAndText_PopulatesStackedHeroAndText() {
		SignFaceState face = SignFaceState.Blank;
		face.BadgeColorIndex = 0;
		face.BadgeCode = "M1";
		face.Text = "MAIN";

		SignFaceLayout layout = SignLayoutCalculator.Compute(256, 256, SignLayoutMode.Text1x1, face);

		Assert.True(layout.HasHero);
		Assert.True(layout.HasText);
		Assert.True(layout.HasBadgeText);
		Assert.Equal(TextAlignmentOptions.Center, layout.BadgeTextAlignment);
		Assert.Equal(layout.HeroRect.width, layout.HeroRect.height);
		AssertInsideBounds(layout.HeroRect, 256, 256);
		AssertInsideBounds(layout.TextRect, 256, 256);
		AssertInsideBounds(layout.BadgeTextRect, 256, 256);
		Assert.True(layout.BadgeTextRect.xMin >= layout.HeroRect.xMin);
		Assert.True(layout.BadgeTextRect.xMax <= layout.HeroRect.xMax);
		Assert.True(layout.HeroRect.yMin >= layout.TextRect.yMax);
	}

	[Fact]
	public void Compute_Wide_HeroTextAndLeftArrow_PlacesArrowLeftTextMiddleHeroRight() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.Airlock);
		face.Text = "AIRLOCK";
		face.Arrow = ArrowDirection.Left;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.IconArrow2x1, face);

		Assert.True(layout.HasArrow);
		Assert.True(layout.HasText);
		Assert.True(layout.HasHero);
		Assert.Equal(TextAlignmentOptions.MidlineRight, layout.TextAlignment);
		AssertInsideBounds(layout.ArrowRect, 512, 256);
		AssertInsideBounds(layout.TextRect, 512, 256);
		AssertInsideBounds(layout.HeroRect, 512, 256);
		Assert.True(layout.ArrowRect.xMax < layout.TextRect.xMin);
		Assert.True(layout.TextRect.xMax < layout.HeroRect.xMin);
	}

	[Fact]
	public void Compute_Wide_HeroTextAndRightArrow_PlacesHeroLeftTextMiddleArrowRight() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.Airlock);
		face.Text = "AIRLOCK";
		face.Arrow = ArrowDirection.Right;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.IconArrow2x1, face);

		Assert.True(layout.HasArrow);
		Assert.True(layout.HasText);
		Assert.True(layout.HasHero);
		Assert.Equal(TextAlignmentOptions.MidlineLeft, layout.TextAlignment);
		Assert.True(layout.HeroRect.xMax < layout.TextRect.xMin);
		Assert.True(layout.TextRect.xMax < layout.ArrowRect.xMin);
	}

	[Fact]
	public void Compute_StripLabel_DisablesCornerRoundingAndKeepsBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.ChemO2);
		face.Text = "OXYGEN";
		face.Arrow = ArrowDirection.Right;
		face.BorderStyle = SignBorderStyle.Hazard;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 128, SignLayoutMode.StripLabel, face);

		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.Equal(SignBorderStyle.Hazard, layout.BorderStyle);
		AssertInsideBounds(layout.HeroRect, 512, 128);
		AssertInsideBounds(layout.TextRect, 512, 128);
		AssertInsideBounds(layout.ArrowRect, 512, 128);
	}

	[Fact]
	public void Compute_WithBorder_InsetsInnerRectsStrictlyInsideBorderlessRect() {
		SignFaceState borderlessFace = SignFaceState.Blank;
		borderlessFace.Text = "DANGER";
		SignFaceState borderedFace = borderlessFace;
		borderedFace.BorderStyle = SignBorderStyle.Hazard;

		SignFaceLayout plain = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.Text2x1, borderlessFace);
		SignFaceLayout bordered = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.Text2x1, borderedFace);

		Assert.True(bordered.TextRect.xMin > plain.TextRect.xMin);
		Assert.True(bordered.TextRect.xMax < plain.TextRect.xMax);
		Assert.True(bordered.TextRect.yMin > plain.TextRect.yMin);
		Assert.True(bordered.TextRect.yMax < plain.TextRect.yMax);
		AssertInsideBounds(bordered.TextRect, 512, 256);
	}

	[Fact]
	public void Compute_Station2x1_WithCircleCodeAndLineLabel_PopulatesAllSlots() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.CircleKey;
		face.Text = "CENTRAL HUB";
		face.BadgeCode = "M1|GREEN LINE";

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.Station2x1, face);

		Assert.True(layout.HasStationStripe);
		Assert.True(layout.StationStripeHeight > 0);
		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.True(layout.HasText);
		Assert.True(layout.HasStationCircle);
		Assert.True(layout.HasStationCircleCode);
		Assert.True(layout.HasBadgeText);
		Assert.Equal("M1", layout.StationCircleCode);
		Assert.Equal("GREEN LINE", layout.StationLineLabel);
		Assert.Equal(TextAlignmentOptions.MidlineLeft, layout.BadgeTextAlignment);
		Assert.True(layout.TextRect.yMin >= layout.StationStripeHeight);
		Assert.True(layout.StationCircleRect.xMax < layout.BadgeTextRect.xMin);
		AssertInsideBounds(layout.TextRect, 512, 256);
		AssertInsideBounds(layout.StationCircleRect, 512, 256);
		AssertInsideBounds(layout.StationCircleCodeRect, 512, 256);
		AssertInsideBounds(layout.BadgeTextRect, 512, 256);
	}

	[Fact]
	public void Compute_Station2x1_WithoutCircle_CentresLineLabel() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "NORTH DEPOT";
		face.BadgeCode = "CARGO EXPRESS";

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 256, SignLayoutMode.Station2x1, face);

		Assert.False(layout.HasStationCircle);
		Assert.True(layout.HasBadgeText);
		Assert.Equal(TextAlignmentOptions.Center, layout.BadgeTextAlignment);
		AssertInsideBounds(layout.BadgeTextRect, 512, 256);
	}

	[Fact]
	public void Compute_TinyDimensions_HandlesGracefullyWithoutThrowing() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "TINY";

		// Station2x1 omits text when computed area is <= 4px
		SignFaceLayout stationLayout = SignLayoutCalculator.Compute(4, 4, SignLayoutMode.Station2x1, face);
		Assert.False(stationLayout.HasText);

		// Standard signs clamp inner layout to at least 16x16 so rects stay positive
		SignFaceLayout smallLayout = SignLayoutCalculator.Compute(4, 4, SignLayoutMode.Text1x1, face);
		Assert.True(smallLayout.HasText);
		Assert.True(smallLayout.TextRect.width > 0);
		Assert.True(smallLayout.TextRect.height > 0);
	}

	[Fact]
	public void Compute_SquareStripLabel_TextOnly_CentresTextInsideBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "MAIN\nPOWER";

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasText);
		Assert.False(layout.HasHero);
		Assert.False(layout.HasArrow);
		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.Equal(TextAlignmentOptions.Center, layout.TextAlignment);
		AssertInsideBounds(layout.TextRect, 512, 600);
	}

	[Fact]
	public void Compute_SquareStripLabel_IconOnly_CentresHeroInsideBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.ChemO2);

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasHero);
		Assert.False(layout.HasText);
		Assert.False(layout.HasArrow);
		Assert.Equal(layout.HeroRect.width, layout.HeroRect.height);
		AssertInsideBounds(layout.HeroRect, 512, 600);
	}

	[Fact]
	public void Compute_SquareStripLabel_ArrowOnly_CentresArrowInsideBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.Arrow = ArrowDirection.Up;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasArrow);
		Assert.False(layout.HasHero);
		Assert.False(layout.HasText);
		Assert.Equal(layout.ArrowRect.width, layout.ArrowRect.height);
		AssertInsideBounds(layout.ArrowRect, 512, 600);
	}

	[Fact]
	public void Compute_SquareStripLabel_IconAndText_StacksHeroAboveText() {
		SignFaceState face = SignFaceState.Blank;
		face.BadgeColorIndex = 2;
		face.BadgeCode = "O2";
		face.Text = "SUPPLY";

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasHero);
		Assert.True(layout.HasText);
		Assert.True(layout.HasBadgeText);
		Assert.False(layout.HasArrow);
		Assert.Equal(TextAlignmentOptions.Center, layout.TextAlignment);
		AssertInsideBounds(layout.HeroRect, 512, 600);
		AssertInsideBounds(layout.TextRect, 512, 600);
		AssertInsideBounds(layout.BadgeTextRect, 512, 600);
		Assert.True(layout.HeroRect.yMin >= layout.TextRect.yMax);
	}

	[Fact]
	public void Compute_SquareStripLabel_ArrowAndText_StacksArrowAboveText() {
		SignFaceState face = SignFaceState.Blank;
		face.Arrow = ArrowDirection.Right;
		face.Text = "VALVE";

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasArrow);
		Assert.True(layout.HasText);
		Assert.False(layout.HasHero);
		Assert.Equal(TextAlignmentOptions.Center, layout.TextAlignment);
		AssertInsideBounds(layout.ArrowRect, 512, 600);
		AssertInsideBounds(layout.TextRect, 512, 600);
		Assert.True(layout.ArrowRect.yMin >= layout.TextRect.yMax);
	}

	[Theory]
	[InlineData(ArrowDirection.Left, true)]
	[InlineData(ArrowDirection.Right, false)]
	public void Compute_SquareStripLabel_HeroArrowAndText_PlacesPairAboveText(ArrowDirection arrow, bool arrowOnLeft) {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.Airlock);
		face.Arrow = arrow;
		face.Text = "LOCK";
		face.BorderStyle = SignBorderStyle.Hazard;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 600, SignLayoutMode.StripLabel, face);

		Assert.True(layout.HasHero);
		Assert.True(layout.HasArrow);
		Assert.True(layout.HasText);
		AssertInsideBounds(layout.HeroRect, 512, 600);
		AssertInsideBounds(layout.ArrowRect, 512, 600);
		AssertInsideBounds(layout.TextRect, 512, 600);
		Assert.True(layout.HeroRect.yMin >= layout.TextRect.yMax);
		Assert.True(layout.ArrowRect.yMin >= layout.TextRect.yMax);
		if (arrowOnLeft) {
			Assert.True(layout.ArrowRect.xMax < layout.HeroRect.xMin);
		} else {
			Assert.True(layout.HeroRect.xMax < layout.ArrowRect.xMin);
		}
	}

	[Fact]
	public void Compute_TextDecal_CentresTextWithoutCornerRounding() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "BAY 04";

		SignFaceLayout layout = SignLayoutCalculator.Compute(1024, 512, SignLayoutMode.TextDecal, face);

		Assert.True(layout.HasText);
		Assert.False(layout.HasHero);
		Assert.False(layout.HasArrow);
		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.Equal(TextAlignmentOptions.Center, layout.TextAlignment);
		AssertInsideBounds(layout.TextRect, 1024, 512);
	}

	[Fact]
	public void Compute_IconArrowDecal_SupportsIconTextAndOptionalArrow() {
		SignFaceState withoutArrow = SignFaceState.Blank;
		withoutArrow.IconKey = IconRegistry.ToKey(SignIconId.Airlock);
		withoutArrow.Text = "AIRLOCK";

		SignFaceLayout noArrowLayout = SignLayoutCalculator.Compute(1024, 512, SignLayoutMode.IconArrowDecal, withoutArrow);
		Assert.True(noArrowLayout.HasHero);
		Assert.True(noArrowLayout.HasText);
		Assert.False(noArrowLayout.HasArrow);
		Assert.False(noArrowLayout.RoundLeftCorners);
		Assert.False(noArrowLayout.RoundRightCorners);
		Assert.True(noArrowLayout.HeroRect.xMax < noArrowLayout.TextRect.xMin);
		AssertInsideBounds(noArrowLayout.HeroRect, 1024, 512);
		AssertInsideBounds(noArrowLayout.TextRect, 1024, 512);

		SignFaceState withArrow = withoutArrow;
		withArrow.Arrow = ArrowDirection.Right;

		SignFaceLayout arrowLayout = SignLayoutCalculator.Compute(1024, 512, SignLayoutMode.IconArrowDecal, withArrow);
		Assert.True(arrowLayout.HasHero);
		Assert.True(arrowLayout.HasText);
		Assert.True(arrowLayout.HasArrow);
		Assert.True(arrowLayout.HeroRect.xMax < arrowLayout.TextRect.xMin);
		Assert.True(arrowLayout.TextRect.xMax < arrowLayout.ArrowRect.xMin);
		AssertInsideBounds(arrowLayout.ArrowRect, 1024, 512);
	}

	[Fact]
	public void Compute_IconArrowDecal_1x1Square_StacksHeroAndArrowAboveText() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.Airlock);
		face.Text = "EVA";
		face.Arrow = ArrowDirection.Right;

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 512, SignLayoutMode.IconArrowDecal, face);

		Assert.True(layout.HasHero);
		Assert.True(layout.HasText);
		Assert.True(layout.HasArrow);
		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.True(layout.HeroRect.yMin >= layout.TextRect.yMax);
		Assert.True(layout.ArrowRect.yMin >= layout.TextRect.yMax);
		AssertInsideBounds(layout.HeroRect, 512, 512);
		AssertInsideBounds(layout.ArrowRect, 512, 512);
		AssertInsideBounds(layout.TextRect, 512, 512);
	}

	[Fact]
	public void Compute_IconDecal_CentresIconWithoutCornerRounding() {
		SignFaceState face = SignFaceState.Blank;
		face.IconKey = IconRegistry.ToKey(SignIconId.IsoW001);

		SignFaceLayout layout = SignLayoutCalculator.Compute(512, 512, SignLayoutMode.IconDecal, face);

		Assert.True(layout.HasHero);
		Assert.False(layout.HasText);
		Assert.False(layout.HasArrow);
		Assert.False(layout.RoundLeftCorners);
		Assert.False(layout.RoundRightCorners);
		Assert.Equal(layout.HeroRect.width, layout.HeroRect.height);
		AssertInsideBounds(layout.HeroRect, 512, 512);
	}

	[Fact]
	public void Compute_TextDecal_1x1And1x3_KeepTextCentredInsideBounds() {
		SignFaceState face = SignFaceState.Blank;
		face.Text = "REACTOR";

		SignFaceLayout square = SignLayoutCalculator.Compute(512, 512, SignLayoutMode.TextDecal, face);
		Assert.True(square.HasText);
		Assert.Equal(TextAlignmentOptions.Center, square.TextAlignment);
		AssertInsideBounds(square.TextRect, 512, 512);

		SignFaceLayout banner = SignLayoutCalculator.Compute(1536, 512, SignLayoutMode.TextDecal, face);
		Assert.True(banner.HasText);
		Assert.Equal(TextAlignmentOptions.Center, banner.TextAlignment);
		AssertInsideBounds(banner.TextRect, 1536, 512);
	}
}
