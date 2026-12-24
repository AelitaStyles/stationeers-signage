// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;

namespace Signage.Pictures;

/// <summary>
/// Pure-C# RIFF/WebP header parser, animation detector, and structural sanitiser.
/// Runs safely on headless dedicated servers and unit tests without any native library dependency.
/// </summary>
public static class WebPContainer {
	private const byte Vp8xFlagAnimation = 0x02;
	private const byte Vp8xFlagStripMask = 0x04 | 0x08 | 0x20; // XMP | EXIF | ICCP

	/// <summary>
	/// Returns true when <paramref name="data"/> starts with a <c>RIFF....WEBP</c> container signature.
	/// </summary>
	public static bool HasWebPSignature(byte[] data) {
		if (data == null || data.Length < 12) return false;
		return data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
			&& data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P';
	}

	/// <summary>
	/// Parses canvas dimensions and whether the WebP container carries an animated (<c>VP8X</c> + <c>ANIM</c>) flag.
	/// </summary>
	public static bool TryReadHeader(byte[] data, out int width, out int height, out bool isAnimated) {
		width = 0;
		height = 0;
		isAnimated = false;
		if (!HasWebPSignature(data) || data.Length < 20) return false;

		uint chunkSize = ReadUInt32Le(data, 16);
		if (20L + chunkSize > data.Length) return false;

		if (MatchesFourCc(data, 12, 'V', 'P', '8', ' ')) {
			return TryReadVp8Header(data, chunkSize, out width, out height);
		}
		if (MatchesFourCc(data, 12, 'V', 'P', '8', 'L')) {
			return TryReadVp8LHeader(data, chunkSize, out width, out height);
		}
		if (MatchesFourCc(data, 12, 'V', 'P', '8', 'X')) {
			return TryReadVp8XHeader(data, chunkSize, out width, out height, out isAnimated);
		}

		return false;
	}

	private static bool TryReadVp8Header(byte[] data, uint chunkSize, out int width, out int height) {
		width = 0;
		height = 0;
		// Lossy VP8 bitstream: 3-byte frame tag + 3-byte start code (9D 01 2A) + 2-byte width + 2-byte height
		if (chunkSize < 10 || data.Length < 30 || (data[20] & 0x01) != 0) return false;
		if (data[23] != 0x9D || data[24] != 0x01 || data[25] != 0x2A) return false;
		width = (data[26] | (data[27] << 8)) & 0x3FFF;
		height = (data[28] | (data[29] << 8)) & 0x3FFF;
		return width > 0 && height > 0;
	}

	private static bool TryReadVp8LHeader(byte[] data, uint chunkSize, out int width, out int height) {
		width = 0;
		height = 0;
		// Lossless VP8L bitstream: 0x2F signature + packed 14-bit (width-1) and 14-bit (height-1)
		if (chunkSize < 5 || data.Length < 25 || data[20] != 0x2F) return false;
		uint bits = ReadUInt32Le(data, 21);
		width = (int)(bits & 0x3FFF) + 1;
		height = (int)((bits >> 14) & 0x3FFF) + 1;
		return width > 0 && height > 0;
	}

	private static bool TryReadVp8XHeader(byte[] data, uint chunkSize, out int width, out int height, out bool isAnimated) {
		width = 0;
		height = 0;
		isAnimated = false;
		// Extended VP8X header: 1-byte flags, 3-byte reserved, 3-byte (width-1), 3-byte (height-1)
		if (chunkSize != 10 || data.Length < 30) return false;
		isAnimated = (data[20] & Vp8xFlagAnimation) != 0;
		width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
		height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
		return width > 0 && height > 0;
	}

	/// <summary>Accumulated chunk validation state while sanitising a RIFF WebP container.</summary>
	private struct SanitizeContext {
		public int Width;
		public int Height;
		public long FramePixels;
		public int MaxFrames;
		public long MaxTotalPixels;
		public bool HasAnimChunk;
		public bool HasImageChunk;
		public int AnmfCount;
	}

	/// <summary>
	/// Structurally validates an animated (or extended) WebP container, enforces dimension, frame-count,
	/// and decoded pixel-budget limits, and strips EXIF/XMP/ICCP/unknown metadata chunks and trailing bytes.
	/// </summary>
	public static bool TrySanitizeAndValidate(
		byte[] data,
		int maxDimension,
		int maxFrames,
		long maxTotalPixels,
		out byte[] sanitized,
		out bool isAnimated,
		out string error
	) {
		sanitized = null;
		isAnimated = false;
		error = null;

		if (!TryValidateHeaderAndRiff(data, maxDimension, maxTotalPixels, out int width, out int height, out bool headerAnimated, out long riffEnd, out error)) {
			return false;
		}

		SanitizeContext ctx = new() {
			Width = width,
			Height = height,
			FramePixels = (long)width * height,
			MaxFrames = maxFrames,
			MaxTotalPixels = maxTotalPixels
		};

		using MemoryStream output = new(Math.Min((int)riffEnd, 256 * 1024));
		output.Write(data, 0, 12);

		int pos = 12;
		while (pos < riffEnd) {
			if (!TryProcessChunk(data, riffEnd, ref pos, output, ref ctx, out error)) {
				return false;
			}
		}

		if (!ctx.HasImageChunk) {
			error = "WebP contains no image data.";
			return false;
		}

		isAnimated = headerAnimated && ctx.HasAnimChunk && ctx.AnmfCount > 1;
		sanitized = FinalizeRiffOutput(output);
		return true;
	}

	private static bool TryValidateHeaderAndRiff(
		byte[] data,
		int maxDimension,
		long maxTotalPixels,
		out int width,
		out int height,
		out bool headerAnimated,
		out long riffEnd,
		out string error
	) {
		riffEnd = 0;
		error = null;
		if (!TryReadHeader(data, out width, out height, out headerAnimated)) {
			error = "Invalid WebP header.";
			return false;
		}
		if (width > maxDimension || height > maxDimension) {
			error = $"WebP too large ({width}x{height}, max {maxDimension}px).";
			return false;
		}
		long framePixels = (long)width * height;
		if (framePixels <= 0 || framePixels > maxTotalPixels) {
			error = "WebP exceeds decoded memory budget.";
			return false;
		}

		uint riffSize = ReadUInt32Le(data, 4);
		riffEnd = 8L + riffSize;
		if (riffSize < 12 || riffEnd > data.Length) {
			error = "Truncated WebP RIFF container.";
			return false;
		}
		return true;
	}

	private static bool TryProcessChunk(
		byte[] data,
		long riffEnd,
		ref int pos,
		MemoryStream output,
		ref SanitizeContext ctx,
		out string error
	) {
		error = null;
		if (pos + 8 > riffEnd) {
			error = "Truncated WebP chunk header.";
			return false;
		}

		uint chunkSize = ReadUInt32Le(data, pos + 4);
		long payloadEnd = pos + 8L + chunkSize;
		long paddedEnd = payloadEnd + (chunkSize & 1u);
		if (payloadEnd > riffEnd || paddedEnd > data.Length) {
			error = "Truncated WebP chunk payload.";
			return false;
		}

		if (MatchesFourCc(data, pos, 'V', 'P', '8', 'X')) {
			if (!TryWriteCleanVp8X(data, pos, chunkSize, output, out error)) return false;
			pos = (int)paddedEnd;
			return true;
		}

		if (!TryClassifyChunk(data, pos, chunkSize, ref ctx, out bool keep, out error)) {
			return false;
		}

		if (keep) {
			output.Write(data, pos, 8 + (int)chunkSize);
			if ((chunkSize & 1u) != 0) output.WriteByte(0);
		}

		pos = (int)paddedEnd;
		return true;
	}

	private static bool TryWriteCleanVp8X(byte[] data, int pos, uint chunkSize, MemoryStream output, out string error) {
		error = null;
		if (chunkSize != 10) {
			error = "Malformed WebP VP8X chunk.";
			return false;
		}
		// Write VP8X with EXIF/XMP/ICCP flags cleared
		output.Write(data, pos, 8);
		output.WriteByte((byte)(data[pos + 8] & ~Vp8xFlagStripMask));
		output.Write(data, pos + 9, 9);
		return true;
	}

	private static bool TryClassifyChunk(
		byte[] data,
		int pos,
		uint chunkSize,
		ref SanitizeContext ctx,
		out bool keep,
		out string error
	) {
		keep = false;
		error = null;

		if (MatchesFourCc(data, pos, 'A', 'N', 'I', 'M')) {
			if (chunkSize != 6) {
				error = "Malformed WebP ANIM chunk.";
				return false;
			}
			ctx.HasAnimChunk = true;
			keep = true;
			return true;
		}

		if (MatchesFourCc(data, pos, 'A', 'N', 'M', 'F')) {
			if (!TryValidateAnmfChunk(data, pos, chunkSize, ref ctx, out error)) return false;
			ctx.HasImageChunk = true;
			keep = true;
			return true;
		}

		if (MatchesFourCc(data, pos, 'A', 'L', 'P', 'H')) {
			keep = true;
			return true;
		}

		if (MatchesFourCc(data, pos, 'V', 'P', '8', ' ') || MatchesFourCc(data, pos, 'V', 'P', '8', 'L')) {
			ctx.HasImageChunk = true;
			keep = true;
		}
		return true;
	}

	private static bool TryValidateAnmfChunk(byte[] data, int pos, uint chunkSize, ref SanitizeContext ctx, out string error) {
		error = null;
		// ANMF header is 16 bytes: frameX(3), frameY(3), frameW-1(3), frameH-1(3), duration(3), flags(1)
		if (chunkSize < 24) {
			error = "Malformed WebP ANMF chunk.";
			return false;
		}
		int fx = ReadUInt24Le(data, pos + 8) * 2;
		int fy = ReadUInt24Le(data, pos + 11) * 2;
		int fw = ReadUInt24Le(data, pos + 14) + 1;
		int fh = ReadUInt24Le(data, pos + 17) + 1;
		if (fw <= 0 || fh <= 0 || fx + fw > ctx.Width || fy + fh > ctx.Height) {
			error = "WebP frame bounds exceed canvas.";
			return false;
		}

		ctx.AnmfCount++;
		if (ctx.AnmfCount > ctx.MaxFrames) {
			error = $"WebP has too many frames (max {ctx.MaxFrames}).";
			return false;
		}
		if ((long)ctx.AnmfCount * ctx.FramePixels > ctx.MaxTotalPixels) {
			error = "WebP exceeds decoded memory budget.";
			return false;
		}
		return true;
	}

	private static byte[] FinalizeRiffOutput(MemoryStream output) {
		byte[] result = output.ToArray();
		uint cleanRiffSize = (uint)(result.Length - 8);
		result[4] = (byte)(cleanRiffSize & 0xFF);
		result[5] = (byte)((cleanRiffSize >> 8) & 0xFF);
		result[6] = (byte)((cleanRiffSize >> 16) & 0xFF);
		result[7] = (byte)((cleanRiffSize >> 24) & 0xFF);
		return result;
	}

	private static bool MatchesFourCc(byte[] data, int offset, char a, char b, char c, char d) =>
		data[offset] == (byte)a
		&& data[offset + 1] == (byte)b
		&& data[offset + 2] == (byte)c
		&& data[offset + 3] == (byte)d;

	private static uint ReadUInt32Le(byte[] data, int offset) =>
		(uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));

	private static int ReadUInt24Le(byte[] data, int offset) =>
		data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
}
