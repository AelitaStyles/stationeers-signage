// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Signage.Config;
using Stationeers.ModKit;

namespace Signage.Pictures;

/// <summary>
/// Extracts and loads Signage's embedded official Google <c>libwebp</c> 1.6.0 Windows x64 DLLs
/// (<c>webp.dll</c> and <c>webpdemux.dll</c>) and decodes static and animated WebP images into
/// bottom-up RGBA32 buffers ready for Unity <see cref="UnityEngine.Texture2D"/> upload.
/// </summary>
public static class WebPDecoder {
	private const int WebPDemuxAbiVersion = 0x0107;
	private const string ResourcePrefix = "Signage.Native.win-x64.";
	private const string NativeFolderTag = "win-x64-1.6.0";
	private const float MinValidDelaySeconds = 0.02f;
	private const float DefaultFrameDelaySeconds = 0.10f;

	private static readonly string[] NativeDllLoadOrder = { "webp.dll", "webpdemux.dll" };
	private static readonly object LoadLock = new();
	private static volatile bool _loadAttempted;
	private static volatile bool _nativeLoaded;

	/// <summary>Unmanaged libwebp byte buffer descriptor passed to native P/Invoke calls.</summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct WebPData {
		public IntPtr Bytes;
		public UIntPtr Size;
	}

	/// <summary>Unmanaged libwebpdemux animation metadata struct returned by <c>WebPAnimDecoderGetInfo</c>.</summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct WebPAnimInfo {
		public uint CanvasWidth;
		public uint CanvasHeight;
		public uint LoopCount;
		public uint BgColor;
		public uint FrameCount;
		public uint Pad0;
		public uint Pad1;
		public uint Pad2;
		public uint Pad3;
	}

	[DllImport("webpdemux.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr WebPAnimDecoderNewInternal(ref WebPData webpData, IntPtr decOptions, int abiVersion);

	[DllImport("webpdemux.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int WebPAnimDecoderGetInfo(IntPtr dec, out WebPAnimInfo info);

	[DllImport("webpdemux.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int WebPAnimDecoderHasMoreFrames(IntPtr dec);

	[DllImport("webpdemux.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int WebPAnimDecoderGetNext(IntPtr dec, out IntPtr buf, out int timestamp);

	[DllImport("webpdemux.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern void WebPAnimDecoderDelete(IntPtr dec);

	/// <summary>
	/// Returns true when the native WebP decoder libraries are loaded and ready on this platform.
	/// </summary>
	public static bool IsAvailable => EnsureNativeLoaded();

	/// <summary>
	/// Decodes all frames of an animated (or static) WebP into a <see cref="DecodedGif"/> container
	/// with bottom-up RGBA32 buffers, frame delays, and loop count. Safe to call on background threads.
	/// </summary>
	public static bool TryDecodeAnimation(
		byte[] data,
		int maxDimension,
		int maxFrames,
		long maxTotalPixels,
		out DecodedGif result,
		out string error
	) => TryDecodeInternal(data, maxDimension, maxFrames, maxTotalPixels, firstFrameOnly: false, out result, out error);

	/// <summary>
	/// Decodes only the first frame of a static or animated WebP into a bottom-up RGBA32 buffer.
	/// Safe to call on background threads.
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

		if (!ValidateDecodePreconditions(data, out error)) return false;

		GCHandle pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
		IntPtr dec = IntPtr.Zero;
		try {
			if (!TryOpenDecoder(pinned, data.Length, maxDimension, maxTotalPixels, out dec, out WebPAnimInfo info, out error)) {
				return false;
			}

			return TryReadFrames(dec, info, maxFrames, maxTotalPixels, firstFrameOnly, out result, out error);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"WebP decode failed: {ex.Message}");
			error = "WebP decode failed.";
			return false;
		} finally {
			if (dec != IntPtr.Zero) WebPAnimDecoderDelete(dec);
			if (pinned.IsAllocated) pinned.Free();
		}
	}

	private static bool ValidateDecodePreconditions(byte[] data, out string error) {
		error = null;
		if (data == null || data.Length < 12 || !WebPContainer.HasWebPSignature(data)) {
			error = "Invalid WebP header.";
			return false;
		}
		if (!EnsureNativeLoaded()) {
			error = "WebP decoder unavailable on this platform.";
			return false;
		}
		return true;
	}

	private static bool TryOpenDecoder(
		GCHandle pinned,
		int dataLength,
		int maxDimension,
		long maxTotalPixels,
		out IntPtr dec,
		out WebPAnimInfo info,
		out string error
	) {
		info = default;
		error = null;
		WebPData webpData = new() {
			Bytes = pinned.AddrOfPinnedObject(),
			Size = (UIntPtr)dataLength
		};

		// Passing IntPtr.Zero for decOptions selects libwebpdemux default MODE_RGBA
		dec = WebPAnimDecoderNewInternal(ref webpData, IntPtr.Zero, WebPDemuxAbiVersion);
		if (dec == IntPtr.Zero) {
			error = "Could not decode WebP.";
			return false;
		}
		if (WebPAnimDecoderGetInfo(dec, out info) == 0) {
			error = "Could not read WebP metadata.";
			return false;
		}

		int width = (int)info.CanvasWidth;
		int height = (int)info.CanvasHeight;
		if (width <= 0 || height <= 0 || width > maxDimension || height > maxDimension) {
			error = $"WebP too large ({width}x{height}, max {maxDimension}px).";
			return false;
		}

		long framePixels = (long)width * height;
		if (framePixels <= 0 || framePixels > maxTotalPixels) {
			error = "WebP exceeds decoded memory budget.";
			return false;
		}
		return true;
	}

	private static bool TryReadFrames(
		IntPtr dec,
		WebPAnimInfo info,
		int maxFrames,
		long maxTotalPixels,
		bool firstFrameOnly,
		out DecodedGif result,
		out string error
	) {
		result = null;
		error = null;

		int width = (int)info.CanvasWidth;
		int height = (int)info.CanvasHeight;
		long framePixels = (long)width * height;
		List<byte[]> frames = new();
		List<float> delays = new();
		int prevTimestamp = 0;

		while (WebPAnimDecoderHasMoreFrames(dec) != 0) {
			if (!firstFrameOnly && !CheckFrameBudget(frames.Count + 1, maxFrames, framePixels, maxTotalPixels, out error)) {
				return false;
			}
			if (WebPAnimDecoderGetNext(dec, out IntPtr rgbaPtr, out int timestamp) == 0 || rgbaPtr == IntPtr.Zero) {
				error = "Corrupt WebP frame data.";
				return false;
			}

			frames.Add(FlipRgbaToBottomUp(rgbaPtr, width, height));
			delays.Add(ComputeDelaySeconds(timestamp - prevTimestamp));
			prevTimestamp = timestamp;
			if (firstFrameOnly) break;
		}

		if (frames.Count == 0) {
			error = "WebP contains no image frames.";
			return false;
		}

		result = new DecodedGif(width, height, frames.ToArray(), delays.ToArray(), MapLoopCount(info.LoopCount));
		return true;
	}

	private static bool CheckFrameBudget(int nextCount, int maxFrames, long framePixels, long maxTotalPixels, out string error) {
		error = null;
		if (nextCount > maxFrames) {
			error = $"WebP has too many frames (max {maxFrames}).";
			return false;
		}
		if ((long)nextCount * framePixels > maxTotalPixels) {
			error = "WebP exceeds decoded memory budget.";
			return false;
		}
		return true;
	}

	private static byte[] FlipRgbaToBottomUp(IntPtr rgbaPtr, int width, int height) {
		int stride = width * 4;
		byte[] bottomUp = new byte[stride * height];
		for (int y = 0; y < height; y++) {
			IntPtr srcRow = IntPtr.Add(rgbaPtr, y * stride);
			int dstOffset = (height - 1 - y) * stride;
			Marshal.Copy(srcRow, bottomUp, dstOffset, stride);
		}
		return bottomUp;
	}

	private static float ComputeDelaySeconds(int deltaMs) {
		float delaySec = deltaMs * 0.001f;
		return delaySec < MinValidDelaySeconds ? DefaultFrameDelaySeconds : delaySec;
	}

	private static int MapLoopCount(uint webpLoopCount) {
		// Map WebP loop_count (0 = infinite, 1 = play once, N = N total plays)
		// to DecodedGif convention (0 = infinite, -1 = play once, N > 0 = repeat N times after initial play)
		if (webpLoopCount == 0) return 0;
		if (webpLoopCount == 1) return -1;
		return (int)webpLoopCount - 1;
	}

	private static bool EnsureNativeLoaded() {
		if (_loadAttempted) return _nativeLoaded;
		lock (LoadLock) {
			if (_loadAttempted) return _nativeLoaded;
			_nativeLoaded = TryLoadNativeLibraries();
			_loadAttempted = true;
			return _nativeLoaded;
		}
	}

	private static bool TryLoadNativeLibraries() {
		string nativeDir = Path.Combine(SignageConfig.GetCacheDirectory(), "native", NativeFolderTag);
		return NativeDllLoader.TryLoadEmbedded(
			Assembly.GetExecutingAssembly(),
			ResourcePrefix,
			nativeDir,
			NativeDllLoadOrder,
			gzipCompressed: false,
			logWarning: static msg => SignagePlugin.Log?.LogWarning(msg)
		);
	}
}
