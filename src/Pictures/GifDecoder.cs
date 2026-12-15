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

	public DecodedGif(int width, int height, byte[][] frames, float[] frameDelaysSeconds, int loopCount) {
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

		int pos = 13;
		byte lsdPacked = data[10];
		bool hasGct = (lsdPacked & 0x80) != 0;
		int gctBytes = hasGct ? (1 << ((lsdPacked & 0x07) + 1)) * 3 : 0;
		if (pos + gctBytes > data.Length) {
			error = "Truncated GIF colour table.";
			return false;
		}

		using MemoryStream output = new(Math.Min(data.Length, 256 * 1024));
		// Copy 6-byte header + 7-byte Logical Screen Descriptor + Global Colour Table
		output.Write(data, 0, 13 + gctBytes);
		pos += gctBytes;

		int frameCount = 0;
		byte[] indexScratch = null;
		bool hasPendingGce = false;
		int pendingGceStart = 0;
		int pendingGceLength = 0;

		while (pos < data.Length) {
			byte introducer = data[pos++];
			if (introducer == 0x3B) {
				break;
			}

			if (introducer == 0x21) {
				if (pos >= data.Length) {
					error = "Truncated GIF extension.";
					return false;
				}
				byte label = data[pos++];
				int extStart = pos - 2;

				if (label == 0xF9) {
					// Graphic Control Extension: must be a 4-byte sub-block followed by 0x00
					if (pos + 6 > data.Length || data[pos] != 4 || data[pos + 5] != 0) {
						error = "Malformed GIF graphic control extension.";
						return false;
					}
					pos += 6;
					hasPendingGce = true;
					pendingGceStart = extStart;
					pendingGceLength = pos - extStart;
				} else if (label == 0xFF) {
					// Application Extension: keep only NETSCAPE2.0 / ANIMEXTS1.0 loop blocks
					bool isLoopExt = IsNetscapeLoopAppExtension(data, pos);
					if (!SkipSubBlocks(data, ref pos)) {
						error = "Truncated GIF application extension.";
						return false;
					}
					if (isLoopExt) {
						output.Write(data, extStart, pos - extStart);
					}
				} else {
					// Strip comments (0xFE), plain text (0x01), and unknown extensions
					if (!SkipSubBlocks(data, ref pos)) {
						error = "Truncated GIF extension block.";
						return false;
					}
				}
				continue;
			}

			if (introducer == 0x2C) {
				int imgStart = pos - 1;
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

				if (fw <= 0 || fh <= 0 || left + fw > width || top + fh > height) {
					error = "GIF frame bounds exceed logical screen.";
					return false;
				}

				frameCount++;
				if (frameCount > maxFrames) {
					error = $"GIF has too many frames (max {maxFrames}).";
					return false;
				}
				if ((long)frameCount * framePixels > maxTotalPixels) {
					error = "GIF exceeds decoded memory budget.";
					return false;
				}

				bool hasLct = (imgPacked & 0x80) != 0;
				int lctBytes = hasLct ? (1 << ((imgPacked & 0x07) + 1)) * 3 : 0;
				if (pos + lctBytes + 1 > data.Length) {
					error = "Truncated GIF local colour table.";
					return false;
				}
				pos += lctBytes;

				if (!hasGct && !hasLct) {
					error = "GIF frame has no colour table.";
					return false;
				}

				int lzwMinCodeSize = data[pos++];
				if (lzwMinCodeSize < 2 || lzwMinCodeSize > 8) {
					error = "Invalid GIF LZW code size.";
					return false;
				}

				int pixelCount = fw * fh;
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

				if (hasPendingGce) {
					output.Write(data, pendingGceStart, pendingGceLength);
					hasPendingGce = false;
				}
				output.Write(data, imgStart, pos - imgStart);
				continue;
			}

			error = "Malformed GIF block stream.";
			return false;
		}

		if (frameCount == 0) {
			error = "GIF contains no image frames.";
			return false;
		}

		output.WriteByte(0x3B);
		sanitized = output.ToArray();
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
			error = "GIF exceeds decoded memory budget.";
			return false;
		}

		int pos = 13;
		byte lsdPacked = data[10];
		bool hasGct = (lsdPacked & 0x80) != 0;
		int gctEntries = hasGct ? 1 << ((lsdPacked & 0x07) + 1) : 0;
		int gctOffset = pos;
		int gctBytes = gctEntries * 3;
		if (pos + gctBytes > data.Length) {
			error = "Truncated GIF colour table.";
			return false;
		}
		pos += gctBytes;

		int canvasByteCount = width * height * 4;
		byte[] canvas = new byte[canvasByteCount];
		byte[] prevCanvas = null;
		byte[] indexScratch = null;

		List<byte[]> frames = new();
		List<float> delays = new();

		// Default: -1 means no NETSCAPE2.0 / ANIMEXTS1.0 extension was present (play once per GIF89a spec)
		int loopCount = -1;

		// Per-frame Graphic Control Extension state
		int disposal = 0;
		bool hasTransparent = false;
		int transparentIndex = 0;
		float frameDelay = DefaultFrameDelaySeconds;

		while (pos < data.Length) {
			byte introducer = data[pos++];
			if (introducer == 0x3B) {
				break;
			}

			if (introducer == 0x21) {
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
					disposal = (gcePacked >> 2) & 0x07;
					hasTransparent = (gcePacked & 0x01) != 0;
					int delayCs = data[pos + 2] | (data[pos + 3] << 8);
					transparentIndex = data[pos + 4];
					frameDelay = NormalizeDelaySeconds(delayCs);
					pos += 6;
				} else if (label == 0xFF) {
					if (TryParseNetscapeLoopCount(data, pos, out int parsedLoop)) {
						loopCount = parsedLoop;
					}
					if (!SkipSubBlocks(data, ref pos)) {
						error = "Truncated GIF application extension.";
						return false;
					}
				} else {
					if (!SkipSubBlocks(data, ref pos)) {
						error = "Truncated GIF extension block.";
						return false;
					}
				}
				continue;
			}

			if (introducer == 0x2C) {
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

				if (fw <= 0 || fh <= 0 || left + fw > width || top + fh > height) {
					error = "GIF frame bounds exceed logical screen.";
					return false;
				}

				int nextFrameNumber = frames.Count + 1;
				if (!firstFrameOnly) {
					if (nextFrameNumber > maxFrames) {
						error = $"GIF has too many frames (max {maxFrames}).";
						return false;
					}
					if ((long)nextFrameNumber * framePixels > maxTotalPixels) {
						error = "GIF exceeds decoded memory budget.";
						return false;
					}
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

				int paletteOffset = hasLct ? lctOffset : gctOffset;
				int paletteEntries = hasLct ? lctEntries : gctEntries;
				if (paletteEntries <= 0) {
					error = "GIF frame has no colour table.";
					return false;
				}

				int lzwMinCodeSize = data[pos++];
				if (lzwMinCodeSize < 2 || lzwMinCodeSize > 8) {
					error = "Invalid GIF LZW code size.";
					return false;
				}

				int pixelCount = fw * fh;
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

				if (!firstFrameOnly && disposal == 3) {
					prevCanvas ??= new byte[canvasByteCount];
					Buffer.BlockCopy(canvas, 0, prevCanvas, 0, canvasByteCount);
				}

				BlitFrameToBottomUpCanvas(
					canvas,
					width,
					height,
					indexScratch,
					left,
					top,
					fw,
					fh,
					interlaced,
					data,
					paletteOffset,
					paletteEntries,
					hasTransparent,
					transparentIndex
				);

				byte[] frameCopy = new byte[canvasByteCount];
				Buffer.BlockCopy(canvas, 0, frameCopy, 0, canvasByteCount);
				frames.Add(frameCopy);
				delays.Add(frameDelay);

				if (firstFrameOnly) {
					result = new DecodedGif(width, height, frames.ToArray(), delays.ToArray(), loopCount);
					return true;
				}

				if (disposal == 2) {
					ClearRectBottomUp(canvas, width, height, left, top, fw, fh);
				} else if (disposal == 3 && prevCanvas != null) {
					Buffer.BlockCopy(prevCanvas, 0, canvas, 0, canvasByteCount);
				}

				// Reset GCE state for next frame
				disposal = 0;
				hasTransparent = false;
				transparentIndex = 0;
				frameDelay = DefaultFrameDelaySeconds;
				continue;
			}

			error = "Malformed GIF block stream.";
			return false;
		}

		if (frames.Count == 0) {
			error = "GIF contains no image frames.";
			return false;
		}

		result = new DecodedGif(width, height, frames.ToArray(), delays.ToArray(), loopCount);
		return true;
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

	private static bool TryDecompressLzw(
		byte[] data,
		int subBlocksStart,
		int subBlocksEnd,
		int minCodeSize,
		byte[] output,
		int expectedPixels
	) {
		int clearCode = 1 << minCodeSize;
		int eoiCode = clearCode + 1;
		int codeSize = minCodeSize + 1;
		int codeMask = (1 << codeSize) - 1;
		int nextCode = eoiCode + 1;

		short[] prefix = new short[MaxLzwTableSize];
		byte[] suffix = new byte[MaxLzwTableSize];
		byte[] stack = new byte[MaxLzwTableSize + 1];

		for (int i = 0; i < clearCode; i++) {
			prefix[i] = -1;
			suffix[i] = (byte)i;
		}

		int outPos = 0;
		int prevCode = -1;
		byte firstChar = 0;

		int blockPos = subBlocksStart;
		int blockRemaining = 0;
		int bitBuffer = 0;
		int bitCount = 0;

		while (outPos < expectedPixels) {
			while (bitCount < codeSize) {
				if (blockRemaining == 0) {
					if (blockPos >= subBlocksEnd) {
						// End of sub-blocks before filling expectedPixels
						if (outPos < expectedPixels) {
			Array.Clear(output, outPos, expectedPixels - outPos);
		}
		return outPos > 0;
					}
					blockRemaining = data[blockPos++];
					if (blockRemaining == 0) {
						if (outPos < expectedPixels) {
			Array.Clear(output, outPos, expectedPixels - outPos);
		}
		return outPos > 0;
					}
					if (blockPos + blockRemaining > subBlocksEnd) {
						return false;
					}
				}
				bitBuffer |= data[blockPos++] << bitCount;
				bitCount += 8;
				blockRemaining--;
			}

			int code = bitBuffer & codeMask;
			bitBuffer >>= codeSize;
			bitCount -= codeSize;

			if (code == clearCode) {
				codeSize = minCodeSize + 1;
				codeMask = (1 << codeSize) - 1;
				nextCode = eoiCode + 1;
				prevCode = -1;
				continue;
			}

			if (code == eoiCode) {
				break;
			}

			if (prevCode == -1) {
				if (code >= clearCode) return false;
				output[outPos++] = (byte)code;
				prevCode = code;
				firstChar = (byte)code;
				continue;
			}

			int inCode = code;
			int stackTop = 0;

			if (code >= nextCode) {
				if (code > nextCode) return false;
				stack[stackTop++] = firstChar;
				code = prevCode;
			}

			while (code >= clearCode) {
				if (code >= MaxLzwTableSize || stackTop >= MaxLzwTableSize) return false;
				stack[stackTop++] = suffix[code];
				code = prefix[code];
				if (code < 0) return false;
			}

			firstChar = suffix[code];
			stack[stackTop++] = firstChar;

			if (nextCode < MaxLzwTableSize) {
				prefix[nextCode] = (short)prevCode;
				suffix[nextCode] = firstChar;
				nextCode++;
				if (nextCode == (1 << codeSize) && codeSize < 12) {
					codeSize++;
					codeMask = (1 << codeSize) - 1;
				}
			}

			prevCode = inCode;

			while (stackTop > 0 && outPos < expectedPixels) {
				output[outPos++] = stack[--stackTop];
			}
		}

		if (outPos < expectedPixels) {
			Array.Clear(output, outPos, expectedPixels - outPos);
		}
		return outPos > 0;
	}
}
