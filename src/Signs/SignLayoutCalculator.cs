// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Icons;
using TMPro;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Computed pixel layout rects for a single sign face, shared by both text rasterisation
/// and final texture compositing so mask dimensions always match destination rects exactly.
/// </summary>
public struct SignFaceLayout {
	public bool HasText { get; set; }
	public RectInt TextRect { get; set; }
	public TextAlignmentOptions TextAlignment { get; set; }

	public bool HasHero { get; set; }
	public RectInt HeroRect { get; set; }

	public bool HasArrow { get; set; }
	public RectInt ArrowRect { get; set; }

	public bool HasBadgeText { get; set; }
	public RectInt BadgeTextRect { get; set; }
	public TextAlignmentOptions BadgeTextAlignment { get; set; }

	public bool HasStationStripe { get; set; }
	public int StationStripeHeight { get; set; }
	public bool HasStationCircle { get; set; }
	public RectInt StationCircleRect { get; set; }
	public bool HasStationCircleCode { get; set; }
	public RectInt StationCircleCodeRect { get; set; }
	public string StationCircleCode { get; set; }
	public string StationLineLabel { get; set; }

	public SignBorderStyle BorderStyle { get; set; }
	public bool RoundLeftCorners { get; set; }
	public bool RoundRightCorners { get; set; }
}

/// <summary>
/// Computes pixel-exact slot rectangles for 1x1, 2x1, 4:1 strip, and Station sign layouts.
/// </summary>
public static class SignLayoutCalculator {
	private const float IconPaddingFraction = 0.11f;

	/// <summary>
	/// Calculates all active element rects for a face of the given pixel size and layout mode.
	/// </summary>
	public static SignFaceLayout Compute(
		int width,
		int height,
		SignLayoutMode layoutMode,
		SignFaceState face,
		bool roundLeftCorners = true,
		bool roundRightCorners = true
	) {
		SignFaceLayout layout = default;
		if (!face.Enabled || width <= 0 || height <= 0) {
			return layout;
		}

		bool isStrip = layoutMode == SignLayoutMode.StripLabel;
		bool allowRounding = !isStrip && layoutMode != SignLayoutMode.Station2x1;
		layout.BorderStyle = face.BorderStyle;
		layout.RoundLeftCorners = allowRounding && roundLeftCorners;
		layout.RoundRightCorners = allowRounding && roundRightCorners;

		if (layoutMode == SignLayoutMode.Station2x1) {
			ComputeStation(width, height, face, ref layout);
			return layout;
		}

		ComputeBorderInsets(width, height, isStrip, face.HasBorder, layout.RoundLeftCorners || layout.RoundRightCorners,
			out int insetX, out int insetTop, out int insetBottom);

		int innerW = Mathf.Max(16, width - insetX * 2);
		int innerH = Mathf.Max(16, height - insetTop - insetBottom);
		ComputeStandardLayout(innerW, innerH, layoutMode, isStrip, face, ref layout);
		OffsetRects(ref layout, insetX, insetBottom);

		return layout;
	}

	private static void ComputeStandardLayout(int innerW, int innerH, SignLayoutMode layoutMode, bool isStrip, SignFaceState face, ref SignFaceLayout layout) {
		bool isWide = layoutMode is SignLayoutMode.Text2x1 or SignLayoutMode.IconArrow2x1 or SignLayoutMode.StripLabel;
		if (!isWide) {
			Compute1x1(innerW, innerH, face, ref layout);
		} else {
			ComputeWide(innerW, innerH, isStrip, face, ref layout);
		}
	}

	private static void ComputeBorderInsets(
		int width,
		int height,
		bool isStrip,
		bool hasBorder,
		bool hasNotch,
		out int insetX,
		out int insetTop,
		out int insetBottom
	) {
		if (!hasBorder) {
			insetX = 0;
			insetTop = 0;
			insetBottom = 0;
			return;
		}

		// When a non-station sign has a border, inset the inner layout area so icons and text clear the frame
		// (including the raised bottom casing notch on standard/flag signs).
		int minDim = Mathf.Min(width, height);
		int border = isStrip
			? Mathf.Max(12, Mathf.RoundToInt(minDim * 0.085f))
			: Mathf.Max(14, Mathf.RoundToInt(minDim * 0.06f));
		int pad = isStrip ? 2 : 6;
		insetX = border + pad;
		insetTop = border + pad;
		insetBottom = (hasNotch ? border + Mathf.RoundToInt(minDim * 0.042f) : border) + pad;
	}

	private static void OffsetRects(ref SignFaceLayout layout, int dx, int dy) {
		if (dx <= 0 && dy <= 0) return;
		if (layout.HasText) layout.TextRect = Offset(layout.TextRect, dx, dy);
		if (layout.HasHero) layout.HeroRect = Offset(layout.HeroRect, dx, dy);
		if (layout.HasArrow) layout.ArrowRect = Offset(layout.ArrowRect, dx, dy);
		if (layout.HasBadgeText) layout.BadgeTextRect = Offset(layout.BadgeTextRect, dx, dy);
	}

	private static RectInt Offset(RectInt r, int dx, int dy) => new(r.x + dx, r.y + dy, r.width, r.height);

	private static void ComputeStation(int width, int height, SignFaceState face, ref SignFaceLayout layout) {
		int barH = Mathf.RoundToInt(height * 0.37f);
		int padX = Mathf.RoundToInt(width * 0.055f);

		layout.HasStationStripe = true;
		layout.StationStripeHeight = barH;

		ComputeStationTitle(width, height - barH, barH, padX, face.Text, ref layout);

		SignFaceState.SplitStationBadgeCode(face.BadgeCode, out string circleCode, out string lineLabel);
		layout.StationCircleCode = circleCode;
		layout.StationLineLabel = lineLabel;

		int barPadY = Mathf.RoundToInt(barH * 0.20f);
		bool hasLineLabel = !string.IsNullOrWhiteSpace(lineLabel);

		if (face.IsCircleIcon) {
			ComputeStationCircleStripe(width, barH, padX, barPadY, circleCode, hasLineLabel, ref layout);
		} else if (hasLineLabel) {
			TrySetBadgeText(padX, barPadY, width - padX * 2, barH - barPadY * 2, TextAlignmentOptions.Center, ref layout);
		}
	}

	private static void ComputeStationTitle(int width, int topAreaH, int barH, int padX, string text, ref SignFaceLayout layout) {
		if (string.IsNullOrWhiteSpace(text)) return;
		int topPadY = Mathf.RoundToInt(topAreaH * 0.16f);
		TrySetText(padX, barH + topPadY, width - padX * 2, topAreaH - topPadY * 2, TextAlignmentOptions.Center, ref layout);
	}

	private static void ComputeStationCircleStripe(
		int width,
		int barH,
		int padX,
		int barPadY,
		string circleCode,
		bool hasLineLabel,
		ref SignFaceLayout layout
	) {
		int circleDiam = Mathf.RoundToInt(barH * 0.76f);
		int circleX = hasLineLabel ? padX : (width - circleDiam) / 2;
		int circleY = (barH - circleDiam) / 2;
		layout.HasStationCircle = true;
		layout.StationCircleRect = new RectInt(circleX, circleY, circleDiam, circleDiam);

		if (!string.IsNullOrWhiteSpace(circleCode)) {
			int inner = Mathf.RoundToInt(circleDiam * 0.64f);
			if (inner > 4) {
				layout.HasStationCircleCode = true;
				layout.StationCircleCodeRect = new RectInt(
					circleX + (circleDiam - inner) / 2,
					circleY + (circleDiam - inner) / 2,
					inner,
					inner
				);
			}
		}

		if (hasLineLabel) {
			int gap = Mathf.RoundToInt(width * 0.032f);
			int textX = padX + circleDiam + gap;
			TrySetBadgeText(textX, barPadY, width - padX - textX, barH - barPadY * 2, TextAlignmentOptions.MidlineLeft, ref layout);
		}
	}

	private static void Compute1x1(int width, int height, SignFaceState face, ref SignFaceLayout layout) {
		bool hasHero = face.HasLineBadge || face.HasIcon;
		int pad = Mathf.RoundToInt(Mathf.Min(width, height) * IconPaddingFraction);
		int box = Mathf.Min(width, height) - pad * 2;

		if (hasHero) {
			layout.HasHero = true;
			layout.HeroRect = new RectInt((width - box) / 2, (height - box) / 2, box, box);
			PopulateLineBadgeText(face, ref layout);
			return;
		}

		if (!string.IsNullOrWhiteSpace(face.Text)) {
			TrySetText(pad, pad, width - pad * 2, height - pad * 2, TextAlignmentOptions.Center, ref layout);
		}
	}

	/// <summary>Precomputed padding and column bounds used when laying out wide 2x1 and strip-label faces.</summary>
	private readonly struct WideMetrics {
		public readonly int Width;
		public readonly int Height;
		public readonly bool IsStrip;
		public readonly bool ArrowOnLeft;
		public readonly int OuterPadX;
		public readonly int TextPadY;
		public readonly int TextH;
		public readonly int Gap;

		public WideMetrics(int width, int height, bool isStrip, ArrowDirection arrow) {
			Width = width;
			Height = height;
			IsStrip = isStrip;
			ArrowOnLeft = arrow is ArrowDirection.Left or ArrowDirection.UpLeft or ArrowDirection.DownLeft;
			OuterPadX = isStrip ? Mathf.RoundToInt(height * 0.05f) : Mathf.RoundToInt(width * 0.055f);
			TextPadY = Mathf.RoundToInt(height * (isStrip ? 0.07f : 0.17f));
			TextH = height - TextPadY * 2;
			Gap = isStrip ? Mathf.RoundToInt(height * 0.07f) : Mathf.RoundToInt(width * 0.032f);
		}
	}

	private static void ComputeWide(int width, int height, bool isStrip, SignFaceState face, ref SignFaceLayout layout) {
		bool hasHero = face.HasLineBadge || face.HasIcon;
		bool hasText = !string.IsNullOrWhiteSpace(face.Text);
		bool hasArrow = face.Arrow != ArrowDirection.None;
		WideMetrics m = new(width, height, isStrip, face.Arrow);

		int mask = (hasHero ? 4 : 0) | (hasText ? 2 : 0) | (hasArrow ? 1 : 0);
		switch (mask) {
			case 7:
				ComputeWideHeroTextArrow(m, face, ref layout);
				break;
			case 6:
				ComputeWideHeroText(m, face, ref layout);
				break;
			case 3:
				ComputeWideTextArrow(m, ref layout);
				break;
			case 5:
				ComputeWideHeroArrow(m, face, ref layout);
				break;
			default:
				ComputeWideSingle(m, hasHero, hasText, hasArrow, face, ref layout);
				break;
		}
	}

	private static void ComputeWideHeroTextArrow(WideMetrics m, SignFaceState face, ref SignFaceLayout layout) {
		int heroBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.74f : 0.56f));
		int arrowBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.48f : 0.30f));
		int heroY = (m.Height - heroBox) / 2;
		int arrowY = (m.Height - arrowBox) / 2;
		int textW = m.Width - m.OuterPadX * 2 - heroBox - arrowBox - m.Gap * 2;

		layout.HasHero = true;
		layout.HasArrow = true;
		if (m.ArrowOnLeft) {
			layout.ArrowRect = new RectInt(m.OuterPadX, arrowY, arrowBox, arrowBox);
			layout.HeroRect = new RectInt(m.Width - m.OuterPadX - heroBox, heroY, heroBox, heroBox);
			TrySetText(m.OuterPadX + arrowBox + m.Gap, m.TextPadY, textW, m.TextH, TextAlignmentOptions.MidlineRight, ref layout);
		} else {
			layout.HeroRect = new RectInt(m.OuterPadX, heroY, heroBox, heroBox);
			layout.ArrowRect = new RectInt(m.Width - m.OuterPadX - arrowBox, arrowY, arrowBox, arrowBox);
			TrySetText(m.OuterPadX + heroBox + m.Gap, m.TextPadY, textW, m.TextH, TextAlignmentOptions.MidlineLeft, ref layout);
		}
		PopulateLineBadgeText(face, ref layout);
	}

	private static void ComputeWideHeroText(WideMetrics m, SignFaceState face, ref SignFaceLayout layout) {
		int heroBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.78f : 0.64f));
		int heroY = (m.Height - heroBox) / 2;
		int iconGap = m.IsStrip ? Mathf.RoundToInt(m.Height * 0.08f) : Mathf.RoundToInt(m.Width * 0.04f);
		int textX = m.OuterPadX + heroBox + iconGap;

		layout.HasHero = true;
		layout.HeroRect = new RectInt(m.OuterPadX, heroY, heroBox, heroBox);
		TrySetText(textX, m.TextPadY, m.Width - m.OuterPadX - textX, m.TextH, TextAlignmentOptions.MidlineLeft, ref layout);
		PopulateLineBadgeText(face, ref layout);
	}

	private static void ComputeWideTextArrow(WideMetrics m, ref SignFaceLayout layout) {
		int edgePadX = m.IsStrip ? m.OuterPadX : Mathf.RoundToInt(m.Width * 0.11f);
		int arrowBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.42f : 0.34f));
		int arrowY = (m.Height - arrowBox) / 2;
		int arrowGap = m.IsStrip ? Mathf.RoundToInt(m.Height * 0.10f) : Mathf.RoundToInt(m.Width * 0.055f);
		int textW = m.Width - edgePadX * 2 - arrowBox - arrowGap;

		layout.HasArrow = true;
		if (m.ArrowOnLeft) {
			layout.ArrowRect = new RectInt(edgePadX, arrowY, arrowBox, arrowBox);
			TrySetText(edgePadX + arrowBox + arrowGap, m.TextPadY, textW, m.TextH, TextAlignmentOptions.MidlineRight, ref layout);
		} else {
			layout.ArrowRect = new RectInt(m.Width - edgePadX - arrowBox, arrowY, arrowBox, arrowBox);
			TrySetText(edgePadX, m.TextPadY, textW, m.TextH, TextAlignmentOptions.MidlineLeft, ref layout);
		}
	}

	private static void ComputeWideHeroArrow(WideMetrics m, SignFaceState face, ref SignFaceLayout layout) {
		int heroBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.68f : 0.64f));
		int arrowBox = Mathf.RoundToInt(m.Height * (m.IsStrip ? 0.46f : 0.42f));
		int heroY = (m.Height - heroBox) / 2;
		int arrowY = (m.Height - arrowBox) / 2;

		layout.HasHero = true;
		layout.HasArrow = true;
		if (m.IsStrip) {
			int pairGap = Mathf.RoundToInt(m.Height * 0.20f);
			int startX = (m.Width - (heroBox + pairGap + arrowBox)) / 2;
			AssignHeroArrowPair(startX, pairGap, heroBox, arrowBox, heroY, arrowY, m.ArrowOnLeft, ref layout);
		} else {
			int halfW = m.Width / 2;
			int leftArrowX = (halfW - arrowBox) / 2;
			int leftHeroX = (halfW - heroBox) / 2;
			if (m.ArrowOnLeft) {
				layout.ArrowRect = new RectInt(leftArrowX, arrowY, arrowBox, arrowBox);
				layout.HeroRect = new RectInt(halfW + leftHeroX, heroY, heroBox, heroBox);
			} else {
				layout.HeroRect = new RectInt(leftHeroX, heroY, heroBox, heroBox);
				layout.ArrowRect = new RectInt(halfW + leftArrowX, arrowY, arrowBox, arrowBox);
			}
		}
		PopulateLineBadgeText(face, ref layout);
	}

	private static void AssignHeroArrowPair(
		int startX,
		int pairGap,
		int heroBox,
		int arrowBox,
		int heroY,
		int arrowY,
		bool arrowOnLeft,
		ref SignFaceLayout layout
	) {
		if (arrowOnLeft) {
			layout.ArrowRect = new RectInt(startX, arrowY, arrowBox, arrowBox);
			layout.HeroRect = new RectInt(startX + arrowBox + pairGap, heroY, heroBox, heroBox);
		} else {
			layout.HeroRect = new RectInt(startX, heroY, heroBox, heroBox);
			layout.ArrowRect = new RectInt(startX + heroBox + pairGap, arrowY, arrowBox, arrowBox);
		}
	}

	private static void ComputeWideSingle(
		WideMetrics m,
		bool hasHero,
		bool hasText,
		bool hasArrow,
		SignFaceState face,
		ref SignFaceLayout layout
	) {
		if (hasText) {
			TrySetText(m.OuterPadX, m.TextPadY, m.Width - m.OuterPadX * 2, m.TextH, TextAlignmentOptions.Center, ref layout);
			return;
		}

		int pad = Mathf.RoundToInt(m.Height * IconPaddingFraction);
		int box = m.Height - pad * 2;
		int cx = (m.Width - box) / 2;
		int cy = (m.Height - box) / 2;

		if (hasHero) {
			layout.HasHero = true;
			layout.HeroRect = new RectInt(cx, cy, box, box);
			PopulateLineBadgeText(face, ref layout);
		} else if (hasArrow) {
			layout.HasArrow = true;
			layout.ArrowRect = new RectInt(cx, cy, box, box);
		}
	}

	private static void TrySetText(int x, int y, int w, int h, TextAlignmentOptions alignment, ref SignFaceLayout layout) {
		if (w <= 4 || h <= 4) return;
		layout.HasText = true;
		layout.TextRect = new RectInt(x, y, w, h);
		layout.TextAlignment = alignment;
	}

	private static void TrySetBadgeText(int x, int y, int w, int h, TextAlignmentOptions alignment, ref SignFaceLayout layout) {
		if (w <= 4 || h <= 4) return;
		layout.HasBadgeText = true;
		layout.BadgeTextRect = new RectInt(x, y, w, h);
		layout.BadgeTextAlignment = alignment;
	}

	private static void PopulateLineBadgeText(SignFaceState face, ref SignFaceLayout layout) {
		if (!layout.HasHero || !face.HasLineBadge || string.IsNullOrWhiteSpace(face.BadgeCode)) {
			return;
		}
		int inner = Mathf.RoundToInt(layout.HeroRect.width * 0.64f);
		if (inner <= 4) {
			return;
		}
		layout.HasBadgeText = true;
		layout.BadgeTextRect = new RectInt(
			layout.HeroRect.x + (layout.HeroRect.width - inner) / 2,
			layout.HeroRect.y + (layout.HeroRect.height - inner) / 2,
			inner,
			inner
		);
		layout.BadgeTextAlignment = TextAlignmentOptions.Center;
	}
}
