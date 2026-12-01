// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Circuitboards;
using Xunit;

namespace Signage.Tests;

public sealed class PayloadEncodingTests {
	[Theory]
	[InlineData("Hello, Stationeers!")]
	[InlineData("Line A|Line B|Line C")]
	[InlineData("Multi\nLine\r\nText\tWith\0Control")]
	[InlineData("Café — 東京 — 🚀⚠️")]
	[InlineData("====/+/+====")]
	[InlineData("   ")]
	public void EncodeDecode_RoundTripsArbitraryStrings(string input) {
		string encoded = PayloadEncoding.Encode(input);

		Assert.DoesNotContain("|", encoded);
		Assert.Equal(input, PayloadEncoding.Decode(encoded));
	}

	[Fact]
	public void Encode_NullAndEmpty_ProduceEmptyString() {
		Assert.Equal(string.Empty, PayloadEncoding.Encode(null));
		Assert.Equal(string.Empty, PayloadEncoding.Encode(string.Empty));
	}

	[Fact]
	public void EncodeDecode_LongString_RoundTrips() {
		string input = new string('A', 4096) + "|" + new string('Z', 4096);
		string encoded = PayloadEncoding.Encode(input);

		Assert.DoesNotContain("|", encoded);
		Assert.Equal(input, PayloadEncoding.Decode(encoded));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	public void Decode_NullOrEmpty_ReturnsDefaultValue(string input) {
		Assert.Equal(string.Empty, PayloadEncoding.Decode(input));
		Assert.Equal("fallback", PayloadEncoding.Decode(input, "fallback"));
	}

	[Theory]
	[InlineData("not!valid!base64")]
	[InlineData("abc")]
	[InlineData("=====")]
	[InlineData("A|B")]
	public void Decode_MalformedBase64_ReturnsDefaultValue(string malformed) {
		Assert.Equal(string.Empty, PayloadEncoding.Decode(malformed));
		Assert.Equal("safe-default", PayloadEncoding.Decode(malformed, "safe-default"));
	}
}
