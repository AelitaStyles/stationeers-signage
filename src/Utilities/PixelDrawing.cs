// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using UnityEngine;

namespace Signage.Utilities;

/// <summary>
/// Shared CPU-side RGBA32 pixel buffer drawing primitives used by sign compositing and map renderers.
/// </summary>
public static class PixelDrawing {
	/// <summary>
	/// Fills the entire pixel buffer with <paramref name="color"/>, preserving its alpha channel.
	/// </summary>
	public static void Fill(Color32[] pixels, Color color) {
		Color32 fill = color;
		for (int i = 0; i < pixels.Length; i++) {
			pixels[i] = fill;
		}
	}

	/// <summary>
	/// Fills a clamped axis-aligned rectangle with an opaque colour.
	/// </summary>
	public static void FillRect(Color32[] pixels, int width, int height, int x, int y, int rectWidth, int rectHeight, Color color) {
		Color32 fill = color;
		fill.a = 255;
		int x0 = Mathf.Clamp(x, 0, width);
		int x1 = Mathf.Clamp(x + rectWidth, 0, width);
		int y0 = Mathf.Clamp(y, 0, height);
		int y1 = Mathf.Clamp(y + rectHeight, 0, height);
		for (int py = y0; py < y1; py++) {
			int row = py * width;
			for (int px = x0; px < x1; px++) {
				pixels[row + px] = fill;
			}
		}
	}

	/// <summary>
	/// Draws an evenly spaced 1-pixel background grid aligned to (<paramref name="originX"/>, <paramref name="originY"/>).
	/// </summary>
	public static void DrawGrid(Color32[] pixels, int width, int height, int originX, int originY, int step, Color color) {
		if (step <= 0) return;
		Color32 line = color;
		int startX = ((originX % step) + step) % step;
		int startY = ((originY % step) + step) % step;
		for (int gx = startX; gx < width; gx += step) {
			for (int y = 0; y < height; y++) {
				pixels[y * width + gx] = line;
			}
		}
		for (int gy = startY; gy < height; gy += step) {
			int row = gy * width;
			for (int x = 0; x < width; x++) {
				pixels[row + x] = line;
			}
		}
	}

	/// <summary>
	/// Draws an anti-aliased filled circle onto the pixel buffer.
	/// </summary>
	public static void DrawDisc(Color32[] pixels, int width, int height, float centerX, float centerY, float radius, Color color) {
		int x0 = Mathf.Max(0, Mathf.FloorToInt(centerX - radius - 2f));
		int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(centerX + radius + 2f));
		int y0 = Mathf.Max(0, Mathf.FloorToInt(centerY - radius - 2f));
		int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(centerY + radius + 2f));

		for (int py = y0; py <= y1; py++) {
			float dy = (py + 0.5f) - centerY;
			int row = py * width;
			for (int px = x0; px <= x1; px++) {
				float dx = (px + 0.5f) - centerX;
				float cov = Mathf.Clamp01(radius + 0.75f - Mathf.Sqrt(dx * dx + dy * dy));
				if (cov > 0.005f) {
					BlendPixel(pixels, row + px, color, cov);
				}
			}
		}
	}

	/// <summary>
	/// Punches an anti-aliased transparent circular hole into the pixel buffer so the
	/// underlying UI surface shows through seamlessly.
	/// </summary>
	public static void EraseDisc(Color32[] pixels, int width, int height, float centerX, float centerY, float radius) {
		int x0 = Mathf.Max(0, Mathf.FloorToInt(centerX - radius - 2f));
		int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(centerX + radius + 2f));
		int y0 = Mathf.Max(0, Mathf.FloorToInt(centerY - radius - 2f));
		int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(centerY + radius + 2f));

		for (int py = y0; py <= y1; py++) {
			float dy = (py + 0.5f) - centerY;
			int row = py * width;
			for (int px = x0; px <= x1; px++) {
				float dx = (px + 0.5f) - centerX;
				float cov = Mathf.Clamp01(radius + 0.75f - Mathf.Sqrt(dx * dx + dy * dy));
				if (cov > 0.005f) {
					int idx = row + px;
					Color32 bg = pixels[idx];
					byte newA = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.a * (1f - cov)), 0, 255);
					pixels[idx] = newA == 0 ? new Color32(0, 0, 0, 0) : new Color32(bg.r, bg.g, bg.b, newA);
				}
			}
		}
	}

	/// <summary>
	/// Draws an anti-aliased round-capped line segment between <paramref name="start"/> and <paramref name="end"/>.
	/// </summary>
	public static void DrawThickLine(Color32[] pixels, int width, int height, Vector2 start, Vector2 end, float radius, Color color) {
		int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.x, end.x) - radius - 2f));
		int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(Mathf.Max(start.x, end.x) + radius + 2f));
		int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(start.y, end.y) - radius - 2f));
		int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(start.y, end.y) + radius + 2f));

		Vector2 ab = end - start;
		float abLenSq = Mathf.Max(0.0001f, ab.sqrMagnitude);

		for (int py = y0; py <= y1; py++) {
			int row = py * width;
			for (int px = x0; px <= x1; px++) {
				Vector2 point = new(px + 0.5f, py + 0.5f);
				float t = Mathf.Clamp01(Vector2.Dot(point - start, ab) / abLenSq);
				float dist = Vector2.Distance(point, start + ab * t);
				float cov = Mathf.Clamp01(radius + 0.75f - dist);
				if (cov > 0.01f) {
					BlendPixel(pixels, row + px, color, cov);
				}
			}
		}
	}

	/// <summary>
	/// Alpha-blends <paramref name="color"/> onto a single pixel in <paramref name="pixels"/>.
	/// Preserves transparency via Porter-Duff source-over when the destination pixel is not opaque.
	/// </summary>
	public static void BlendPixel(Color32[] pixels, int index, Color color, float alpha) {
		float srcA = Mathf.Clamp01(alpha * color.a);
		if (srcA <= 0.001f) return;

		Color32 bg = pixels[index];
		if (bg.a == 255) {
			byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.r * (1f - srcA) + color.r * 255f * srcA), 0, 255);
			byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.g * (1f - srcA) + color.g * 255f * srcA), 0, 255);
			byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.b * (1f - srcA) + color.b * 255f * srcA), 0, 255);
			pixels[index] = new Color32(r, g, b, 255);
			return;
		}

		float dstA = bg.a / 255f;
		float outA = srcA + dstA * (1f - srcA);
		if (outA <= 0.001f) {
			pixels[index] = new Color32(0, 0, 0, 0);
			return;
		}
		float invOutA = 1f / outA;
		byte or = (byte)Mathf.Clamp(Mathf.RoundToInt((color.r * 255f * srcA + bg.r * dstA * (1f - srcA)) * invOutA), 0, 255);
		byte og = (byte)Mathf.Clamp(Mathf.RoundToInt((color.g * 255f * srcA + bg.g * dstA * (1f - srcA)) * invOutA), 0, 255);
		byte ob = (byte)Mathf.Clamp(Mathf.RoundToInt((color.b * 255f * srcA + bg.b * dstA * (1f - srcA)) * invOutA), 0, 255);
		byte oa = (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255);
		pixels[index] = new Color32(or, og, ob, oa);
	}

	/// <summary>
	/// Rotates a square bottom-up RGBA32 pixel buffer 90 degrees clockwise.
	/// </summary>
	public static Color32[] RotateSquare90CW(Color32[] source, int size) {
		Color32[] dst = new Color32[source.Length];
		for (int dy = 0; dy < size; dy++) {
			int sx = size - 1 - dy;
			int dstRow = dy * size;
			for (int dx = 0; dx < size; dx++) {
				dst[dstRow + dx] = source[dx * size + sx];
			}
		}
		return dst;
	}
}
