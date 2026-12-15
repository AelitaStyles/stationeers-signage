// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Text;
using Signage.Pictures;
using Xunit;

namespace Signage.Tests;

public sealed class WebPContainerTests {
	private static void WriteUInt32Le(Stream s, uint v) {
		s.WriteByte((byte)(v & 0xFF));
		s.WriteByte((byte)((v >> 8) & 0xFF));
		s.WriteByte((byte)((v >> 16) & 0xFF));
		s.WriteByte((byte)((v >> 24) & 0xFF));
	}

	private static void WriteUInt24Le(Stream s, int v) {
		s.WriteByte((byte)(v & 0xFF));
		s.WriteByte((byte)((v >> 8) & 0xFF));
		s.WriteByte((byte)((v >> 16) & 0xFF));
	}

	private static void WriteChunk(Stream s, string fourCc, byte[] payload) {
		byte[] id = Encoding.ASCII.GetBytes(fourCc);
		s.Write(id, 0, 4);
		WriteUInt32Le(s, (uint)payload.Length);
		s.Write(payload, 0, payload.Length);
		if ((payload.Length & 1) != 0) s.WriteByte(0);
	}

	private static byte[] WrapRiff(byte[] body, byte[] trailingGarbage = null) {
		using MemoryStream ms = new();
		ms.Write(Encoding.ASCII.GetBytes("RIFF"), 0, 4);
		WriteUInt32Le(ms, (uint)(4 + body.Length));
		ms.Write(Encoding.ASCII.GetBytes("WEBP"), 0, 4);
		ms.Write(body, 0, body.Length);
		if (trailingGarbage != null && trailingGarbage.Length > 0) {
			ms.Write(trailingGarbage, 0, trailingGarbage.Length);
		}
		return ms.ToArray();
	}

	private static byte[] BuildAnimatedWebP(
		int width,
		int height,
		int frameCount,
		bool withMetadata = false,
		byte[] trailingGarbage = null,
		int? overrideFrameW = null
	) {
		using MemoryStream body = new();

		// VP8X chunk (10 bytes)
		using (MemoryStream vp8x = new()) {
			byte flags = 0x02; // Animation
			if (withMetadata) flags |= 0x04 | 0x08 | 0x20; // XMP | EXIF | ICCP
			vp8x.WriteByte(flags);
			vp8x.WriteByte(0);
			vp8x.WriteByte(0);
			vp8x.WriteByte(0);
			WriteUInt24Le(vp8x, width - 1);
			WriteUInt24Le(vp8x, height - 1);
			WriteChunk(body, "VP8X", vp8x.ToArray());
		}

		// ANIM chunk (6 bytes: 4-byte bg + 2-byte loop count)
		WriteChunk(body, "ANIM", new byte[] { 0, 0, 0, 0, 0, 0 });

		// ANMF chunks
		int fw = overrideFrameW ?? width;
		for (int i = 0; i < frameCount; i++) {
			using MemoryStream anmf = new();
			WriteUInt24Le(anmf, 0); // x / 2
			WriteUInt24Le(anmf, 0); // y / 2
			WriteUInt24Le(anmf, fw - 1);
			WriteUInt24Le(anmf, height - 1);
			WriteUInt24Le(anmf, 100); // 100 ms
			anmf.WriteByte(0); // flags
			// Minimal VP8L sub-chunk payload inside ANMF (8 bytes)
			WriteChunk(anmf, "VP8L", new byte[] { 0x2F, 0, 0, 0, 0 });
			WriteChunk(body, "ANMF", anmf.ToArray());
		}

		if (withMetadata) {
			WriteChunk(body, "EXIF", Encoding.ASCII.GetBytes("SECRET_EXIF_DATA"));
			WriteChunk(body, "XMP ", Encoding.ASCII.GetBytes("SECRET_XMP_DATA"));
			WriteChunk(body, "ICCP", Encoding.ASCII.GetBytes("SECRET_ICCP"));
		}

		return WrapRiff(body.ToArray(), trailingGarbage);
	}

	[Fact]
	public void TryReadHeader_ParsesVp8Vp8lAndVp8x() {
		// VP8 (lossy) 320x240
		byte[] vp8Payload = new byte[10];
		vp8Payload[0] = 0x00; // keyframe
		vp8Payload[3] = 0x9D;
		vp8Payload[4] = 0x01;
		vp8Payload[5] = 0x2A;
		vp8Payload[6] = 320 & 0xFF;
		vp8Payload[7] = 320 >> 8;
		vp8Payload[8] = 240 & 0xFF;
		vp8Payload[9] = 240 >> 8;
		using MemoryStream vp8Body = new();
		WriteChunk(vp8Body, "VP8 ", vp8Payload);
		byte[] vp8 = WrapRiff(vp8Body.ToArray());

		Assert.True(WebPContainer.TryReadHeader(vp8, out int w1, out int h1, out bool anim1));
		Assert.Equal(320, w1);
		Assert.Equal(240, h1);
		Assert.False(anim1);

		// VP8L (lossless) 640x360
		uint packed = ((640u - 1u) & 0x3FFFu) | (((360u - 1u) & 0x3FFFu) << 14);
		byte[] vp8lPayload = {
			0x2F,
			(byte)(packed & 0xFF),
			(byte)((packed >> 8) & 0xFF),
			(byte)((packed >> 16) & 0xFF),
			(byte)((packed >> 24) & 0xFF)
		};
		using MemoryStream vp8lBody = new();
		WriteChunk(vp8lBody, "VP8L", vp8lPayload);
		byte[] vp8l = WrapRiff(vp8lBody.ToArray());

		Assert.True(WebPContainer.TryReadHeader(vp8l, out int w2, out int h2, out bool anim2));
		Assert.Equal(640, w2);
		Assert.Equal(360, h2);
		Assert.False(anim2);

		// VP8X (animated) 480x270
		byte[] animWebp = BuildAnimatedWebP(480, 270, frameCount: 2);
		Assert.True(WebPContainer.TryReadHeader(animWebp, out int w3, out int h3, out bool anim3));
		Assert.Equal(480, w3);
		Assert.Equal(270, h3);
		Assert.True(anim3);
	}

	[Fact]
	public void TrySanitizeAndValidate_StripsMetadataAndTrailingPolyglotAndClearsVp8xFlags() {
		byte[] dirty = BuildAnimatedWebP(
			128, 128, frameCount: 3,
			withMetadata: true,
			trailingGarbage: Encoding.ASCII.GetBytes("TRAILING_POLYGLOT_PAYLOAD")
		);

		Assert.True(WebPContainer.TrySanitizeAndValidate(dirty, 1024, 120, 12_582_912L, out byte[] clean, out bool isAnim, out string err));
		Assert.Null(err);
		Assert.True(isAnim);
		Assert.True(clean.Length < dirty.Length);

		string cleanAscii = Encoding.ASCII.GetString(clean);
		Assert.DoesNotContain("SECRET_EXIF_DATA", cleanAscii);
		Assert.DoesNotContain("SECRET_XMP_DATA", cleanAscii);
		Assert.DoesNotContain("SECRET_ICCP", cleanAscii);
		Assert.DoesNotContain("TRAILING_POLYGLOT_PAYLOAD", cleanAscii);

		// VP8X flags at byte 20 should have EXIF/XMP/ICCP bits cleared while Animation bit (0x02) stays set
		Assert.Equal(0x02, clean[20]);
		// RIFF size header matches exact output length - 8
		uint riffSize = (uint)(clean[4] | (clean[5] << 8) | (clean[6] << 16) | (clean[7] << 24));
		Assert.Equal((uint)(clean.Length - 8), riffSize);
	}

	[Fact]
	public void TrySanitizeAndValidate_EnforcesFrameCapPixelBudgetAndFrameBounds() {
		byte[] threeFrames = BuildAnimatedWebP(16, 16, frameCount: 3);

		// Frame cap exceeded
		Assert.False(WebPContainer.TrySanitizeAndValidate(threeFrames, 1024, maxFrames: 2, maxTotalPixels: 10000, out _, out _, out string frameErr));
		Assert.Contains("too many frames", frameErr, StringComparison.OrdinalIgnoreCase);

		// Pixel budget exceeded (3 * 256 = 768 > 512)
		Assert.False(WebPContainer.TrySanitizeAndValidate(threeFrames, 1024, maxFrames: 10, maxTotalPixels: 512, out _, out _, out string budgetErr));
		Assert.Contains("budget", budgetErr, StringComparison.OrdinalIgnoreCase);

		// Frame width exceeds canvas
		byte[] oob = BuildAnimatedWebP(16, 16, frameCount: 2, overrideFrameW: 32);
		Assert.False(WebPContainer.TrySanitizeAndValidate(oob, 1024, maxFrames: 10, maxTotalPixels: 10000, out _, out _, out _));

		// Validated by PictureSanitizer.ValidateUploadedBlob
		string hash = PictureSanitizer.ComputeSha256Hex(threeFrames);
		Assert.True(PictureSanitizer.ValidateUploadedBlob(threeFrames, hash, out string valErr, useProtocolCaps: true));
		Assert.Null(valErr);
	}
}
