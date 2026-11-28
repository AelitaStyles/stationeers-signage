using Signage.Icons;
using Signage.Paint;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Composites sign faces (icons, arrows, text, line badges, and station nameplates) onto RGBA32
/// textures, plus optional photoluminescent emission masks.
/// </summary>
public static class SignTextureCompositor {
	/// <summary>
	/// Picks dark charcoal or off-white ink based on perceived background luminance unless overridden.
	/// </summary>
	public static Color GetForegroundColor(Color background, Color? overrideForeground = null) {
		if (overrideForeground.HasValue) {
			return overrideForeground.Value;
		}
		return TextureUtility.GetLuminance(background) > 0.52f
			? new Color(0.07f, 0.08f, 0.10f, 1f)
			: new Color(0.96f, 0.97f, 0.98f, 1f);
	}

	/// <summary>
	/// Composites a sign face into target using precomputed <see cref="SignFaceLayout"/> rects,
	/// and optionally writes the matching phosphor emission mask to emissionMaskTarget.
	/// </summary>
	public static void RenderFace(
		Texture2D target,
		SignFaceLayout layout,
		SignFaceState face,
		Color backgroundColor,
		Texture2D rasterizedTextMask = null,
		Color? overrideForeground = null,
		bool isPhotoluminescent = false,
		Texture2D emissionMaskTarget = null,
		Texture2D rasterizedBadgeMask = null,
		Texture2D rasterizedStationCircleMask = null,
		PhosphorColorId primaryPhosphor = PhosphorColorId.None,
		PhosphorColorId secondaryPhosphor = PhosphorColorId.None,
		bool rotate90CW = false
	) {
		if (target == null) return;

		int width = target.width;
		int height = target.height;
		Color fg = GetForegroundColor(backgroundColor, overrideForeground);

		Texture2D icon = layout.HasHero && !face.HasLineBadge && face.Icon != SignIconId.None
			? IconRegistry.GetIconTexture(face.Icon)
			: null;
		Texture2D arrow = layout.HasArrow && face.Arrow != ArrowDirection.None
			? IconRegistry.GetArrowTexture(face.Arrow)
			: null;
		Texture2D textMask = layout.HasText ? rasterizedTextMask : null;
		Texture2D badgeMask = layout.HasBadgeText ? rasterizedBadgeMask : null;
		Texture2D stationCircleMask = layout.HasStationCircleCode ? rasterizedStationCircleMask : null;

		CompositePixels(target, width, height, layout, face, backgroundColor, fg, icon, textMask, badgeMask, stationCircleMask, arrow, isEmissionMask: false, rotate90CW, primaryPhosphor, secondaryPhosphor);

		if (emissionMaskTarget != null && isPhotoluminescent) {
			Color maskBg = primaryPhosphor != PhosphorColorId.None
				? PhosphorPalette.GetGlowColor(primaryPhosphor)
				: Color.black;
			Color maskFg = secondaryPhosphor != PhosphorColorId.None
				? PhosphorPalette.GetGlowColor(secondaryPhosphor)
				: Color.black;
			CompositePixels(emissionMaskTarget, width, height, layout, face, maskBg, maskFg, icon, textMask, badgeMask, stationCircleMask, arrow, isEmissionMask: true, rotate90CW, primaryPhosphor, secondaryPhosphor);
		}
	}

	private static void CompositePixels(
		Texture2D target,
		int width,
		int height,
		SignFaceLayout layout,
		SignFaceState face,
		Color bgColor,
		Color fgColor,
		Texture2D icon,
		Texture2D textMask,
		Texture2D badgeMask,
		Texture2D stationCircleMask,
		Texture2D arrow,
		bool isEmissionMask,
		bool rotate90CW,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		Color32[] pixels = new Color32[width * height];
		Color32 bg = bgColor;
		bg.a = 255;
		for (int i = 0; i < pixels.Length; i++) {
			pixels[i] = bg;
		}

		if (face.Enabled) {
			if (layout.HasStationStripe) {
				RenderStation(pixels, width, height, layout, face, textMask, badgeMask, stationCircleMask, bgColor, fgColor, isEmissionMask, primaryPhosphor, secondaryPhosphor);
			} else {
				if (layout.HasHero) {
					DrawHeroElement(pixels, width, height, layout, face, icon, badgeMask, bgColor, fgColor, isEmissionMask, primaryPhosphor, secondaryPhosphor);
				}
				if (layout.HasArrow && arrow != null) {
					BlitTinted(pixels, width, height, arrow, layout.ArrowRect.x, layout.ArrowRect.y, layout.ArrowRect.width, layout.ArrowRect.height, fgColor);
				}
				if (layout.HasText && textMask != null) {
					BlitTextMask(pixels, width, height, textMask, layout.TextRect.x, layout.TextRect.y, layout.TextRect.width, layout.TextRect.height, fgColor);
				}
			}
		}

		if (rotate90CW && width == height) {
			pixels = RotateSquarePixels90CW(pixels, width);
		}

		target.SetPixels32(pixels);
		target.Apply(updateMipmaps: true, makeNoLongerReadable: false);
	}

	/// <summary>
	/// Rotates a square bottom-up RGBA32 pixel buffer 90 degrees clockwise to compensate for meshes with 90-degree CCW UVs.
	/// </summary>
	internal static Color32[] RotateSquarePixels90CW(Color32[] src, int size) {
		Color32[] dst = new Color32[src.Length];
		for (int dy = 0; dy < size; dy++) {
			int sx = size - 1 - dy;
			int dstRow = dy * size;
			for (int dx = 0; dx < size; dx++) {
				dst[dstRow + dx] = src[dx * size + sx];
			}
		}
		return dst;
	}

	private static void ResolveBadgeColors(
		int badgeColorIndex,
		Color bg,
		Color fg,
		bool isEmissionMask,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		out Color fill,
		out Color ink
	) {
		if (secondaryPhosphor != PhosphorColorId.None) {
			Color daylight = PhosphorPalette.GetDaylightColor(secondaryPhosphor);
			fill = isEmissionMask ? PhosphorPalette.GetGlowColor(secondaryPhosphor) : daylight;
			ink = bg;
			return;
		}
		if (primaryPhosphor != PhosphorColorId.None) {
			// Primary-only phosphor already fills the sign background, so invert the badge/stripe for contrast
			fill = isEmissionMask ? Color.black : fg;
			ink = bg;
			return;
		}

		Color lineColor = TransitPalette.GetColor(badgeColorIndex);
		fill = isEmissionMask ? Color.black : lineColor;
		ink = isEmissionMask ? Color.black : GetForegroundColor(lineColor);
	}

	private static void RenderStation(
		Color32[] pixels,
		int width,
		int height,
		SignFaceLayout layout,
		SignFaceState face,
		Texture2D stationNameMask,
		Texture2D lineLabelMask,
		Texture2D circleCodeMask,
		Color bg,
		Color fg,
		bool isEmissionMask,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		ResolveBadgeColors(
			face.BadgeColorIndex,
			bg,
			fg,
			isEmissionMask,
			primaryPhosphor,
			secondaryPhosphor,
			out Color barFill,
			out Color barText
		);
		Color circleCodeColor = barFill;

		DrawFilledRect(pixels, width, height, 0, 0, width, layout.StationStripeHeight, barFill);

		if (layout.HasStationCircle) {
			RectInt cr = layout.StationCircleRect;
			DrawFilledCircle(pixels, width, height, cr.x + cr.width * 0.5f, cr.y + cr.height * 0.5f, cr.width * 0.48f, barText);

			if (layout.HasStationCircleCode && circleCodeMask != null) {
				RectInt ir = layout.StationCircleCodeRect;
				BlitTextMask(pixels, width, height, circleCodeMask, ir.x, ir.y, ir.width, ir.height, circleCodeColor);
			}
		}

		if (layout.HasBadgeText && lineLabelMask != null) {
			RectInt br = layout.BadgeTextRect;
			BlitTextMask(pixels, width, height, lineLabelMask, br.x, br.y, br.width, br.height, barText);
		}

		if (layout.HasText && stationNameMask != null) {
			RectInt tr = layout.TextRect;
			BlitTextMask(pixels, width, height, stationNameMask, tr.x, tr.y, tr.width, tr.height, fg);
		}
	}

	private static void DrawHeroElement(
		Color32[] pixels,
		int width,
		int height,
		SignFaceLayout layout,
		SignFaceState face,
		Texture2D icon,
		Texture2D badgeMask,
		Color bg,
		Color fg,
		bool isEmissionMask,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		RectInt hr = layout.HeroRect;
		if (face.HasLineBadge) {
			ResolveBadgeColors(
				face.BadgeColorIndex,
				bg,
				fg,
				isEmissionMask,
				primaryPhosphor,
				secondaryPhosphor,
				out Color fill,
				out Color codeFg
			);
			DrawFilledCircle(pixels, width, height, hr.x + hr.width * 0.5f, hr.y + hr.height * 0.5f, hr.width * 0.48f, fill);

			if (layout.HasBadgeText && badgeMask != null) {
				RectInt br = layout.BadgeTextRect;
				BlitTextMask(pixels, width, height, badgeMask, br.x, br.y, br.width, br.height, codeFg);
			}
			return;
		}

		if (icon != null) {
			// Mirror ISO E001 (Emergency Exit) to E002 when paired with a right-pointing arrow
			bool flipX = face.Icon == SignIconId.IsoE001
				&& face.Arrow is ArrowDirection.Right or ArrowDirection.UpRight or ArrowDirection.DownRight;
			BlitTinted(pixels, width, height, icon, hr.x, hr.y, hr.width, hr.height, fg, flipX);
		}
	}

	private static void DrawFilledRect(Color32[] dst, int dstW, int dstH, int x, int y, int w, int h, Color color) {
		Color32 c = color;
		c.a = 255;
		int x0 = Mathf.Clamp(x, 0, dstW);
		int x1 = Mathf.Clamp(x + w, 0, dstW);
		int y0 = Mathf.Clamp(y, 0, dstH);
		int y1 = Mathf.Clamp(y + h, 0, dstH);
		for (int py = y0; py < y1; py++) {
			int row = py * dstW;
			for (int px = x0; px < x1; px++) {
				dst[row + px] = c;
			}
		}
	}

	private static void DrawFilledCircle(Color32[] dst, int dstW, int dstH, float cx, float cy, float radius, Color color) {
		int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radius - 2f));
		int x1 = Mathf.Min(dstW - 1, Mathf.CeilToInt(cx + radius + 2f));
		int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radius - 2f));
		int y1 = Mathf.Min(dstH - 1, Mathf.CeilToInt(cy + radius + 2f));

		for (int py = y0; py <= y1; py++) {
			float dy = (py + 0.5f) - cy;
			int row = py * dstW;
			for (int px = x0; px <= x1; px++) {
				float dx = (px + 0.5f) - cx;
				float dist = Mathf.Sqrt(dx * dx + dy * dy);
				float cov = Mathf.Clamp01(radius + 0.75f - dist);
				if (cov <= 0.005f) continue;
				BlendPixel(dst, row + px, color, cov);
			}
		}
	}

	private static void BlitTinted(
		Color32[] dst,
		int dstW,
		int dstH,
		Texture2D src,
		int dstX,
		int dstY,
		int drawW,
		int drawH,
		Color tint,
		bool flipX = false
	) {
		Color32[] srcPixels = src.GetPixels32();
		int srcW = src.width;
		int srcH = src.height;

		for (int y = 0; y < drawH; y++) {
			int ty = dstY + y;
			if (ty < 0 || ty >= dstH) continue;
			int sy = Mathf.Clamp(Mathf.RoundToInt((y + 0.5f) / drawH * srcH - 0.5f), 0, srcH - 1);

			for (int x = 0; x < drawW; x++) {
				int tx = dstX + x;
				if (tx < 0 || tx >= dstW) continue;
				int sx = Mathf.Clamp(Mathf.RoundToInt((x + 0.5f) / drawW * srcW - 0.5f), 0, srcW - 1);
				if (flipX) {
					sx = (srcW - 1) - sx;
				}

				byte aByte = srcPixels[sy * srcW + sx].a;
				if (aByte == 0) continue;

				BlendPixel(dst, ty * dstW + tx, tint, aByte / 255f);
			}
		}
	}

	/// <summary>
	/// Blits pure-white-on-transparent TMP text masks rendered by <see cref="SignTextRenderer"/>,
	/// using 2x2 box-filter supersampling whenever the mask is 2x the destination size.
	/// </summary>
	private static void BlitTextMask(
		Color32[] dst,
		int dstW,
		int dstH,
		Texture2D mask,
		int dstX,
		int dstY,
		int drawW,
		int drawH,
		Color tint
	) {
		Color32[] srcPixels = mask.GetPixels32();
		int srcW = mask.width;
		int srcH = mask.height;
		if (srcPixels == null || srcPixels.Length == 0) return;

		bool ssaa2x = srcW == drawW * 2 && srcH == drawH * 2;

		for (int y = 0; y < drawH; y++) {
			int ty = dstY + y;
			if (ty < 0 || ty >= dstH) continue;

			if (ssaa2x) {
				int sy0 = y * 2;
				int row0 = sy0 * srcW;
				int row1 = (sy0 + 1) * srcW;
				for (int x = 0; x < drawW; x++) {
					int tx = dstX + x;
					if (tx < 0 || tx >= dstW) continue;
					int sx0 = x * 2;

					float c = (SampleMaskCoverage(srcPixels[row0 + sx0])
						+ SampleMaskCoverage(srcPixels[row0 + sx0 + 1])
						+ SampleMaskCoverage(srcPixels[row1 + sx0])
						+ SampleMaskCoverage(srcPixels[row1 + sx0 + 1])) * 0.25f;
					if (c <= 0.015f) continue;

					BlendPixel(dst, ty * dstW + tx, tint, c);
				}
			} else {
				int sy = Mathf.Clamp(Mathf.RoundToInt((y + 0.5f) / drawH * srcH - 0.5f), 0, srcH - 1);
				int row = sy * srcW;
				for (int x = 0; x < drawW; x++) {
					int tx = dstX + x;
					if (tx < 0 || tx >= dstW) continue;
					int sx = Mathf.Clamp(Mathf.RoundToInt((x + 0.5f) / drawW * srcW - 0.5f), 0, srcW - 1);

					float c = SampleMaskCoverage(srcPixels[row + sx]);
					if (c <= 0.015f) continue;

					BlendPixel(dst, ty * dstW + tx, tint, c);
				}
			}
		}
	}

	private static float SampleMaskCoverage(Color32 sp) {
		byte maxCh = sp.a;
		if (sp.r > maxCh) maxCh = sp.r;
		if (sp.g > maxCh) maxCh = sp.g;
		if (sp.b > maxCh) maxCh = sp.b;
		return maxCh / 255f;
	}

	private static void BlendPixel(Color32[] dst, int idx, Color tint, float a) {
		Color32 bg = dst[idx];
		byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.r * (1f - a) + tint.r * 255f * a), 0, 255);
		byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.g * (1f - a) + tint.g * 255f * a), 0, 255);
		byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(bg.b * (1f - a) + tint.b * 255f * a), 0, 255);
		dst[idx] = new Color32(r, g, b, 255);
	}
}
