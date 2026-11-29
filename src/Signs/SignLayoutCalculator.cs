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
	public bool HasText;
	public RectInt TextRect;
	public TextAlignmentOptions TextAlignment;

	public bool HasHero;
	public RectInt HeroRect;

	public bool HasArrow;
	public RectInt ArrowRect;

	public bool HasBadgeText;
	public RectInt BadgeTextRect;
	public TextAlignmentOptions BadgeTextAlignment;

	public bool HasStationStripe;
	public int StationStripeHeight;
	public bool HasStationCircle;
	public RectInt StationCircleRect;
	public bool HasStationCircleCode;
	public RectInt StationCircleCodeRect;
	public string StationCircleCode;
	public string StationLineLabel;

	public SignBorderStyle BorderStyle;
	public bool RoundLeftCorners;
	public bool RoundRightCorners;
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
		layout.BorderStyle = face.BorderStyle;
		bool allowRounding = !isStrip && layoutMode != SignLayoutMode.Station2x1;
		layout.RoundLeftCorners = allowRounding && roundLeftCorners;
		layout.RoundRightCorners = allowRounding && roundRightCorners;

		if (layoutMode == SignLayoutMode.Station2x1) {
			ComputeStation(width, height, face, ref layout);
			return layout;
		}

		bool isWide = layoutMode is SignLayoutMode.Text2x1 or SignLayoutMode.IconArrow2x1 or SignLayoutMode.StripLabel;

		// When a non-station sign has a border, inset the inner layout area so icons and text clear the frame
		// (including the raised bottom casing notch on standard/flag signs).
		int insetX = 0;
		int insetTop = 0;
		int insetBottom = 0;
		if (face.HasBorder) {
			int minDim = Mathf.Min(width, height);
			int border = isStrip
				? Mathf.Max(12, Mathf.RoundToInt(minDim * 0.085f))
				: Mathf.Max(14, Mathf.RoundToInt(minDim * 0.06f));
			int pad = isStrip ? 2 : 6;
			insetX = border + pad;
			insetTop = border + pad;
			bool hasNotch = layout.RoundLeftCorners || layout.RoundRightCorners;
			insetBottom = (hasNotch ? border + Mathf.RoundToInt(minDim * 0.042f) : border) + pad;
		}

		int innerW = Mathf.Max(16, width - insetX * 2);
		int innerH = Mathf.Max(16, height - insetTop - insetBottom);

		if (!isWide) {
			Compute1x1(innerW, innerH, face, ref layout);
		} else {
			ComputeWide(innerW, innerH, isStrip, face, ref layout);
		}

		if (insetX > 0 || insetBottom > 0) {
			OffsetRects(ref layout, insetX, insetBottom);
		}

		return layout;
	}

	private static void OffsetRects(ref SignFaceLayout layout, int dx, int dy) {
		if (layout.HasText) layout.TextRect = Offset(layout.TextRect, dx, dy);
		if (layout.HasHero) layout.HeroRect = Offset(layout.HeroRect, dx, dy);
		if (layout.HasArrow) layout.ArrowRect = Offset(layout.ArrowRect, dx, dy);
		if (layout.HasBadgeText) layout.BadgeTextRect = Offset(layout.BadgeTextRect, dx, dy);
	}

	private static RectInt Offset(RectInt r, int dx, int dy) => new(r.x + dx, r.y + dy, r.width, r.height);

	private static void ComputeStation(int width, int height, SignFaceState face, ref SignFaceLayout layout) {
		int barH = Mathf.RoundToInt(height * 0.37f);
		int topAreaH = height - barH;
		int padX = Mathf.RoundToInt(width * 0.055f);

		layout.HasStationStripe = true;
		layout.StationStripeHeight = barH;

		if (!string.IsNullOrWhiteSpace(face.Text)) {
			int topPadY = Mathf.RoundToInt(topAreaH * 0.16f);
			int textW = width - padX * 2;
			int textH = topAreaH - topPadY * 2;
			if (textW > 4 && textH > 4) {
				layout.HasText = true;
				layout.TextRect = new RectInt(padX, barH + topPadY, textW, textH);
				layout.TextAlignment = TextAlignmentOptions.Center;
			}
		}

		SignFaceState.SplitStationBadgeCode(face.BadgeCode, out string circleCode, out string lineLabel);
		layout.StationCircleCode = circleCode;
		layout.StationLineLabel = lineLabel;

		int barPadY = Mathf.RoundToInt(barH * 0.20f);
		bool hasLineLabel = !string.IsNullOrWhiteSpace(lineLabel);

		if (face.Icon == SignIconId.Circle) {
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
				int textW = width - padX - textX;
				int textH = barH - barPadY * 2;
				if (textW > 4 && textH > 4) {
					layout.HasBadgeText = true;
					layout.BadgeTextRect = new RectInt(textX, barPadY, textW, textH);
					layout.BadgeTextAlignment = TextAlignmentOptions.MidlineLeft;
				}
			}
		} else if (hasLineLabel) {
			int textW = width - padX * 2;
			int textH = barH - barPadY * 2;
			if (textW > 4 && textH > 4) {
				layout.HasBadgeText = true;
				layout.BadgeTextRect = new RectInt(padX, barPadY, textW, textH);
				layout.BadgeTextAlignment = TextAlignmentOptions.Center;
			}
		}
	}

	private static void Compute1x1(int width, int height, SignFaceState face, ref SignFaceLayout layout) {
		bool hasHero = face.HasLineBadge || face.Icon != SignIconId.None;
		int pad = Mathf.RoundToInt(Mathf.Min(width, height) * IconPaddingFraction);
		int box = Mathf.Min(width, height) - pad * 2;

		if (hasHero) {
			layout.HasHero = true;
			layout.HeroRect = new RectInt((width - box) / 2, (height - box) / 2, box, box);
			PopulateLineBadgeText(face, ref layout);
			return;
		}

		if (!string.IsNullOrWhiteSpace(face.Text)) {
			int textW = width - pad * 2;
			int textH = height - pad * 2;
			if (textW > 4 && textH > 4) {
				layout.HasText = true;
				layout.TextRect = new RectInt(pad, pad, textW, textH);
				layout.TextAlignment = TextAlignmentOptions.Center;
			}
		}
	}

	private static void ComputeWide(int width, int height, bool isStrip, SignFaceState face, ref SignFaceLayout layout) {
		bool hasHero = face.HasLineBadge || face.Icon != SignIconId.None;
		bool hasText = !string.IsNullOrWhiteSpace(face.Text);
		bool hasArrow = face.Arrow != ArrowDirection.None;
		bool arrowOnLeft = face.Arrow is ArrowDirection.Left or ArrowDirection.UpLeft or ArrowDirection.DownLeft;

		int outerPadX = isStrip ? Mathf.RoundToInt(height * 0.05f) : Mathf.RoundToInt(width * 0.055f);
		int textPadY = Mathf.RoundToInt(height * (isStrip ? 0.07f : 0.17f));
		int textH = height - textPadY * 2;
		int gap = isStrip ? Mathf.RoundToInt(height * 0.07f) : Mathf.RoundToInt(width * 0.032f);

		if (hasHero && hasText && hasArrow) {
			int heroBox = Mathf.RoundToInt(height * (isStrip ? 0.74f : 0.56f));
			int arrowBox = Mathf.RoundToInt(height * (isStrip ? 0.48f : 0.30f));
			int heroY = (height - heroBox) / 2;
			int arrowY = (height - arrowBox) / 2;
			int textW = width - outerPadX * 2 - heroBox - arrowBox - gap * 2;

			layout.HasHero = true;
			layout.HasArrow = true;
			if (arrowOnLeft) {
				int arrowX = outerPadX;
				int textX = arrowX + arrowBox + gap;
				int heroX = width - outerPadX - heroBox;
				layout.ArrowRect = new RectInt(arrowX, arrowY, arrowBox, arrowBox);
				layout.HeroRect = new RectInt(heroX, heroY, heroBox, heroBox);
				if (textW > 4 && textH > 4) {
					layout.HasText = true;
					layout.TextRect = new RectInt(textX, textPadY, textW, textH);
					layout.TextAlignment = TextAlignmentOptions.MidlineRight;
				}
			} else {
				int heroX = outerPadX;
				int textX = heroX + heroBox + gap;
				int arrowX = width - outerPadX - arrowBox;
				layout.HeroRect = new RectInt(heroX, heroY, heroBox, heroBox);
				layout.ArrowRect = new RectInt(arrowX, arrowY, arrowBox, arrowBox);
				if (textW > 4 && textH > 4) {
					layout.HasText = true;
					layout.TextRect = new RectInt(textX, textPadY, textW, textH);
					layout.TextAlignment = TextAlignmentOptions.MidlineLeft;
				}
			}
			PopulateLineBadgeText(face, ref layout);
			return;
		}

		if (hasHero && hasText) {
			int heroBox = Mathf.RoundToInt(height * (isStrip ? 0.78f : 0.64f));
			int heroY = (height - heroBox) / 2;
			int iconGap = isStrip ? Mathf.RoundToInt(height * 0.08f) : Mathf.RoundToInt(width * 0.04f);
			int heroX = outerPadX;
			int textX = heroX + heroBox + iconGap;
			int textW = width - outerPadX - textX;

			layout.HasHero = true;
			layout.HeroRect = new RectInt(heroX, heroY, heroBox, heroBox);
			if (textW > 4 && textH > 4) {
				layout.HasText = true;
				layout.TextRect = new RectInt(textX, textPadY, textW, textH);
				layout.TextAlignment = TextAlignmentOptions.MidlineLeft;
			}
			PopulateLineBadgeText(face, ref layout);
			return;
		}

		if (hasText && hasArrow) {
			int edgePadX = isStrip ? outerPadX : Mathf.RoundToInt(width * 0.11f);
			int arrowBox = Mathf.RoundToInt(height * (isStrip ? 0.42f : 0.34f));
			int arrowY = (height - arrowBox) / 2;
			int arrowGap = isStrip ? Mathf.RoundToInt(height * 0.10f) : Mathf.RoundToInt(width * 0.055f);
			int textW = width - edgePadX * 2 - arrowBox - arrowGap;

			layout.HasArrow = true;
			if (arrowOnLeft) {
				int arrowX = edgePadX;
				int textX = arrowX + arrowBox + arrowGap;
				layout.ArrowRect = new RectInt(arrowX, arrowY, arrowBox, arrowBox);
				if (textW > 4 && textH > 4) {
					layout.HasText = true;
					layout.TextRect = new RectInt(textX, textPadY, textW, textH);
					layout.TextAlignment = TextAlignmentOptions.MidlineRight;
				}
			} else {
				int arrowX = width - edgePadX - arrowBox;
				layout.ArrowRect = new RectInt(arrowX, arrowY, arrowBox, arrowBox);
				if (textW > 4 && textH > 4) {
					layout.HasText = true;
					layout.TextRect = new RectInt(edgePadX, textPadY, textW, textH);
					layout.TextAlignment = TextAlignmentOptions.MidlineLeft;
				}
			}
			return;
		}

		if (hasHero && hasArrow) {
			int heroBox = Mathf.RoundToInt(height * (isStrip ? 0.68f : 0.64f));
			int arrowBox = Mathf.RoundToInt(height * (isStrip ? 0.46f : 0.42f));
			int heroY = (height - heroBox) / 2;
			int arrowY = (height - arrowBox) / 2;

			layout.HasHero = true;
			layout.HasArrow = true;
			if (isStrip) {
				int pairGap = Mathf.RoundToInt(height * 0.20f);
				int startX = (width - (heroBox + pairGap + arrowBox)) / 2;
				if (arrowOnLeft) {
					layout.ArrowRect = new RectInt(startX, arrowY, arrowBox, arrowBox);
					layout.HeroRect = new RectInt(startX + arrowBox + pairGap, heroY, heroBox, heroBox);
				} else {
					layout.HeroRect = new RectInt(startX, heroY, heroBox, heroBox);
					layout.ArrowRect = new RectInt(startX + heroBox + pairGap, arrowY, arrowBox, arrowBox);
				}
			} else {
				int halfW = width / 2;
				if (arrowOnLeft) {
					layout.ArrowRect = new RectInt((halfW - arrowBox) / 2, arrowY, arrowBox, arrowBox);
					layout.HeroRect = new RectInt(halfW + (halfW - heroBox) / 2, heroY, heroBox, heroBox);
				} else {
					layout.HeroRect = new RectInt((halfW - heroBox) / 2, heroY, heroBox, heroBox);
					layout.ArrowRect = new RectInt(halfW + (halfW - arrowBox) / 2, arrowY, arrowBox, arrowBox);
				}
			}
			PopulateLineBadgeText(face, ref layout);
			return;
		}

		if (hasText) {
			int textW = width - outerPadX * 2;
			if (textW > 4 && textH > 4) {
				layout.HasText = true;
				layout.TextRect = new RectInt(outerPadX, textPadY, textW, textH);
				layout.TextAlignment = TextAlignmentOptions.Center;
			}
			return;
		}

		int pad = Mathf.RoundToInt(height * IconPaddingFraction);
		int box = height - pad * 2;
		int cx = (width - box) / 2;
		int cy = (height - box) / 2;

		if (hasHero) {
			layout.HasHero = true;
			layout.HeroRect = new RectInt(cx, cy, box, box);
			PopulateLineBadgeText(face, ref layout);
		} else if (hasArrow) {
			layout.HasArrow = true;
			layout.ArrowRect = new RectInt(cx, cy, box, box);
		}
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
