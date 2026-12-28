// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Doors;
using Signage.Signs;
using Stationeers.UiKit;
using Xunit;

namespace Signage.Tests;

public sealed class DoorLabelFormatterTests {
	[Fact]
	public void Clean_PreservesMarkdownAndNormalizesNewlines() {
		Assert.Equal("# Deck 2\n**Medbay**", DoorLabelFormatter.Clean("  # Deck 2\r\n**Medbay**  "));
		Assert.Equal("Deck 2\n- Medbay", DoorLabelFormatter.Clean("Deck 2\\n- Medbay"));
		Assert.Equal("Deck 2\nMedbay", DoorLabelFormatter.Clean("Deck 2\rMedbay"));
	}

	[Fact]
	public void Clean_ClampsToMaxLabelLength() {
		string longText = new('A', DoorLabelFormatter.MaxLabelLength + 50);
		Assert.Equal(DoorLabelFormatter.MaxLabelLength, DoorLabelFormatter.Clean(longText).Length);
	}

	[Fact]
	public void ToCustomName_StripsMarkdownAndClampsTo32Chars() {
		Assert.Equal("Deck 2 Medbay", DoorLabelFormatter.ToCustomName("# Deck 2\n**Medbay**", "Door"));
		Assert.Equal("Airlock Suit Helmet", DoorLabelFormatter.ToCustomName("## Airlock\n- *Suit*\n- Helmet", "Door"));
		Assert.Equal("Door", DoorLabelFormatter.ToCustomName("   #   ", "Door"));

		string veryLong = "# " + new string('A', 60);
		Assert.Equal(DoorLabelFormatter.MaxCustomNameLength, DoorLabelFormatter.ToCustomName(veryLong, "Door").Length);
	}

	[Fact]
	public void SignMarkdown_HasHeadingDetectsMarkdownHeadings() {
		Assert.True(SignMarkdown.HasHeading("# Title"));
		Assert.True(SignMarkdown.HasHeading("Line 1\n## Subheading"));
		Assert.True(SignMarkdown.HasHeading("### Small"));
		Assert.False(SignMarkdown.HasHeading("No heading # here"));
		Assert.False(SignMarkdown.HasHeading("**Bold only**"));
	}

	[Fact]
	public void SignMarkdown_StripToPlainNameHandlesMixedSyntaxAndTags() {
		Assert.Equal("Warning High Voltage Check Suit", SignMarkdown.StripToPlainName("# **Warning**\n*High Voltage*\n- <b>Check</b> Suit", 64));
		Assert.Equal("Literal *star", SignMarkdown.StripToPlainName("Literal *star", 32));
	}

	[Theory]
	[InlineData("AIRLOCK", false)]
	[InlineData("DECK 2\nMEDBAY", false)]
	[InlineData("# EXIT", false)]
	[InlineData("# EXIT\n\n", false)]
	[InlineData("# Setup\nMixer 1 = 0", true)]
	[InlineData("- Helmet\n- Suit", true)]
	[InlineData("Line 1\nLine 2\nLine 3", true)]
	public void UiTextFormatter_ShouldLeftAlignMarkdownDistinguishesPlaquesFromNotes(string text, bool expected) {
		Assert.Equal(expected, UiTextFormatter.ShouldLeftAlignMarkdown(text));
	}

	[Fact]
	public void UiTextFormatter_HeadingGapHelpersAvoidDoubleSpacingAndSeparateSections() {
		string[] multiSection = { "# Setup", "Mixer 1 = 0", "## Pressures", "Inlet = 98 kPa" };
		Assert.False(UiTextFormatter.NeedsHeadingTopGap(multiSection, 0));
		Assert.True(UiTextFormatter.NeedsHeadingBottomGap(multiSection, 0));
		Assert.True(UiTextFormatter.NeedsHeadingTopGap(multiSection, 2));
		Assert.True(UiTextFormatter.NeedsHeadingBottomGap(multiSection, 2));

		string[] manualBlank = { "# Setup", "", "## Pressures", "" };
		Assert.False(UiTextFormatter.NeedsHeadingBottomGap(manualBlank, 0));
		Assert.False(UiTextFormatter.NeedsHeadingTopGap(manualBlank, 2));
		Assert.False(UiTextFormatter.NeedsHeadingBottomGap(manualBlank, 2));

		string[] stackedHeadings = { "# Main", "## Subtitle", "Body" };
		Assert.True(UiTextFormatter.NeedsHeadingBottomGap(stackedHeadings, 0));
		Assert.False(UiTextFormatter.NeedsHeadingTopGap(stackedHeadings, 1));
		Assert.True(UiTextFormatter.NeedsHeadingBottomGap(stackedHeadings, 1));
	}
}
