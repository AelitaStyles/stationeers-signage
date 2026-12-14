// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Icons;
using Signage.Paint;
using Signage.Utilities;
using Stationeers.UiKit;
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
		bool rotate90CW = false,
		bool transparentBackground = false
	) {
		if (target == null) return;

		int width = target.width;
		int height = target.height;
		Color fg = GetForegroundColor(backgroundColor, overrideForeground);

		Texture2D icon = layout.HasHero && !face.HasLineBadge && face.HasIcon
			? IconRegistry.GetIconTexture(face.IconKey)
			: null;
		Texture2D arrow = layout.HasArrow && face.Arrow != ArrowDirection.None
			? IconRegistry.GetArrowTexture(face.Arrow)
			: null;
		Texture2D textMask = layout.HasText ? rasterizedTextMask : null;
		Texture2D badgeMask = layout.HasBadgeText ? rasterizedBadgeMask : null;
		Texture2D stationCircleMask = layout.HasStationCircleCode ? rasterizedStationCircleMask : null;

		CompositePixels(target, width, height, layout, face, backgroundColor, fg, icon, textMask, badgeMask, stationCircleMask, arrow, isEmissionMask: false, rotate90CW, primaryPhosphor, secondaryPhosphor, transparentBackground);

		if (emissionMaskTarget != null && isPhotoluminescent) {
			Color maskBg = primaryPhosphor != PhosphorColorId.None
				? PhosphorPalette.GetGlowColor(primaryPhosphor)
				: Color.black;
			Color maskFg = secondaryPhosphor != PhosphorColorId.None
				? PhosphorPalette.GetGlowColor(secondaryPhosphor)
				: Color.black;
			CompositePixels(emissionMaskTarget, width, height, layout, face, maskBg, maskFg, icon, textMask, badgeMask, stationCircleMask, arrow, isEmissionMask: true, rotate90CW, primaryPhosphor, secondaryPhosphor, transparentBackground: false);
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
		PhosphorColorId secondaryPhosphor,
		bool transparentBackground
	) {
		Color32[] pixels = new Color32[width * height];
		if (!transparentBackground) {
			PixelDrawing.Fill(pixels, new Color(bgColor.r, bgColor.g, bgColor.b, 1f));
		}

		if (face.Enabled) {
			if (layout.HasStationStripe) {
				RenderStation(pixels, width, height, layout, face, textMask, badgeMask, stationCircleMask, bgColor, fgColor, isEmissionMask, primaryPhosphor, secondaryPhosphor);
			} else {
				if (layout.BorderStyle != SignBorderStyle.None) {
					DrawSignBorder(pixels, width, height, layout.BorderStyle, layout.RoundLeftCorners, layout.RoundRightCorners, fgColor);
				}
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
			pixels = PixelDrawing.RotateSquare90CW(pixels, width);
		}

		target.SetPixels32(pixels);
		target.Apply(updateMipmaps: true, makeNoLongerReadable: false);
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

		PixelDrawing.FillRect(pixels, width, height, 0, 0, width, layout.StationStripeHeight, barFill);

		if (layout.BorderStyle != SignBorderStyle.None && (!isEmissionMask || barFill.maxColorComponent > 0.01f)) {
			int stripeH = layout.StationStripeHeight;
			float lum = TextureUtility.GetLuminance(barFill);
			Color stripeTint = !isEmissionMask && lum < 0.22f
				? Color.Lerp(barFill, Color.white, 0.09f)
				: Color.Lerp(barFill, Color.black, 0.11f);
			if (layout.BorderStyle == SignBorderStyle.Hazard) {
				int pitch = Mathf.Max(22, Mathf.RoundToInt(stripeH * 0.18f));
				DrawHazardRect(pixels, width, height, 0, 0, width, stripeH, pitch, stripeTint);
			} else {
				int ruleH = Mathf.Max(6, Mathf.RoundToInt(stripeH * 0.08f));
				PixelDrawing.FillRect(pixels, width, height, 0, stripeH - ruleH, width, ruleH, stripeTint);
			}
		}

		if (layout.HasStationCircle) {
			RectInt cr = layout.StationCircleRect;
			PixelDrawing.DrawDisc(pixels, width, height, cr.x + cr.width * 0.5f, cr.y + cr.height * 0.5f, cr.width * 0.48f, barText);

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
			PixelDrawing.DrawDisc(pixels, width, height, hr.x + hr.width * 0.5f, hr.y + hr.height * 0.5f, hr.width * 0.48f, fill);

			if (layout.HasBadgeText && badgeMask != null) {
				RectInt br = layout.BadgeTextRect;
				BlitTextMask(pixels, width, height, badgeMask, br.x, br.y, br.width, br.height, codeFg);
			}
			return;
		}

		if (icon != null) {
			// Mirror ISO E001 (Emergency Exit) to E002 when paired with a right-pointing arrow
			bool flipX = string.Equals(face.IconKey, IconRegistry.IsoE001Key, StringComparison.Ordinal)
				&& face.Arrow is ArrowDirection.Right or ArrowDirection.UpRight or ArrowDirection.DownRight;
			BlitTinted(pixels, width, height, icon, hr.x, hr.y, hr.width, hr.height, fg, flipX);
		}
	}

	private static void DrawSignBorder(Color32[] dst, int dstW, int dstH, SignBorderStyle style, bool roundLeftCorners, bool roundRightCorners, Color color) {
		int minDim = Mathf.Min(dstW, dstH);
		bool striped = style == SignBorderStyle.Hazard;

		if (!roundLeftCorners && !roundRightCorners) {
			// Strip labels (Pipe Labels, Cable Labels, Modular Console plates) have sharp rectangular edges:
			// draw flush to all four edges with zero outer margin so the interior uses the full strip area.
			int band = Mathf.Max(12, Mathf.RoundToInt(minDim * 0.085f));
			if (striped) {
				int pitch = Mathf.Max(18, Mathf.RoundToInt(band * 1.45f));
				DrawHazardRect(dst, dstW, dstH, 0, 0, dstW, band, pitch, color);
				DrawHazardRect(dst, dstW, dstH, 0, dstH - band, dstW, band, pitch, color);
				DrawHazardRect(dst, dstW, dstH, 0, band, band, dstH - band * 2, pitch, color);
				DrawHazardRect(dst, dstW, dstH, dstW - band, band, band, dstH - band * 2, pitch, color);
			} else {
				PixelDrawing.FillRect(dst, dstW, dstH, 0, 0, dstW, band, color);
				PixelDrawing.FillRect(dst, dstW, dstH, 0, dstH - band, dstW, band, color);
				PixelDrawing.FillRect(dst, dstW, dstH, 0, band, band, dstH - band * 2, color);
				PixelDrawing.FillRect(dst, dstW, dstH, dstW - band, band, band, dstH - band * 2, color);
			}
			return;
		}

		// Standard signs round all four corners; projecting Flag signs keep their wall-mount edge square
		// and round only the outer free edge. Using per-side corner radius keeps the centerline continuous.
		float border = Mathf.Max(14f, minDim * 0.06f);
		float cornerRadius = minDim * 0.115f;
		int pitchRounded = Mathf.Max(20, Mathf.RoundToInt(border * 1.45f));
		int period = Mathf.Max(4, pitchRounded * 2);

		float hx = dstW * 0.5f;
		float hy = dstH * 0.5f;
		float leftR = roundLeftCorners ? cornerRadius : 0f;
		float rightR = roundRightCorners ? cornerRadius : 0f;

		// Bottom-centre trapezoidal casing notch (measured in UV from the sign mesh:
		// centred at hx, height 4.2% of minDim, top half-width 25.2%, bottom half-width 31.6%, ~33.3 deg shoulder).
		float notchH = minDim * 0.042f;
		float notchHalfTopW = minDim * 0.252f;
		float notchRun = minDim * 0.064f;
		float notchHyp = Mathf.Sqrt(notchRun * notchRun + notchH * notchH);
		float notchNx = notchH / notchHyp;
		float notchNy = notchRun / notchHyp;

		int skipX0 = Mathf.CeilToInt(leftR + border + 1f);
		int skipX1 = Mathf.FloorToInt(dstW - rightR - border - 1f);
		int skipY0 = Mathf.CeilToInt(Mathf.Max(cornerRadius, notchH) + border + 2f);
		int skipY1 = Mathf.FloorToInt(dstH - cornerRadius - border - 1f);

		for (int py = 0; py < dstH; py++) {
			float y = py + 0.5f;
			float absY = Mathf.Abs(y - hy);
			int row = py * dstW;
			bool inMiddleY = py >= skipY0 && py < skipY1;
			bool checkNotch = y < notchH + border + 3f;

			for (int px = 0; px < dstW; px++) {
				if (inMiddleY && px >= skipX0 && px < skipX1) {
					px = skipX1 - 1;
					continue;
				}

				float x = px + 0.5f;
				float absX = Mathf.Abs(x - hx);
				float r = x < hx ? leftR : rightR;
				float dx = absX - (hx - r);
				float dy = absY - (hy - r);
				float qx = dx > 0f ? dx : 0f;
				float qy = dy > 0f ? dy : 0f;
				float insideMax = Mathf.Max(dx, dy);
				float sdf = Mathf.Sqrt(qx * qx + qy * qy) + (insideMax < 0f ? insideMax : 0f) - r;

				if (checkNotch) {
					float dTop = notchH - y;
					float dSlope = (notchHalfTopW - absX) * notchNx + (notchH - y) * notchNy;
					float dNotch = Mathf.Min(dTop, dSlope);
					if (dNotch > sdf) {
						sdf = dNotch;
					}
				}

				float cov = Mathf.Clamp01(sdf + border + 0.75f);
				if (cov <= 0.01f) continue;

				if (!striped || (px + py) % period < pitchRounded) {
					PixelDrawing.BlendPixel(dst, row + px, color, cov);
				}
			}
		}
	}

	private static void DrawHazardRect(Color32[] dst, int dstW, int dstH, int x, int y, int w, int h, int pitch, Color color) {
		int x0 = Mathf.Clamp(x, 0, dstW);
		int x1 = Mathf.Clamp(x + w, 0, dstW);
		int y0 = Mathf.Clamp(y, 0, dstH);
		int y1 = Mathf.Clamp(y + h, 0, dstH);
		int period = Mathf.Max(4, pitch * 2);
		Color32 c = color;
		c.a = 255;

		for (int py = y0; py < y1; py++) {
			int row = py * dstW;
			for (int px = x0; px < x1; px++) {
				int m = (px + py) % period;
				if (m < pitch) {
					dst[row + px] = c;
				}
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

				PixelDrawing.BlendPixel(dst, ty * dstW + tx, tint, aByte / 255f);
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

					PixelDrawing.BlendPixel(dst, ty * dstW + tx, tint, c);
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

					PixelDrawing.BlendPixel(dst, ty * dstW + tx, tint, c);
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
}
