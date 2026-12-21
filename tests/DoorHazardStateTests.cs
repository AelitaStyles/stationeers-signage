// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Doors;
using Signage.Paint;
using Xunit;

namespace Signage.Tests;

/// <summary>
/// Unit tests for <see cref="DoorHazardState"/> and <see cref="DoorHazardSideState"/>.
/// </summary>
public sealed class DoorHazardStateTests {
	[Fact]
	public void None_IsEmptyOnBothSides() {
		DoorHazardState state = DoorHazardState.None;

		Assert.True(state.IsEmpty);
		Assert.False(state.Front.Enabled);
		Assert.False(state.Back.Enabled);
		Assert.Equal(-1, state.Front.PrimaryColor);
		Assert.Equal(-1, state.Back.SecondaryColor);
	}

	[Fact]
	public void WithSideAndOfSide_UpdateRequestedSideIndependently() {
		var front = new DoorHazardSideState {
			Enabled = true,
			PrimaryColor = 5,
			SecondaryColor = 1,
			PrimaryPhosphor = PhosphorColorId.Amber,
			SecondaryPhosphor = PhosphorColorId.None
		};
		var back = new DoorHazardSideState {
			Enabled = true,
			PrimaryColor = 4,
			SecondaryColor = -1,
			PrimaryPhosphor = PhosphorColorId.None,
			SecondaryPhosphor = PhosphorColorId.Green
		};

		DoorHazardState state = DoorHazardState.None
			.WithSide(isBack: false, front)
			.WithSide(isBack: true, back);

		Assert.False(state.IsEmpty);
		Assert.Equal(front, state.OfSide(isBack: false));
		Assert.Equal(back, state.OfSide(isBack: true));
		Assert.True(state.Front == front);
		Assert.False(state.Front != front);
	}

	[Fact]
	public void EncodeAndTryDecode_RoundTripsBothSides() {
		var original = new DoorHazardState {
			Front = new DoorHazardSideState {
				Enabled = true,
				PrimaryColor = 5,
				SecondaryColor = 0,
				PrimaryPhosphor = PhosphorColorId.Green,
				SecondaryPhosphor = PhosphorColorId.Blue
			},
			Back = new DoorHazardSideState {
				Enabled = false,
				PrimaryColor = -1,
				SecondaryColor = 4,
				PrimaryPhosphor = PhosphorColorId.None,
				SecondaryPhosphor = PhosphorColorId.Amber
			}
		};

		string encoded = original.Encode();
		Assert.True(DoorHazardState.TryDecode(encoded, out DoorHazardState decoded));
		Assert.Equal(original, decoded);
		Assert.True(original == decoded);
		Assert.False(original != decoded);
		Assert.Equal(original.GetHashCode(), decoded.GetHashCode());
	}

	[Fact]
	public void TryDecode_SanitisesOutOfRangeColorsAndPhosphor() {
		Assert.True(DoorHazardState.TryDecode("1,-99,999,250,-5|0,-1,4,1,0", out DoorHazardState decoded));

		Assert.True(decoded.Front.Enabled);
		Assert.Equal(-1, decoded.Front.PrimaryColor);
		Assert.Equal(-1, decoded.Front.SecondaryColor);
		Assert.Equal(PhosphorColorId.None, decoded.Front.PrimaryPhosphor);
		Assert.Equal(PhosphorColorId.None, decoded.Front.SecondaryPhosphor);

		Assert.False(decoded.Back.Enabled);
		Assert.Equal(-1, decoded.Back.PrimaryColor);
		Assert.Equal(4, decoded.Back.SecondaryColor);
		Assert.Equal(PhosphorColorId.Green, decoded.Back.PrimaryPhosphor);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("1,0,0,0,0")]
	[InlineData("1,0,0,0|0,0,0,0,0")]
	[InlineData("1,abc,0,0,0|0,0,0,0,0")]
	public void TryDecode_RejectsMalformedStrings(string raw) {
		Assert.False(DoorHazardState.TryDecode(raw, out DoorHazardState decoded));
		Assert.Equal(DoorHazardState.None, decoded);
	}
}
