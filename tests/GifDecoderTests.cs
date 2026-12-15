// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Signage.Pictures;
using Xunit;

namespace Signage.Tests;

public sealed class GifDecoderTests {
	/// <summary>
	/// Uncompressed LZW encoder (emits ClearCode periodically so codes stay literal) for deterministic test GIFs.
	/// </summary>
	private static byte[] EncodeLiteralLzw(byte[] indices, int minCodeSize) {
		int clearCode = 1 << minCodeSize;
		int eoiCode = clearCode + 1;
		int codeSize = minCodeSize + 1;
		int maxTableBeforeReset = (1 << minCodeSize) - 2;

		List<byte> packed = new();
		int bitBuf = 0;
		int bitCount = 0;

		void Emit(int code) {
			bitBuf |= code << bitCount;
			bitCount += codeSize;
			while (bitCount >= 8) {
				packed.Add((byte)(bitBuf & 0xFF));
				bitBuf >>= 8;
				bitCount -= 8;
			}
		}

		Emit(clearCode);
		int sinceClear = 0;
		for (int i = 0; i < indices.Length; i++) {
			Emit(indices[i]);
			sinceClear++;
			if (sinceClear >= maxTableBeforeReset) {
				Emit(clearCode);
				sinceClear = 0;
			}
		}
		Emit(eoiCode);
		if (bitCount > 0) {
			packed.Add((byte)(bitBuf & 0xFF));
		}

		using MemoryStream ms = new();
		ms.WriteByte((byte)minCodeSize);
		int offset = 0;
		while (offset < packed.Count) {
			int chunk = Math.Min(255, packed.Count - offset);
			ms.WriteByte((byte)chunk);
			for (int i = 0; i < chunk; i++) {
				ms.WriteByte(packed[offset + i]);
			}
			offset += chunk;
		}
		ms.WriteByte(0x00);
		return ms.ToArray();
	}

	private sealed class GifFrameSpec {
		public int Left;
		public int Top;
		public int Width;
		public int Height;
		public byte[] Indices;
		public int Disposal;
		public bool HasTransparent;
		public byte TransparentIndex;
		public int DelayCentiseconds = 10;
		public bool Interlaced;
	}

	private static byte[] BuildGif(
		int width,
		int height,
		byte[] paletteRgb,
		GifFrameSpec[] frames,
		int? netscapeLoopCount = null,
		string comment = null,
		byte[] trailingGarbage = null
	) {
		using MemoryStream ms = new();
		// Header
		ms.Write(Encoding.ASCII.GetBytes("GIF89a"), 0, 6);

		// Logical Screen Descriptor
		int colorEntries = paletteRgb.Length / 3;
		int gctBits = 0;
		while ((1 << (gctBits + 1)) < colorEntries) gctBits++;
		ms.WriteByte((byte)(width & 0xFF));
		ms.WriteByte((byte)(width >> 8));
		ms.WriteByte((byte)(height & 0xFF));
		ms.WriteByte((byte)(height >> 8));
		ms.WriteByte((byte)(0x80 | (gctBits & 0x07)));
		ms.WriteByte(0); // bg index
		ms.WriteByte(0); // pixel aspect

		// Global Colour Table
		int tableBytes = (1 << (gctBits + 1)) * 3;
		ms.Write(paletteRgb, 0, paletteRgb.Length);
		for (int i = paletteRgb.Length; i < tableBytes; i++) ms.WriteByte(0);

		if (netscapeLoopCount.HasValue) {
			ms.WriteByte(0x21);
			ms.WriteByte(0xFF);
			ms.WriteByte(11);
			ms.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"), 0, 11);
			ms.WriteByte(3);
			ms.WriteByte(0x01);
			ms.WriteByte((byte)(netscapeLoopCount.Value & 0xFF));
			ms.WriteByte((byte)(netscapeLoopCount.Value >> 8));
			ms.WriteByte(0x00);
		}

		if (!string.IsNullOrEmpty(comment)) {
			byte[] cBytes = Encoding.ASCII.GetBytes(comment);
			ms.WriteByte(0x21);
			ms.WriteByte(0xFE);
			ms.WriteByte((byte)cBytes.Length);
			ms.Write(cBytes, 0, cBytes.Length);
			ms.WriteByte(0x00);
		}

		int minCodeSize = Math.Max(2, gctBits + 1);
		foreach (GifFrameSpec f in frames) {
			// Graphic Control Extension
			ms.WriteByte(0x21);
			ms.WriteByte(0xF9);
			ms.WriteByte(4);
			byte gcePacked = (byte)(((f.Disposal & 0x07) << 2) | (f.HasTransparent ? 0x01 : 0x00));
			ms.WriteByte(gcePacked);
			ms.WriteByte((byte)(f.DelayCentiseconds & 0xFF));
			ms.WriteByte((byte)(f.DelayCentiseconds >> 8));
			ms.WriteByte(f.TransparentIndex);
			ms.WriteByte(0x00);

			// Image Descriptor
			ms.WriteByte(0x2C);
			ms.WriteByte((byte)(f.Left & 0xFF));
			ms.WriteByte((byte)(f.Left >> 8));
			ms.WriteByte((byte)(f.Top & 0xFF));
			ms.WriteByte((byte)(f.Top >> 8));
			ms.WriteByte((byte)(f.Width & 0xFF));
			ms.WriteByte((byte)(f.Width >> 8));
			ms.WriteByte((byte)(f.Height & 0xFF));
			ms.WriteByte((byte)(f.Height >> 8));
			ms.WriteByte(f.Interlaced ? (byte)0x40 : (byte)0x00);

			byte[] lzw = EncodeLiteralLzw(f.Indices, minCodeSize);
			ms.Write(lzw, 0, lzw.Length);
		}

		ms.WriteByte(0x3B);
		if (trailingGarbage != null && trailingGarbage.Length > 0) {
			ms.Write(trailingGarbage, 0, trailingGarbage.Length);
		}
		return ms.ToArray();
	}

	internal static byte[] BuildMinimalGif(int width, int height) {
		byte[] palette = {
			255, 0, 0,   // 0: Red
			0, 255, 0,   // 1: Green
			0, 0, 255,   // 2: Blue
			255, 255, 0  // 3: Yellow
		};
		return BuildGif(
			width,
			height,
			palette,
			new[] {
				new GifFrameSpec {
					Left = 0,
					Top = 0,
					Width = Math.Min(width, 2),
					Height = Math.Min(height, 2),
					Indices = new byte[Math.Min(width, 2) * Math.Min(height, 2)],
					DelayCentiseconds = 10
				}
			},
			netscapeLoopCount: 0
		);
	}

	private static (byte r, byte g, byte b, byte a) GetBottomUpPixel(byte[] rgba, int width, int x, int bottomUpY) {
		int idx = (bottomUpY * width + x) * 4;
		return (rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]);
	}

	[Fact]
	public void TryDecode_SingleFrame_ProducesBottomUpRgba32() {
		byte[] palette = {
			255, 0, 0,   // 0: Red (top-left)
			0, 255, 0,   // 1: Green (top-right)
			0, 0, 255,   // 2: Blue (bottom-left)
			255, 255, 0  // 3: Yellow (bottom-right)
		};
		byte[] gif = BuildGif(
			2, 2, palette,
			new[] {
				new GifFrameSpec {
					Width = 2, Height = 2,
					Indices = new byte[] { 0, 1, 2, 3 },
					DelayCentiseconds = 5
				}
			}
		);

		Assert.True(GifDecoder.TryDecode(gif, 512, 120, 1024 * 1024, out DecodedGif decoded, out string err));
		Assert.Null(err);
		Assert.Equal(2, decoded.Width);
		Assert.Equal(2, decoded.Height);
		Assert.Equal(1, decoded.FrameCount);
		Assert.Equal(-1, decoded.LoopCount); // No NETSCAPE2.0 block => play once
		Assert.Equal(0.05f, decoded.FrameDelaysSeconds[0], precision: 3);

		// Unity bottom-up: row 1 is GIF top row (Red, Green), row 0 is GIF bottom row (Blue, Yellow)
		Assert.Equal((255, 0, 0, 255), GetBottomUpPixel(decoded.Frames[0], 2, 0, 1));
		Assert.Equal((0, 255, 0, 255), GetBottomUpPixel(decoded.Frames[0], 2, 1, 1));
		Assert.Equal((0, 0, 255, 255), GetBottomUpPixel(decoded.Frames[0], 2, 0, 0));
		Assert.Equal((255, 255, 0, 255), GetBottomUpPixel(decoded.Frames[0], 2, 1, 0));
	}

	[Fact]
	public void TryDecode_HandlesTransparencyDisposalAndLoopCount() {
		byte[] palette = {
			255, 0, 0,   // 0: Red
			0, 255, 0,   // 1: Green
			0, 0, 255,   // 2: Blue
			0, 0, 0      // 3: Transparent key
		};

		byte[] gif = BuildGif(
			2, 1, palette,
			new[] {
				// Frame 0: Red, Green; keep (disposal 1), delay 0 => clamped to 0.10 s
				new GifFrameSpec {
					Width = 2, Height = 1,
					Indices = new byte[] { 0, 1 },
					Disposal = 1,
					DelayCentiseconds = 0
				},
				// Frame 1: Transparent left, Blue right; restore to background (disposal 2)
				new GifFrameSpec {
					Width = 2, Height = 1,
					Indices = new byte[] { 3, 2 },
					Disposal = 2,
					HasTransparent = true,
					TransparentIndex = 3,
					DelayCentiseconds = 1 // 10 ms => clamped to 0.10 s
				},
				// Frame 2: Only left pixel drawn Green; right pixel should be transparent from disposal 2
				new GifFrameSpec {
					Left = 0, Top = 0, Width = 1, Height = 1,
					Indices = new byte[] { 1 },
					Disposal = 3, // Restore to previous
					DelayCentiseconds = 25
				},
				// Frame 3: Transparent over restored canvas (both transparent)
				new GifFrameSpec {
					Left = 0, Top = 0, Width = 1, Height = 1,
					Indices = new byte[] { 3 },
					HasTransparent = true,
					TransparentIndex = 3,
					DelayCentiseconds = 10
				}
			},
			netscapeLoopCount: 3
		);

		Assert.True(GifDecoder.TryDecode(gif, 512, 120, 1024 * 1024, out DecodedGif decoded, out string err));
		Assert.Null(err);
		Assert.Equal(4, decoded.FrameCount);
		Assert.Equal(3, decoded.LoopCount);
		Assert.Equal(0.10f, decoded.FrameDelaysSeconds[0], precision: 3);
		Assert.Equal(0.10f, decoded.FrameDelaysSeconds[1], precision: 3);
		Assert.Equal(0.25f, decoded.FrameDelaysSeconds[2], precision: 3);

		// Frame 1: left stays Red (transparent overlay), right becomes Blue
		Assert.Equal((255, 0, 0, 255), GetBottomUpPixel(decoded.Frames[1], 2, 0, 0));
		Assert.Equal((0, 0, 255, 255), GetBottomUpPixel(decoded.Frames[1], 2, 1, 0));

		// Frame 2: disposal 2 cleared canvas before frame 2; left is Green, right is transparent
		Assert.Equal((0, 255, 0, 255), GetBottomUpPixel(decoded.Frames[2], 2, 0, 0));
		Assert.Equal((0, 0, 0, 0), GetBottomUpPixel(decoded.Frames[2], 2, 1, 0));

		// Frame 3: disposal 3 restored canvas prior to frame 2 (transparent), transparent overlay keeps it transparent
		Assert.Equal((0, 0, 0, 0), GetBottomUpPixel(decoded.Frames[3], 2, 0, 0));
		Assert.Equal((0, 0, 0, 0), GetBottomUpPixel(decoded.Frames[3], 2, 1, 0));
	}

	[Fact]
	public void TryDecode_Interlaced4Pass_PlacesRowsInCorrectOrder() {
		// 1x8 interlaced image: source rows arrive in order 0, 4, 2, 6, 1, 3, 5, 7
		byte[] palette = new byte[8 * 3];
		for (int i = 0; i < 8; i++) {
			palette[i * 3] = (byte)(i * 30);
			palette[i * 3 + 1] = 10;
			palette[i * 3 + 2] = 20;
		}
		// Assign each interlaced source row the index equal to its expected final top-down row
		byte[] interlacedIndices = { 0, 4, 2, 6, 1, 3, 5, 7 };

		byte[] gif = BuildGif(
			1, 8, palette,
			new[] {
				new GifFrameSpec {
					Width = 1, Height = 8,
					Indices = interlacedIndices,
					Interlaced = true
				}
			}
		);

		Assert.True(GifDecoder.TryDecode(gif, 512, 120, 1024 * 1024, out DecodedGif decoded, out string err));
		Assert.Null(err);
		for (int topDownY = 0; topDownY < 8; topDownY++) {
			int bottomUpY = 7 - topDownY;
			var px = GetBottomUpPixel(decoded.Frames[0], 1, 0, bottomUpY);
			Assert.Equal((byte)(topDownY * 30), px.r);
		}
	}

	[Fact]
	public void TrySanitizeAndValidate_StripsCommentsAndTrailingPolyglotWhilePreservingLoop() {
		byte[] palette = { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
		byte[] dirty = BuildGif(
			2, 2, palette,
			new[] {
				new GifFrameSpec { Width = 2, Height = 2, Indices = new byte[] { 0, 1, 2, 3 } }
			},
			netscapeLoopCount: 0,
			comment: "SECRET_COMMENT_METADATA",
			trailingGarbage: Encoding.ASCII.GetBytes("POLYGLOT_PAYLOAD_AFTER_TRAILER")
		);

		Assert.True(GifDecoder.TrySanitizeAndValidate(dirty, 512, 120, 1024 * 1024, out byte[] clean, out string err));
		Assert.Null(err);
		Assert.True(clean.Length < dirty.Length);

		string cleanAscii = Encoding.ASCII.GetString(clean);
		Assert.DoesNotContain("SECRET_COMMENT_METADATA", cleanAscii);
		Assert.DoesNotContain("POLYGLOT_PAYLOAD_AFTER_TRAILER", cleanAscii);
		Assert.Contains("NETSCAPE2.0", cleanAscii);

		Assert.True(GifDecoder.TryDecode(clean, 512, 120, 1024 * 1024, out DecodedGif decoded, out _));
		Assert.Equal(0, decoded.LoopCount);
		Assert.Equal(1, decoded.FrameCount);
	}

	[Fact]
	public void TrySanitizeAndValidate_EnforcesFrameCountPixelBudgetAndBounds() {
		byte[] palette = { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
		GifFrameSpec[] threeFrames = {
			new() { Width = 4, Height = 4, Indices = new byte[16] },
			new() { Width = 4, Height = 4, Indices = new byte[16] },
			new() { Width = 4, Height = 4, Indices = new byte[16] }
		};
		byte[] gif = BuildGif(4, 4, palette, threeFrames);

		// Rejects when frame cap exceeded
		Assert.False(GifDecoder.TrySanitizeAndValidate(gif, 512, maxFrames: 2, maxTotalPixels: 1000, out _, out string frameErr));
		Assert.Contains("too many frames", frameErr, StringComparison.OrdinalIgnoreCase);

		// Rejects when total pixel budget exceeded (3 * 16 = 48 > 32)
		Assert.False(GifDecoder.TrySanitizeAndValidate(gif, 512, maxFrames: 10, maxTotalPixels: 32, out _, out string budgetErr));
		Assert.Contains("budget", budgetErr, StringComparison.OrdinalIgnoreCase);

		// Rejects truncated stream
		byte[] truncated = new byte[gif.Length - 6];
		Array.Copy(gif, truncated, truncated.Length);
		Assert.False(GifDecoder.TrySanitizeAndValidate(truncated, 512, 10, 1000, out _, out _));

		// Rejects frame sub-rect exceeding logical screen
		byte[] oob = BuildGif(
			2, 2, palette,
			new[] { new GifFrameSpec { Left = 1, Top = 1, Width = 2, Height = 2, Indices = new byte[4] } }
		);
		Assert.False(GifDecoder.TrySanitizeAndValidate(oob, 512, 10, 1000, out _, out _));
	}

	[Fact]
	public void TryDecodeFirstFrame_ReturnsFirstFrameOnly() {
		byte[] palette = { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
		byte[] gif = BuildGif(
			2, 1, palette,
			new[] {
				new GifFrameSpec { Width = 2, Height = 1, Indices = new byte[] { 0, 1 } },
				new GifFrameSpec { Width = 2, Height = 1, Indices = new byte[] { 2, 2 } }
			}
		);

		Assert.True(GifDecoder.TryDecodeFirstFrame(gif, 512, out int w, out int h, out byte[] rgba));
		Assert.Equal(2, w);
		Assert.Equal(1, h);
		Assert.Equal((255, 0, 0, 255), GetBottomUpPixel(rgba, 2, 0, 0));
		Assert.Equal((0, 255, 0, 255), GetBottomUpPixel(rgba, 2, 1, 0));
	}
}
