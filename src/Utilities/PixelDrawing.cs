// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;
using KitPixelDrawing = Stationeers.UiKit.PixelDrawing;

namespace Signage.Utilities;

/// <summary>
/// Public facade forwarding CPU-side RGBA32 pixel buffer drawing primitives to
/// <see cref="Stationeers.UiKit.PixelDrawing"/>.
/// </summary>
public static class PixelDrawing {
	/// <summary>
	/// Fills the entire pixel buffer with <paramref name="color"/>, preserving its alpha channel.
	/// </summary>
	public static void Fill(Color32[] pixels, Color color) =>
		KitPixelDrawing.Fill(pixels, color);

	/// <summary>
	/// Fills a clamped axis-aligned rectangle with an opaque colour.
	/// </summary>
	public static void FillRect(Color32[] pixels, int width, int height, int x, int y, int rectWidth, int rectHeight, Color color) =>
		KitPixelDrawing.FillRect(pixels, width, height, x, y, rectWidth, rectHeight, color);

	/// <summary>
	/// Draws an evenly spaced 1-pixel background grid aligned to (<paramref name="originX"/>, <paramref name="originY"/>).
	/// </summary>
	public static void DrawGrid(Color32[] pixels, int width, int height, int originX, int originY, int step, Color color) =>
		KitPixelDrawing.DrawGrid(pixels, width, height, originX, originY, step, color);

	/// <summary>
	/// Draws an anti-aliased filled circle onto the pixel buffer.
	/// </summary>
	public static void DrawDisc(Color32[] pixels, int width, int height, float centerX, float centerY, float radius, Color color) =>
		KitPixelDrawing.DrawDisc(pixels, width, height, centerX, centerY, radius, color);

	/// <summary>
	/// Punches an anti-aliased transparent circular hole into the pixel buffer so the
	/// underlying UI surface shows through seamlessly.
	/// </summary>
	public static void EraseDisc(Color32[] pixels, int width, int height, float centerX, float centerY, float radius) =>
		KitPixelDrawing.EraseDisc(pixels, width, height, centerX, centerY, radius);

	/// <summary>
	/// Draws an anti-aliased round-capped line segment between <paramref name="start"/> and <paramref name="end"/>.
	/// </summary>
	public static void DrawThickLine(Color32[] pixels, int width, int height, Vector2 start, Vector2 end, float radius, Color color) =>
		KitPixelDrawing.DrawThickLine(pixels, width, height, start, end, radius, color);

	/// <summary>
	/// Alpha-blends <paramref name="color"/> onto a single pixel in <paramref name="pixels"/>.
	/// Preserves transparency via Porter-Duff source-over when the destination pixel is not opaque.
	/// </summary>
	public static void BlendPixel(Color32[] pixels, int index, Color color, float alpha) =>
		KitPixelDrawing.BlendPixel(pixels, index, color, alpha);

	/// <summary>
	/// Rotates a square bottom-up RGBA32 pixel buffer 90 degrees clockwise.
	/// </summary>
	public static Color32[] RotateSquare90CW(Color32[] source, int size) =>
		KitPixelDrawing.RotateSquare90CW(source, size);
}
