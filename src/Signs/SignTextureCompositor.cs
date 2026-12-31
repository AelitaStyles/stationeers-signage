// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Icons;
using Signage.Paint;
using Stationeers.PrefabKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Optional metallic-gloss compositing target and per-channel metallic flags for a sign face.
/// </summary>
public readonly struct SignFaceMetallicOptions {
	public readonly Texture2D Target;
	public readonly bool BackgroundMetallic;
	public readonly bool ForegroundMetallic;
	public readonly bool BadgeMetallic;
	public readonly float BaseSmoothness;

	public SignFaceMetallicOptions(
		Texture2D target,
		bool backgroundMetallic,
		bool foregroundMetallic,
		bool badgeMetallic,
		float baseSmoothness
	) {
		Target = target;
		BackgroundMetallic = backgroundMetallic;
		ForegroundMetallic = foregroundMetallic;
		BadgeMetallic = badgeMetallic;
		BaseSmoothness = baseSmoothness;
	}
}

/// <summary>
/// Composites sign faces (icons, arrows, text, line badges, and station nameplates) onto RGBA32
/// textures, plus optional photoluminescent emission masks and metallic-gloss maps.
/// </summary>
public static class SignTextureCompositor {
	private enum CompositePass : byte {
		Albedo = 0,
		EmissionMask = 1,
		MetallicMap = 2
	}
	/// <summary>
	/// Picks dark charcoal or off-white ink based on perceived background luminance unless overridden.
	/// </summary>
	public static Color GetForegroundColor(Color background, Color? overrideForeground = null) {
		if (overrideForeground.HasValue) {
			return overrideForeground.Value;
		}
		return PrefabTextureHelper.GetLuminance(background) > 0.52f
			? new Color(0.07f, 0.08f, 0.10f, 1f)
			: new Color(0.96f, 0.97f, 0.98f, 1f);
	}

	/// <summary>Bundled textures, colours, and layout data for compositing one sign face.</summary>
	private readonly struct CompositeContext {
		public readonly int Width;
		public readonly int Height;
		public readonly SignFaceLayout Layout;
		public readonly SignFaceState Face;
		public readonly Texture2D Icon;
		public readonly Texture2D TextMask;
		public readonly Texture2D BadgeMask;
		public readonly Texture2D StationCircleMask;
		public readonly Texture2D Arrow;
		public readonly bool Rotate90Cw;
		public readonly PhosphorColorId PrimaryPhosphor;
		public readonly PhosphorColorId SecondaryPhosphor;
		public readonly bool BadgeMetallic;
		public readonly Color MatteSample;
		public readonly Color MetalSample;

		public CompositeContext(
			int width,
			int height,
			SignFaceLayout layout,
			SignFaceState face,
			Texture2D icon,
			Texture2D textMask,
			Texture2D badgeMask,
			Texture2D stationCircleMask,
			Texture2D arrow,
			bool rotate90Cw,
			PhosphorColorId primaryPhosphor,
			PhosphorColorId secondaryPhosphor,
			bool badgeMetallic,
			Color matteSample,
			Color metalSample
		) {
			Width = width;
			Height = height;
			Layout = layout;
			Face = face;
			Icon = icon;
			TextMask = textMask;
			BadgeMask = badgeMask;
			StationCircleMask = stationCircleMask;
			Arrow = arrow;
			Rotate90Cw = rotate90Cw;
			PrimaryPhosphor = primaryPhosphor;
			SecondaryPhosphor = secondaryPhosphor;
			BadgeMetallic = badgeMetallic;
			MatteSample = matteSample;
			MetalSample = metalSample;
		}
	}

	/// <summary>
	/// Composites a sign face into target using precomputed <see cref="SignFaceLayout"/> rects,
	/// and optionally writes the matching phosphor emission mask and metallic-gloss map.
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
		bool transparentBackground = false,
		SignFaceMetallicOptions metallic = default
	) {
		if (target == null) return;

		CompositeContext ctx = BuildContext(
			target.width,
			target.height,
			layout,
			face,
			rasterizedTextMask,
			rasterizedBadgeMask,
			rasterizedStationCircleMask,
			rotate90CW,
			primaryPhosphor,
			secondaryPhosphor,
			metallic
		);

		Color fg = GetForegroundColor(backgroundColor, overrideForeground);
		CompositePixels(target, ctx, backgroundColor, fg, CompositePass.Albedo, transparentBackground);

		if (emissionMaskTarget != null && isPhotoluminescent) {
			Color maskBg = primaryPhosphor != PhosphorColorId.None ? PhosphorPalette.GetGlowColor(primaryPhosphor) : Color.black;
			Color maskFg = secondaryPhosphor != PhosphorColorId.None ? PhosphorPalette.GetGlowColor(secondaryPhosphor) : Color.black;
			CompositePixels(emissionMaskTarget, ctx, maskBg, maskFg, CompositePass.EmissionMask, transparentBackground: false);
		}

		if (metallic.Target != null) {
			CompositeMetallicMap(ctx, metallic, transparentBackground);
		}
	}

	private static void CompositeMetallicMap(
		in CompositeContext ctx,
		in SignFaceMetallicOptions metallic,
		bool transparentBackground
	) {
		// Seed alpha-cutout backgrounds with foreground finish so cutout edges never pick up matte fringe.
		bool bgUsesMetal = transparentBackground ? metallic.ForegroundMetallic : metallic.BackgroundMetallic;
		Color mapBg = bgUsesMetal ? ctx.MetalSample : ctx.MatteSample;
		Color mapFg = metallic.ForegroundMetallic ? ctx.MetalSample : ctx.MatteSample;
		CompositePixels(metallic.Target, ctx, mapBg, mapFg, CompositePass.MetallicMap, transparentBackground: false);
	}

	private static CompositeContext BuildContext(
		int width,
		int height,
		SignFaceLayout layout,
		SignFaceState face,
		Texture2D rasterizedTextMask,
		Texture2D rasterizedBadgeMask,
		Texture2D rasterizedStationCircleMask,
		bool rotate90Cw,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor,
		in SignFaceMetallicOptions metallic
	) {
		Texture2D icon = layout.HasHero && !face.HasLineBadge && face.HasIcon ? IconRegistry.GetIconTexture(face.IconKey) : null;
		Texture2D arrow = layout.HasArrow && face.Arrow != ArrowDirection.None ? IconRegistry.GetArrowTexture(face.Arrow) : null;
		Color matteSample = MetallicPaintMath.EncodeCompositingSample(isMetallic: false, metallic.BaseSmoothness);
		Color metalSample = MetallicPaintMath.EncodeCompositingSample(isMetallic: true, metallic.BaseSmoothness);
		return new CompositeContext(
			width,
			height,
			layout,
			face,
			icon,
			layout.HasText ? rasterizedTextMask : null,
			layout.HasBadgeText ? rasterizedBadgeMask : null,
			layout.HasStationCircleCode ? rasterizedStationCircleMask : null,
			arrow,
			rotate90Cw,
			primaryPhosphor,
			secondaryPhosphor,
			metallic.BadgeMetallic,
			matteSample,
			metalSample
		);
	}

	private static void CompositePixels(
		Texture2D target,
		in CompositeContext ctx,
		Color bgColor,
		Color fgColor,
		CompositePass pass,
		bool transparentBackground
	) {
		Color32[] pixels = new Color32[ctx.Width * ctx.Height];
		if (!transparentBackground) {
			PixelDrawing.Fill(pixels, new Color(bgColor.r, bgColor.g, bgColor.b, 1f));
		} else {
			// Seed transparent RGB with ink colour so GPU bilinear filtering near alpha-cutout edges never dark-fringes.
			PixelDrawing.Fill(pixels, new Color(fgColor.r, fgColor.g, fgColor.b, 0f));
		}

		if (ctx.Face.Enabled) {
			DrawEnabledFace(pixels, ctx, bgColor, fgColor, pass);
		}

		if (ctx.Rotate90Cw && ctx.Width == ctx.Height) {
			pixels = PixelDrawing.RotateSquare90CW(pixels, ctx.Width);
		}

		if (pass == CompositePass.MetallicMap) {
			MetallicPaintMath.SwizzleCompositedToGlossMap(pixels);
		}

		target.SetPixels32(pixels);
		target.Apply(updateMipmaps: true, makeNoLongerReadable: false);
	}

	private static void DrawEnabledFace(Color32[] pixels, in CompositeContext ctx, Color bgColor, Color fgColor, CompositePass pass) {
		if (ctx.Layout.HasStationStripe) {
			RenderStation(pixels, ctx, bgColor, fgColor, pass);
			return;
		}
		if (ctx.Layout.BorderStyle != SignBorderStyle.None) {
			DrawSignBorder(pixels, ctx.Width, ctx.Height, ctx.Layout.BorderStyle, ctx.Layout.RoundLeftCorners, ctx.Layout.RoundRightCorners, fgColor);
		}
		if (ctx.Layout.HasHero) {
			DrawHeroElement(pixels, ctx, bgColor, fgColor, pass);
		}
		if (ctx.Layout.HasArrow && ctx.Arrow != null) {
			RectInt ar = ctx.Layout.ArrowRect;
			BlitTinted(pixels, ctx.Width, ctx.Height, ctx.Arrow, ar.x, ar.y, ar.width, ar.height, fgColor);
		}
		if (ctx.Layout.HasText && ctx.TextMask != null) {
			RectInt tr = ctx.Layout.TextRect;
			BlitTextMask(pixels, ctx.Width, ctx.Height, ctx.TextMask, tr.x, tr.y, tr.width, tr.height, fgColor);
		}
	}

	private static void ResolveBadgeColors(
		in CompositeContext ctx,
		Color bg,
		Color fg,
		CompositePass pass,
		out Color fill,
		out Color ink
	) {
		if (pass == CompositePass.MetallicMap) {
			ResolveMetallicBadgeColors(ctx, bg, fg, out fill, out ink);
			return;
		}

		bool isEmissionMask = pass == CompositePass.EmissionMask;
		if (ctx.SecondaryPhosphor != PhosphorColorId.None) {
			Color daylight = PhosphorPalette.GetDaylightColor(ctx.SecondaryPhosphor);
			fill = isEmissionMask ? PhosphorPalette.GetGlowColor(ctx.SecondaryPhosphor) : daylight;
			ink = bg;
			return;
		}
		if (ctx.PrimaryPhosphor != PhosphorColorId.None) {
			// Primary-only phosphor already fills the sign background, so invert the badge/stripe for contrast
			fill = isEmissionMask ? Color.black : fg;
			ink = bg;
			return;
		}

		Color lineColor = TransitPalette.GetColor(ctx.Face.BadgeColorIndex);
		fill = isEmissionMask ? Color.black : lineColor;
		ink = isEmissionMask ? Color.black : GetForegroundColor(lineColor);
	}

	private static void ResolveMetallicBadgeColors(in CompositeContext ctx, Color bg, Color fg, out Color fill, out Color ink) {
		if (ctx.SecondaryPhosphor != PhosphorColorId.None) {
			fill = ctx.MatteSample;
			ink = bg;
			return;
		}
		if (ctx.PrimaryPhosphor != PhosphorColorId.None) {
			fill = fg;
			ink = ctx.MatteSample;
			return;
		}
		fill = ctx.BadgeMetallic ? ctx.MetalSample : ctx.MatteSample;
		ink = ctx.MatteSample;
	}

	private static void RenderStation(Color32[] pixels, in CompositeContext ctx, Color bg, Color fg, CompositePass pass) {
		ResolveBadgeColors(ctx, bg, fg, pass, out Color barFill, out Color barText);

		PixelDrawing.FillRect(pixels, ctx.Width, ctx.Height, 0, 0, ctx.Width, ctx.Layout.StationStripeHeight, barFill);
		DrawStationStripeDecoration(pixels, ctx, barFill, pass);
		DrawStationCircle(pixels, ctx, barText, barFill);

		if (ctx.Layout.HasBadgeText && ctx.BadgeMask != null) {
			RectInt br = ctx.Layout.BadgeTextRect;
			BlitTextMask(pixels, ctx.Width, ctx.Height, ctx.BadgeMask, br.x, br.y, br.width, br.height, barText);
		}
		if (ctx.Layout.HasText && ctx.TextMask != null) {
			RectInt tr = ctx.Layout.TextRect;
			BlitTextMask(pixels, ctx.Width, ctx.Height, ctx.TextMask, tr.x, tr.y, tr.width, tr.height, fg);
		}
	}

	private static void DrawStationStripeDecoration(Color32[] pixels, in CompositeContext ctx, Color barFill, CompositePass pass) {
		if (ctx.Layout.BorderStyle == SignBorderStyle.None || pass == CompositePass.MetallicMap) return;
		bool isEmissionMask = pass == CompositePass.EmissionMask;
		if (isEmissionMask && barFill.maxColorComponent <= 0.01f) return;

		int stripeH = ctx.Layout.StationStripeHeight;
		float lum = PrefabTextureHelper.GetLuminance(barFill);
		Color stripeTint = !isEmissionMask && lum < 0.22f
			? Color.Lerp(barFill, Color.white, 0.09f)
			: Color.Lerp(barFill, Color.black, 0.11f);

		if (ctx.Layout.BorderStyle == SignBorderStyle.Hazard) {
			int pitch = Mathf.Max(22, Mathf.RoundToInt(stripeH * 0.18f));
			DrawHazardRect(pixels, ctx.Width, ctx.Height, 0, 0, ctx.Width, stripeH, pitch, stripeTint);
		} else {
			int ruleH = Mathf.Max(6, Mathf.RoundToInt(stripeH * 0.08f));
			PixelDrawing.FillRect(pixels, ctx.Width, ctx.Height, 0, stripeH - ruleH, ctx.Width, ruleH, stripeTint);
		}
	}

	private static void DrawStationCircle(Color32[] pixels, in CompositeContext ctx, Color barText, Color circleCodeColor) {
		if (!ctx.Layout.HasStationCircle) return;
		RectInt cr = ctx.Layout.StationCircleRect;
		PixelDrawing.DrawDisc(pixels, ctx.Width, ctx.Height, cr.x + cr.width * 0.5f, cr.y + cr.height * 0.5f, cr.width * 0.48f, barText);

		if (ctx.Layout.HasStationCircleCode && ctx.StationCircleMask != null) {
			RectInt ir = ctx.Layout.StationCircleCodeRect;
			BlitTextMask(pixels, ctx.Width, ctx.Height, ctx.StationCircleMask, ir.x, ir.y, ir.width, ir.height, circleCodeColor);
		}
	}

	private static void DrawHeroElement(Color32[] pixels, in CompositeContext ctx, Color bg, Color fg, CompositePass pass) {
		RectInt hr = ctx.Layout.HeroRect;
		if (ctx.Face.HasLineBadge) {
			ResolveBadgeColors(ctx, bg, fg, pass, out Color fill, out Color codeFg);
			PixelDrawing.DrawDisc(pixels, ctx.Width, ctx.Height, hr.x + hr.width * 0.5f, hr.y + hr.height * 0.5f, hr.width * 0.48f, fill);

			if (ctx.Layout.HasBadgeText && ctx.BadgeMask != null) {
				RectInt br = ctx.Layout.BadgeTextRect;
				BlitTextMask(pixels, ctx.Width, ctx.Height, ctx.BadgeMask, br.x, br.y, br.width, br.height, codeFg);
			}
			return;
		}

		if (ctx.Icon != null) {
			// Mirror ISO E001 (Emergency Exit) to E002 when paired with a right-pointing arrow
			bool flipX = string.Equals(ctx.Face.IconKey, IconRegistry.IsoE001Key, StringComparison.Ordinal)
				&& ctx.Face.Arrow is ArrowDirection.Right or ArrowDirection.UpRight or ArrowDirection.DownRight;
			BlitTinted(pixels, ctx.Width, ctx.Height, ctx.Icon, hr.x, hr.y, hr.width, hr.height, fg, flipX);
		}
	}

	private static void DrawSignBorder(Color32[] dst, int dstW, int dstH, SignBorderStyle style, bool roundLeftCorners, bool roundRightCorners, Color color) {
		bool striped = style == SignBorderStyle.Hazard;
		if (!roundLeftCorners && !roundRightCorners) {
			DrawFlushRectBorder(dst, dstW, dstH, striped, color);
			return;
		}
		DrawRoundedNotchedBorder(dst, dstW, dstH, striped, roundLeftCorners, roundRightCorners, color);
	}

	private static void DrawFlushRectBorder(Color32[] dst, int dstW, int dstH, bool striped, Color color) {
		// Strip labels (Pipe Labels, Cable Labels, Modular Console plates) have sharp rectangular edges.
		int band = Mathf.Max(12, Mathf.RoundToInt(Mathf.Min(dstW, dstH) * 0.085f));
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
	}

	/// <summary>Precomputed signed-distance geometry for rendering a rounded hazard or solid border.</summary>
	private readonly struct RoundedBorderMetrics {
		public readonly float Border;
		public readonly int Pitch;
		public readonly int Period;
		public readonly float Hx;
		public readonly float Hy;
		public readonly float LeftR;
		public readonly float RightR;
		public readonly float NotchH;
		public readonly float NotchHalfTopW;
		public readonly float NotchNx;
		public readonly float NotchNy;
		public readonly int SkipX0;
		public readonly int SkipX1;
		public readonly int SkipY0;
		public readonly int SkipY1;

		public RoundedBorderMetrics(int dstW, int dstH, bool roundLeft, bool roundRight) {
			int minDim = Mathf.Min(dstW, dstH);
			Border = Mathf.Max(14f, minDim * 0.06f);
			float cornerRadius = minDim * 0.115f;
			Pitch = Mathf.Max(20, Mathf.RoundToInt(Border * 1.45f));
			Period = Mathf.Max(4, Pitch * 2);
			Hx = dstW * 0.5f;
			Hy = dstH * 0.5f;
			LeftR = roundLeft ? cornerRadius : 0f;
			RightR = roundRight ? cornerRadius : 0f;

			// Bottom-centre trapezoidal casing notch measured in UV from the sign mesh.
			NotchH = minDim * 0.042f;
			NotchHalfTopW = minDim * 0.252f;
			float notchRun = minDim * 0.064f;
			float notchHyp = Mathf.Sqrt(notchRun * notchRun + NotchH * NotchH);
			NotchNx = NotchH / notchHyp;
			NotchNy = notchRun / notchHyp;

			SkipX0 = Mathf.Clamp(Mathf.CeilToInt(LeftR + Border + 1f), 0, dstW);
			SkipX1 = Mathf.Clamp(Mathf.FloorToInt(dstW - RightR - Border - 1f), SkipX0, dstW);
			SkipY0 = Mathf.CeilToInt(Mathf.Max(cornerRadius, NotchH) + Border + 2f);
			SkipY1 = Mathf.FloorToInt(dstH - cornerRadius - Border - 1f);
		}
	}

	private static void DrawRoundedNotchedBorder(
		Color32[] dst,
		int dstW,
		int dstH,
		bool striped,
		bool roundLeftCorners,
		bool roundRightCorners,
		Color color
	) {
		RoundedBorderMetrics m = new(dstW, dstH, roundLeftCorners, roundRightCorners);

		for (int py = 0; py < dstH; py++) {
			bool inMiddleY = py >= m.SkipY0 && py < m.SkipY1;
			if (inMiddleY) {
				DrawRoundedBorderSpan(dst, dstW, py, 0, m.SkipX0, m, striped, color);
				DrawRoundedBorderSpan(dst, dstW, py, m.SkipX1, dstW, m, striped, color);
			} else {
				DrawRoundedBorderSpan(dst, dstW, py, 0, dstW, m, striped, color);
			}
		}
	}

	private static void DrawRoundedBorderSpan(
		Color32[] dst,
		int dstW,
		int py,
		int startX,
		int endX,
		in RoundedBorderMetrics m,
		bool striped,
		Color color
	) {
		float y = py + 0.5f;
		float absY = Mathf.Abs(y - m.Hy);
		int row = py * dstW;
		bool checkNotch = y < m.NotchH + m.Border + 3f;

		for (int px = startX; px < endX; px++) {
			float sdf = ComputeRoundedNotchSdf(px + 0.5f, y, absY, checkNotch, m);
			float cov = Mathf.Clamp01(sdf + m.Border + 0.75f);
			if (cov <= 0.01f) continue;

			if (!striped || (px + py) % m.Period < m.Pitch) {
				PixelDrawing.BlendPixel(dst, row + px, color, cov);
			}
		}
	}

	private static float ComputeRoundedNotchSdf(float x, float y, float absY, bool checkNotch, in RoundedBorderMetrics m) {
		float absX = Mathf.Abs(x - m.Hx);
		float r = x < m.Hx ? m.LeftR : m.RightR;
		float dx = absX - (m.Hx - r);
		float dy = absY - (m.Hy - r);
		float qx = dx > 0f ? dx : 0f;
		float qy = dy > 0f ? dy : 0f;
		float insideMax = Mathf.Max(dx, dy);
		float sdf = Mathf.Sqrt(qx * qx + qy * qy) + (insideMax < 0f ? insideMax : 0f) - r;

		if (checkNotch) {
			float dNotch = Mathf.Min(m.NotchH - y, (m.NotchHalfTopW - absX) * m.NotchNx + (m.NotchH - y) * m.NotchNy);
			if (dNotch > sdf) sdf = dNotch;
		}
		return sdf;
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
			BlitTintedRow(dst, dstW, ty, dstX, drawW, srcPixels, srcW, sy, tint, flipX);
		}
	}

	private static void BlitTintedRow(
		Color32[] dst,
		int dstW,
		int ty,
		int dstX,
		int drawW,
		Color32[] srcPixels,
		int srcW,
		int sy,
		Color tint,
		bool flipX
	) {
		int srcRow = sy * srcW;
		int dstRow = ty * dstW;
		for (int x = 0; x < drawW; x++) {
			int tx = dstX + x;
			if (tx < 0 || tx >= dstW) continue;
			int sx = Mathf.Clamp(Mathf.RoundToInt((x + 0.5f) / drawW * srcW - 0.5f), 0, srcW - 1);
			if (flipX) sx = (srcW - 1) - sx;

			byte aByte = srcPixels[srcRow + sx].a;
			if (aByte != 0) {
				PixelDrawing.BlendPixel(dst, dstRow + tx, tint, aByte / 255f);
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
				BlitTextMaskSsaaRow(dst, dstW, ty, dstX, drawW, srcPixels, srcW, y * 2, tint);
			} else {
				int sy = Mathf.Clamp(Mathf.RoundToInt((y + 0.5f) / drawH * srcH - 0.5f), 0, srcH - 1);
				BlitTextMaskNearestRow(dst, dstW, ty, dstX, drawW, srcPixels, srcW, sy, tint);
			}
		}
	}

	private static void BlitTextMaskSsaaRow(
		Color32[] dst,
		int dstW,
		int ty,
		int dstX,
		int drawW,
		Color32[] srcPixels,
		int srcW,
		int sy0,
		Color tint
	) {
		int row0 = sy0 * srcW;
		int row1 = (sy0 + 1) * srcW;
		int dstRow = ty * dstW;
		for (int x = 0; x < drawW; x++) {
			int tx = dstX + x;
			if (tx < 0 || tx >= dstW) continue;
			int sx0 = x * 2;
			float c = (SampleMaskCoverage(srcPixels[row0 + sx0])
				+ SampleMaskCoverage(srcPixels[row0 + sx0 + 1])
				+ SampleMaskCoverage(srcPixels[row1 + sx0])
				+ SampleMaskCoverage(srcPixels[row1 + sx0 + 1])) * 0.25f;
			if (c > 0.015f) {
				PixelDrawing.BlendPixel(dst, dstRow + tx, tint, c);
			}
		}
	}

	private static void BlitTextMaskNearestRow(
		Color32[] dst,
		int dstW,
		int ty,
		int dstX,
		int drawW,
		Color32[] srcPixels,
		int srcW,
		int sy,
		Color tint
	) {
		int srcRow = sy * srcW;
		int dstRow = ty * dstW;
		for (int x = 0; x < drawW; x++) {
			int tx = dstX + x;
			if (tx < 0 || tx >= dstW) continue;
			int sx = Mathf.Clamp(Mathf.RoundToInt((x + 0.5f) / drawW * srcW - 0.5f), 0, srcW - 1);
			float c = SampleMaskCoverage(srcPixels[srcRow + sx]);
			if (c > 0.015f) {
				PixelDrawing.BlendPixel(dst, dstRow + tx, tint, c);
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
