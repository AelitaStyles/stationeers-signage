// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;

namespace Signage.Pictures;

/// <summary>
/// Pure-C# decoded animated GIF payload containing bottom-up RGBA32 frames ready for Unity Texture2D upload.
/// </summary>
public sealed class DecodedGif {
	public int Width { get; }
	public int Height { get; }
	public byte[][] Frames { get; }
	public float[] FrameDelaysSeconds { get; }

	/// <summary>
	/// NETSCAPE2.0 / ANIMEXTS1.0 loop count: <c>0</c> = infinite loop,
	/// <c>&gt; 0</c> = repeat N times after the initial play, <c>-1</c> = no loop extension (play once).
	/// </summary>
	public int LoopCount { get; }

	public int FrameCount => Frames.Length;

	internal DecodedGif(int width, int height, byte[][] frames, float[] frameDelaysSeconds, int loopCount) {
		Width = width;
		Height = height;
		Frames = frames;
		FrameDelaysSeconds = frameDelaysSeconds;
		LoopCount = loopCount;
	}
}

/// <summary>
/// Self-contained, zero-dependency pure-C# GIF87a / GIF89a decoder and structural sanitiser.
/// Runs safely on headless dedicated servers and background thread-pool workers without touching Unity APIs.
/// </summary>
public static class GifDecoder {
	private const float MinValidDelaySeconds = 0.02f;
	private const float DefaultFrameDelaySeconds = 0.10f;
	private const int MaxLzwTableSize = 4096;

	private static readonly int[] InterlaceStarts = { 0, 4, 2, 1 };
	private static readonly int[] InterlaceSteps = { 8, 8, 4, 2 };

	/// <summary>
	/// Returns true when <paramref name="data"/> starts with a valid <c>GIF87a</c> or <c>GIF89a</c> signature.
	/// </summary>
	public static bool HasGifSignature(byte[] data) {
		if (data == null || data.Length < 6) return false;
		return data[0] == (byte)'G'
			&& data[1] == (byte)'I'
			&& data[2] == (byte)'F'
			&& data[3] == (byte)'8'
			&& (data[4] == (byte)'7' || data[4] == (byte)'9')
			&& data[5] == (byte)'a';
	}

	/// <summary>
	/// Reads Logical Screen Descriptor dimensions from a GIF header without decoding frames.
	/// </summary>
	public static bool TryReadHeader(byte[] data, out int width, out int height) {
		width = 0;
		height = 0;
		if (data == null || data.Length < 13 || !HasGifSignature(data)) {
			return false;
		}
		width = data[6] | (data[7] << 8);
		height = data[8] | (data[9] << 8);
		return width > 0 && height > 0;
	}

	/// <summary>Parsed GIF logical screen header and global colour table offsets.</summary>
	private readonly struct GifHeaderInfo {
		public readonly int Width;
		public readonly int Height;
		public readonly long FramePixels;
		public readonly bool HasGct;
		public readonly int GctEntries;
		public readonly int GctOffset;
		public readonly int DataStart;

		public GifHeaderInfo(int width, int height, bool hasGct, int gctEntries, int gctOffset, int dataStart) {
			Width = width;
			Height = height;
			FramePixels = (long)width * height;
			HasGct = hasGct;
			GctEntries = gctEntries;
			GctOffset = gctOffset;
			DataStart = dataStart;
		}
	}

	/// <summary>Parsed GIF image descriptor bounds, interlacing flag, and local colour table offsets.</summary>
	private readonly struct FrameDescriptor {
		public readonly int Left;
		public readonly int Top;
		public readonly int Width;
		public readonly int Height;
		public readonly bool HasLct;
		public readonly bool Interlaced;
		public readonly int LctEntries;
		public readonly int LctOffset;

		public FrameDescriptor(int left, int top, int width, int height, bool hasLct, bool interlaced, int lctEntries, int lctOffset) {
			Left = left;
			Top = top;
			Width = width;
			Height = height;
			HasLct = hasLct;
			Interlaced = interlaced;
			LctEntries = lctEntries;
			LctOffset = lctOffset;
		}
	}

	/// <summary>Mutable state tracked while walking and sanitising a GIF stream.</summary>
	private struct SanitizeState {
		public int FrameCount;
		public byte[] IndexScratch;
		public bool HasPendingGce;
		public int PendingGceStart;
		public int PendingGceLength;
	}

	/// <summary>Mutable compositing canvas and frame buffer state during full GIF decoding.</summary>
	private struct DecodeState {
		public byte[] Canvas;
		public byte[] PrevCanvas;
		public byte[] IndexScratch;
		public List<byte[]> Frames;
		public List<float> Delays;
		public int LoopCount;
		public int Disposal;
		public bool HasTransparent;
		public int TransparentIndex;
		public float FrameDelay;

		/// <summary>Resets per-frame Graphics Control Extension fields to GIF defaults.</summary>
		public void ResetGce() {
			Disposal = 0;
			HasTransparent = false;
			TransparentIndex = 0;
			FrameDelay = DefaultFrameDelaySeconds;
		}
	}

	private static bool TryParseHeaderAndGct(
		byte[] data,
		int maxDimension,
		long maxTotalPixels,
		out GifHeaderInfo header,
		out string error
	) {
		header = default;
		error = null;
		if (!TryReadHeader(data, out int width, out int height)) {
			error = "Invalid GIF header.";
			return false;
		}
		if (width > maxDimension || height > maxDimension) {
			error = $"GIF too large ({width}x{height}, max {maxDimension}px).";
			return false;
		}
		long framePixels = (long)width * height;
		if (framePixels <= 0 || framePixels > maxTotalPixels) {
			error = $"GIF exceeds decoded pixel budget ({width}x{height}).";
			return false;
		}

		byte lsdPacked = data[10];
		bool hasGct = (lsdPacked & 0x80) != 0;
		int gctEntries = hasGct ? 1 << ((lsdPacked & 0x07) + 1) : 0;
		int gctBytes = gctEntries * 3;
		if (13 + gctBytes > data.Length) {
			error = "Truncated GIF colour table.";
			return false;
		}

		header = new GifHeaderInfo(width, height, hasGct, gctEntries, 13, 13 + gctBytes);
		return true;
	}

	private static bool TryParseFrameDescriptor(
		byte[] data,
		ref int pos,
		GifHeaderInfo header,
		out FrameDescriptor desc,
		out string error
	) {
		desc = default;
		error = null;
		if (pos + 9 > data.Length) {
			error = "Truncated GIF image descriptor.";
			return false;
		}

		int left = data[pos] | (data[pos + 1] << 8);
		int top = data[pos + 2] | (data[pos + 3] << 8);
		int fw = data[pos + 4] | (data[pos + 5] << 8);
		int fh = data[pos + 6] | (data[pos + 7] << 8);
		byte imgPacked = data[pos + 8];
		pos += 9;

		if (fw <= 0 || fh <= 0 || left + fw > header.Width || top + fh > header.Height) {
			error = "GIF frame bounds exceed logical screen.";
			return false;
		}

		bool hasLct = (imgPacked & 0x80) != 0;
		bool interlaced = (imgPacked & 0x40) != 0;
		int lctEntries = hasLct ? 1 << ((imgPacked & 0x07) + 1) : 0;
		int lctOffset = pos;
		int lctBytes = lctEntries * 3;
		if (pos + lctBytes + 1 > data.Length) {
			error = "Truncated GIF local colour table.";
			return false;
		}
		pos += lctBytes;

		desc = new FrameDescriptor(left, top, fw, fh, hasLct, interlaced, lctEntries, lctOffset);
		return true;
	}

	private static bool TryDecompressFramePixels(
		byte[] data,
		ref int pos,
		int pixelCount,
		ref byte[] indexScratch,
		out string error
	) {
		error = null;
		int lzwMinCodeSize = data[pos++];
		if (lzwMinCodeSize < 2 || lzwMinCodeSize > 8) {
			error = "Invalid GIF LZW code size.";
			return false;
		}

		if (indexScratch == null || indexScratch.Length < pixelCount) {
			indexScratch = new byte[pixelCount];
		}

		int lzwStart = pos;
		if (!SkipSubBlocks(data, ref pos)) {
			error = "Truncated GIF image data.";
			return false;
		}

		if (!TryDecompressLzw(data, lzwStart, pos, lzwMinCodeSize, indexScratch, pixelCount)) {
			error = "Corrupt GIF LZW image data.";
			return false;
		}
		return true;
	}

	/// <summary>
	/// Structurally validates a GIF stream, enforces dimension, frame-count, and decoded pixel-budget limits,
	/// and strips comments, unknown extensions, and trailing polyglot bytes without re-quantising image data.
	/// </summary>
	public static bool TrySanitizeAndValidate(
		byte[] data,
		int maxDimension,
		int maxFrames,
		long maxTotalPixels,
		out byte[] sanitized,
		out string error
	) {
		sanitized = null;
		if (!TryParseHeaderAndGct(data, maxDimension, maxTotalPixels, out GifHeaderInfo header, out error)) {
			return false;
		}

		using MemoryStream output = new(Math.Min(data.Length, 256 * 1024));
		output.Write(data, 0, header.DataStart);

		int pos = header.DataStart;
		SanitizeState state = default;

		while (pos < data.Length) {
			byte introducer = data[pos++];
			if (introducer == 0x3B) break;

			if (!TrySanitizeBlock(data, introducer, ref pos, header, maxFrames, maxTotalPixels, output, ref state, out error)) {
				return false;
			}
		}

		if (state.FrameCount == 0) {
			error = "GIF contains no image frames.";
			return false;
		}

		output.WriteByte(0x3B);
		sanitized = output.ToArray();
		return true;
	}

	private static bool TrySanitizeBlock(
		byte[] data,
		byte introducer,
		ref int pos,
		GifHeaderInfo header,
		int maxFrames,
		long maxTotalPixels,
		MemoryStream output,
		ref SanitizeState state,
		out string error
	) {
		if (introducer == 0x21) {
			return TrySanitizeExtension(data, ref pos, output, ref state, out error);
		}
		if (introducer == 0x2C) {
			return TrySanitizeFrame(data, ref pos, header, maxFrames, maxTotalPixels, output, ref state, out error);
		}
		error = "Malformed GIF block stream.";
		return false;
	}

	private static bool TrySanitizeExtension(
		byte[] data,
		ref int pos,
		MemoryStream output,
		ref SanitizeState state,
		out string error
	) {
		error = null;
		if (pos >= data.Length) {
			error = "Truncated GIF extension.";
			return false;
		}
		byte label = data[pos++];
		int extStart = pos - 2;

		if (label == 0xF9) {
			if (pos + 6 > data.Length || data[pos] != 4 || data[pos + 5] != 0) {
				error = "Malformed GIF graphic control extension.";
				return false;
			}
			pos += 6;
			state.HasPendingGce = true;
			state.PendingGceStart = extStart;
			state.PendingGceLength = pos - extStart;
			return true;
		}

		if (label == 0xFF) {
			bool isLoopExt = IsNetscapeLoopAppExtension(data, pos);
			if (!SkipSubBlocks(data, ref pos)) {
				error = "Truncated GIF application extension.";
				return false;
			}
			if (isLoopExt) output.Write(data, extStart, pos - extStart);
			return true;
		}

		if (!SkipSubBlocks(data, ref pos)) {
			error = "Truncated GIF extension block.";
			return false;
		}
		return true;
	}

	private static bool TrySanitizeFrame(
		byte[] data,
		ref int pos,
		GifHeaderInfo header,
		int maxFrames,
		long maxTotalPixels,
		MemoryStream output,
		ref SanitizeState state,
		out string error
	) {
		int imgStart = pos - 1;
		if (!TryParseFrameDescriptor(data, ref pos, header, out FrameDescriptor desc, out error)) {
			return false;
		}

		state.FrameCount++;
		if (state.FrameCount > maxFrames) {
			error = $"GIF has too many frames (max {maxFrames}).";
			return false;
		}
		if ((long)state.FrameCount * header.FramePixels > maxTotalPixels) {
			error = "GIF exceeds decoded memory budget.";
			return false;
		}
		if (!header.HasGct && !desc.HasLct) {
			error = "GIF frame has no colour table.";
			return false;
		}
		if (!TryDecompressFramePixels(data, ref pos, desc.Width * desc.Height, ref state.IndexScratch, out error)) {
			return false;
		}

		if (state.HasPendingGce) {
			output.Write(data, state.PendingGceStart, state.PendingGceLength);
			state.HasPendingGce = false;
		}
		output.Write(data, imgStart, pos - imgStart);
		return true;
	}

	/// <summary>
	/// Decodes all frames of a GIF into bottom-up RGBA32 buffers with frame delays and loop count.
	/// </summary>
	public static bool TryDecode(
		byte[] data,
		int maxDimension,
		int maxFrames,
		long maxTotalPixels,
		out DecodedGif result,
		out string error
	) => TryDecodeInternal(data, maxDimension, maxFrames, maxTotalPixels, firstFrameOnly: false, out result, out error);

	/// <summary>
	/// Decodes only the first frame of a GIF into a bottom-up RGBA32 buffer for fast picker thumbnails.
	/// </summary>
	public static bool TryDecodeFirstFrame(
		byte[] data,
		int maxDimension,
		out int width,
		out int height,
		out byte[] rgba32BottomUp
	) {
		width = 0;
		height = 0;
		rgba32BottomUp = null;

		long maxPixels = (long)maxDimension * maxDimension;
		if (!TryDecodeInternal(data, maxDimension, maxFrames: 1, maxTotalPixels: maxPixels, firstFrameOnly: true, out DecodedGif decoded, out _)) {
			return false;
		}

		width = decoded.Width;
		height = decoded.Height;
		rgba32BottomUp = decoded.Frames[0];
		return true;
	}

	private static bool TryDecodeInternal(
		byte[] data,
		int maxDimension,
		int maxFrames,
		long maxTotalPixels,
		bool firstFrameOnly,
		out DecodedGif result,
		out string error
	) {
		result = null;
		if (!TryParseHeaderAndGct(data, maxDimension, maxTotalPixels, out GifHeaderInfo header, out error)) {
			return false;
		}

		int pos = header.DataStart;
		DecodeState state = new() {
			Canvas = new byte[header.Width * header.Height * 4],
			Frames = new List<byte[]>(),
			Delays = new List<float>(),
			LoopCount = -1,
			FrameDelay = DefaultFrameDelaySeconds
		};

		while (pos < data.Length) {
			byte introducer = data[pos++];
			if (introducer == 0x3B) break;

			if (!TryDecodeBlock(data, introducer, ref pos, header, maxFrames, maxTotalPixels, firstFrameOnly, ref state, out bool stopEarly, out error)) {
				return false;
			}
			if (stopEarly) break;
		}

		if (state.Frames.Count == 0) {
			error = "GIF contains no image frames.";
			return false;
		}

		result = new DecodedGif(header.Width, header.Height, state.Frames.ToArray(), state.Delays.ToArray(), state.LoopCount);
		return true;
	}

	private static bool TryDecodeBlock(
		byte[] data,
		byte introducer,
		ref int pos,
		GifHeaderInfo header,
		int maxFrames,
		long maxTotalPixels,
		bool firstFrameOnly,
		ref DecodeState state,
		out bool stopEarly,
		out string error
	) {
		stopEarly = false;
		if (introducer == 0x21) {
			return TryDecodeExtension(data, ref pos, ref state, out error);
		}
		if (introducer == 0x2C) {
			return TryDecodeFrame(data, ref pos, header, maxFrames, maxTotalPixels, firstFrameOnly, ref state, out stopEarly, out error);
		}
		error = "Malformed GIF block stream.";
		return false;
	}

	private static bool TryDecodeExtension(byte[] data, ref int pos, ref DecodeState state, out string error) {
		error = null;
		if (pos >= data.Length) {
			error = "Truncated GIF extension.";
			return false;
		}
		byte label = data[pos++];

		if (label == 0xF9) {
			if (pos + 6 > data.Length || data[pos] != 4 || data[pos + 5] != 0) {
				error = "Malformed GIF graphic control extension.";
				return false;
			}
			byte gcePacked = data[pos + 1];
			state.Disposal = (gcePacked >> 2) & 0x07;
			state.HasTransparent = (gcePacked & 0x01) != 0;
			state.FrameDelay = NormalizeDelaySeconds(data[pos + 2] | (data[pos + 3] << 8));
			state.TransparentIndex = data[pos + 4];
			pos += 6;
			return true;
		}

		if (label == 0xFF) {
			if (TryParseNetscapeLoopCount(data, pos, out int parsedLoop)) {
				state.LoopCount = parsedLoop;
			}
			if (!SkipSubBlocks(data, ref pos)) {
				error = "Truncated GIF application extension.";
				return false;
			}
			return true;
		}

		if (!SkipSubBlocks(data, ref pos)) {
			error = "Truncated GIF extension block.";
			return false;
		}
		return true;
	}

	private static bool TryDecodeFrame(
		byte[] data,
		ref int pos,
		GifHeaderInfo header,
		int maxFrames,
		long maxTotalPixels,
		bool firstFrameOnly,
		ref DecodeState state,
		out bool stopEarly,
		out string error
	) {
		stopEarly = false;
		if (!TryParseFrameDescriptor(data, ref pos, header, out FrameDescriptor desc, out error)) {
			return false;
		}
		if (!firstFrameOnly && !CheckFrameBudget(state.Frames.Count + 1, maxFrames, header.FramePixels, maxTotalPixels, out error)) {
			return false;
		}

		int paletteOffset = desc.HasLct ? desc.LctOffset : header.GctOffset;
		int paletteEntries = desc.HasLct ? desc.LctEntries : header.GctEntries;
		if (paletteEntries <= 0) {
			error = "GIF frame has no colour table.";
			return false;
		}
		if (!TryDecompressFramePixels(data, ref pos, desc.Width * desc.Height, ref state.IndexScratch, out error)) {
			return false;
		}

		CompositeAndCommitFrame(data, header, desc, paletteOffset, paletteEntries, firstFrameOnly, ref state);
		if (firstFrameOnly) {
			stopEarly = true;
			return true;
		}

		ApplyFrameDisposal(header, desc, ref state);
		state.ResetGce();
		return true;
	}

	private static bool CheckFrameBudget(int nextFrameNumber, int maxFrames, long framePixels, long maxTotalPixels, out string error) {
		error = null;
		if (nextFrameNumber > maxFrames) {
			error = $"GIF has too many frames (max {maxFrames}).";
			return false;
		}
		if ((long)nextFrameNumber * framePixels > maxTotalPixels) {
			error = "GIF exceeds decoded memory budget.";
			return false;
		}
		return true;
	}

	private static void CompositeAndCommitFrame(
		byte[] data,
		GifHeaderInfo header,
		FrameDescriptor desc,
		int paletteOffset,
		int paletteEntries,
		bool firstFrameOnly,
		ref DecodeState state
	) {
		int canvasByteCount = state.Canvas.Length;
		if (!firstFrameOnly && state.Disposal == 3) {
			state.PrevCanvas ??= new byte[canvasByteCount];
			Buffer.BlockCopy(state.Canvas, 0, state.PrevCanvas, 0, canvasByteCount);
		}

		BlitFrameToBottomUpCanvas(
			state.Canvas,
			header.Width,
			header.Height,
			state.IndexScratch,
			desc.Left,
			desc.Top,
			desc.Width,
			desc.Height,
			desc.Interlaced,
			data,
			paletteOffset,
			paletteEntries,
			state.HasTransparent,
			state.TransparentIndex
		);

		byte[] frameCopy = new byte[canvasByteCount];
		Buffer.BlockCopy(state.Canvas, 0, frameCopy, 0, canvasByteCount);
		state.Frames.Add(frameCopy);
		state.Delays.Add(state.FrameDelay);
	}

	private static void ApplyFrameDisposal(GifHeaderInfo header, FrameDescriptor desc, ref DecodeState state) {
		if (state.Disposal == 2) {
			ClearRectBottomUp(state.Canvas, header.Width, header.Height, desc.Left, desc.Top, desc.Width, desc.Height);
		} else if (state.Disposal == 3 && state.PrevCanvas != null) {
			Buffer.BlockCopy(state.PrevCanvas, 0, state.Canvas, 0, state.Canvas.Length);
		}
	}

	private static float NormalizeDelaySeconds(int delayCentiseconds) {
		float seconds = delayCentiseconds * 0.01f;
		return seconds < MinValidDelaySeconds ? DefaultFrameDelaySeconds : seconds;
	}

	private static bool SkipSubBlocks(byte[] data, ref int pos) {
		while (true) {
			if (pos >= data.Length) return false;
			int blockLen = data[pos++];
			if (blockLen == 0) return true;
			if (pos + blockLen > data.Length) return false;
			pos += blockLen;
		}
	}

	private static bool IsNetscapeLoopAppExtension(byte[] data, int pos) {
		if (pos + 12 > data.Length || data[pos] != 11) return false;
		int idStart = pos + 1;
		return MatchesAscii(data, idStart, "NETSCAPE2.0")
			|| MatchesAscii(data, idStart, "ANIMEXTS1.0");
	}

	private static bool TryParseNetscapeLoopCount(byte[] data, int pos, out int loopCount) {
		loopCount = -1;
		if (!IsNetscapeLoopAppExtension(data, pos)) return false;

		int cursor = pos + 12; // Skip 1-byte length (11) + 11-byte identifier
		while (cursor < data.Length) {
			int subLen = data[cursor++];
			if (subLen == 0) break;
			if (cursor + subLen > data.Length) return false;
			if (subLen >= 3 && data[cursor] == 0x01) {
				loopCount = data[cursor + 1] | (data[cursor + 2] << 8);
				return true;
			}
			cursor += subLen;
		}
		return false;
	}

	private static bool MatchesAscii(byte[] data, int offset, string text) {
		if (offset + text.Length > data.Length) return false;
		for (int i = 0; i < text.Length; i++) {
			if (data[offset + i] != (byte)text[i]) return false;
		}
		return true;
	}

	private static void BlitFrameToBottomUpCanvas(
		byte[] canvas,
		int canvasW,
		int canvasH,
		byte[] indices,
		int left,
		int top,
		int fw,
		int fh,
		bool interlaced,
		byte[] paletteSource,
		int paletteOffset,
		int paletteEntries,
		bool hasTransparent,
		int transparentIndex
	) {
		if (!interlaced) {
			for (int py = 0; py < fh; py++) {
				int dstY = canvasH - 1 - (top + py);
				int dstRow = (dstY * canvasW + left) * 4;
				int srcRow = py * fw;
				BlitRow(canvas, dstRow, indices, srcRow, fw, paletteSource, paletteOffset, paletteEntries, hasTransparent, transparentIndex);
			}
			return;
		}

		int srcY = 0;
		for (int pass = 0; pass < 4; pass++) {
			int step = InterlaceSteps[pass];
			for (int py = InterlaceStarts[pass]; py < fh && srcY < fh; py += step, srcY++) {
				int dstY = canvasH - 1 - (top + py);
				int dstRow = (dstY * canvasW + left) * 4;
				int srcRow = srcY * fw;
				BlitRow(canvas, dstRow, indices, srcRow, fw, paletteSource, paletteOffset, paletteEntries, hasTransparent, transparentIndex);
			}
		}
	}

	private static void BlitRow(
		byte[] canvas,
		int dstRow,
		byte[] indices,
		int srcRow,
		int fw,
		byte[] paletteSource,
		int paletteOffset,
		int paletteEntries,
		bool hasTransparent,
		int transparentIndex
	) {
		for (int px = 0; px < fw; px++) {
			int idx = indices[srcRow + px];
			if (hasTransparent && idx == transparentIndex) continue;
			if (idx >= paletteEntries) continue;

			int pal = paletteOffset + idx * 3;
			int dst = dstRow + px * 4;
			canvas[dst] = paletteSource[pal];
			canvas[dst + 1] = paletteSource[pal + 1];
			canvas[dst + 2] = paletteSource[pal + 2];
			canvas[dst + 3] = 255;
		}
	}

	private static void ClearRectBottomUp(byte[] canvas, int canvasW, int canvasH, int left, int top, int fw, int fh) {
		int clearLen = fw * 4;
		for (int py = 0; py < fh; py++) {
			int dstY = canvasH - 1 - (top + py);
			int dstRow = (dstY * canvasW + left) * 4;
			Array.Clear(canvas, dstRow, clearLen);
		}
	}

	/// <summary>LSB-first variable-width code reader over GIF LZW sub-blocks.</summary>
	private struct LzwBitReader {
		private readonly byte[] _data;
		private readonly int _end;
		private int _blockPos;
		private int _blockRemaining;
		private int _bitBuffer;
		private int _bitCount;

		public LzwBitReader(byte[] data, int start, int end) {
			_data = data;
			_end = end;
			_blockPos = start;
			_blockRemaining = 0;
			_bitBuffer = 0;
			_bitCount = 0;
		}

		/// <summary>Returns 1 on success, 0 on clean end-of-sub-blocks, -1 on truncated/corrupt sub-block.</summary>
		public int ReadCode(int codeSize, int codeMask, out int code) {
			code = 0;
			while (_bitCount < codeSize) {
				int status = EnsureBlockByte();
				if (status <= 0) return status;
				_bitBuffer |= _data[_blockPos++] << _bitCount;
				_bitCount += 8;
				_blockRemaining--;
			}

			code = _bitBuffer & codeMask;
			_bitBuffer >>= codeSize;
			_bitCount -= codeSize;
			return 1;
		}

		private int EnsureBlockByte() {
			if (_blockRemaining > 0) return 1;
			if (_blockPos >= _end) return 0;
			_blockRemaining = _data[_blockPos++];
			if (_blockRemaining == 0) return 0;
			return _blockPos + _blockRemaining > _end ? -1 : 1;
		}
	}

	/// <summary>LZW dictionary tables and active code width state for a single GIF frame.</summary>
	private struct LzwState {
		public readonly int MinCodeSize;
		public readonly int ClearCode;
		public readonly int EoiCode;
		public readonly short[] Prefix;
		public readonly byte[] Suffix;
		public readonly byte[] Stack;
		public int CodeSize;
		public int CodeMask;
		public int NextCode;
		public int PrevCode;
		public byte FirstChar;

		public LzwState(int minCodeSize) {
			MinCodeSize = minCodeSize;
			ClearCode = 1 << minCodeSize;
			EoiCode = ClearCode + 1;
			Prefix = new short[MaxLzwTableSize];
			Suffix = new byte[MaxLzwTableSize];
			Stack = new byte[MaxLzwTableSize + 1];
			for (int i = 0; i < ClearCode; i++) {
				Prefix[i] = -1;
				Suffix[i] = (byte)i;
			}
			CodeSize = minCodeSize + 1;
			CodeMask = (1 << CodeSize) - 1;
			NextCode = EoiCode + 1;
			PrevCode = -1;
			FirstChar = 0;
		}

		/// <summary>Resets the LZW string table back to its initial code width after a clear code.</summary>
		public void Reset() {
			CodeSize = MinCodeSize + 1;
			CodeMask = (1 << CodeSize) - 1;
			NextCode = EoiCode + 1;
			PrevCode = -1;
		}

		/// <summary>Expands an LZW code onto <paramref name="output"/> and registers the next dictionary entry.</summary>
		public bool TryExpandAndAppend(int inCode, byte[] output, int expectedPixels, ref int outPos) {
			if (PrevCode == -1) {
				if (inCode >= ClearCode) return false;
				output[outPos++] = (byte)inCode;
				PrevCode = inCode;
				FirstChar = (byte)inCode;
				return true;
			}

			if (!TryWalkChain(inCode, out int stackTop)) return false;
			RegisterNewCode(inCode);

			while (stackTop > 0 && outPos < expectedPixels) {
				output[outPos++] = Stack[--stackTop];
			}
			return true;
		}

		private bool TryWalkChain(int inCode, out int stackTop) {
			stackTop = 0;
			int code = inCode;
			if (code >= NextCode) {
				if (code > NextCode) return false;
				Stack[stackTop++] = FirstChar;
				code = PrevCode;
			}

			while (code >= ClearCode) {
				if (code >= MaxLzwTableSize || stackTop >= MaxLzwTableSize) return false;
				Stack[stackTop++] = Suffix[code];
				code = Prefix[code];
				if (code < 0) return false;
			}

			FirstChar = Suffix[code];
			Stack[stackTop++] = FirstChar;
			return true;
		}

		private void RegisterNewCode(int inCode) {
			if (NextCode < MaxLzwTableSize) {
				Prefix[NextCode] = (short)PrevCode;
				Suffix[NextCode] = FirstChar;
				NextCode++;
				if (NextCode == (1 << CodeSize) && CodeSize < 12) {
					CodeSize++;
					CodeMask = (1 << CodeSize) - 1;
				}
			}
			PrevCode = inCode;
		}
	}

	private static bool TryDecompressLzw(
		byte[] data,
		int subBlocksStart,
		int subBlocksEnd,
		int minCodeSize,
		byte[] output,
		int expectedPixels
	) {
		LzwState lzw = new(minCodeSize);
		LzwBitReader reader = new(data, subBlocksStart, subBlocksEnd);
		int outPos = 0;

		while (outPos < expectedPixels) {
			int status = reader.ReadCode(lzw.CodeSize, lzw.CodeMask, out int code);
			if (status < 0) return false;
			if (status == 0 || code == lzw.EoiCode) break;

			if (code == lzw.ClearCode) {
				lzw.Reset();
				continue;
			}

			if (!lzw.TryExpandAndAppend(code, output, expectedPixels, ref outPos)) {
				return false;
			}
		}

		if (outPos < expectedPixels) {
			Array.Clear(output, outPos, expectedPixels - outPos);
		}
		return outPos > 0;
	}
}
