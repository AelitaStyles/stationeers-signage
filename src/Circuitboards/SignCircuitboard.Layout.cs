// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Icons;
using Signage.Signs;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Viewport aspect layout, icon/text/arrow positioning, pulse animation, and hazard stripe
/// texture generation for <see cref="SignCircuitboard"/>.
/// </summary>
public sealed partial class SignCircuitboard {
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		_viewportLayout = ScreenViewportScaler.ClassifyAspect(virtualSize);
		_hazardUvScale = new Vector2(
			5f * (virtualSize.x / MainReferenceSize),
			5f * (virtualSize.y / MainReferenceSize)
		);
		ApplyStaticAppearance();
	}

	private void ApplyStaticAppearance() {
		if (!ScreensBuilt) return;
		Color bg = EffectiveBgColor;
		Color fg = EffectiveFgColor;

		if (_mainBg != null) {
			_mainBg.color = bg;
		}
		if (_stageMask != null) {
			_stageMask.enabled = HazardStripes;
		}
		if (_hazardBorder != null) {
			_hazardBorder.gameObject.SetActive(HazardStripes);
			_hazardBorder.color = fg;
			_hazardBorder.uvRect = new Rect(_hazardOffset, 0f, _hazardUvScale.x, _hazardUvScale.y);
		}
		if (_hazardInnerCard != null) {
			_hazardInnerCard.gameObject.SetActive(HazardStripes);
			_hazardInnerCard.color = bg;
		}

		string iconKey = EffectiveIconKey;
		Texture2D iconTex = !string.IsNullOrEmpty(iconKey) ? IconRegistry.GetIconTexture(iconKey) : null;
		if (_iconImage != null) {
			_iconImage.texture = iconTex;
			_iconImage.color = fg;
			bool flipExit = EffectiveMode == 4
				&& string.Equals(iconKey, IconRegistry.IsoE001Key, StringComparison.Ordinal)
				&& ConfiguredArrow is ArrowDirection.Right or ArrowDirection.UpRight or ArrowDirection.DownRight;
			_iconImage.uvRect = flipExit ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f);
		}

		Texture2D arrowTex = ConfiguredArrow != ArrowDirection.None ? IconRegistry.GetArrowTexture(ConfiguredArrow) : null;
		if (_arrowImage != null) {
			_arrowImage.texture = arrowTex;
			_arrowImage.color = fg;
		}

		int mode = EffectiveMode;
		bool hasIcon = iconTex != null;
		bool hasText = !string.IsNullOrWhiteSpace(ConfiguredText);
		bool hasArrow = mode == 4 && arrowTex != null;
		bool isWide = _viewportLayout == ScreenAspectLayout.Wide;
		bool isTall = _viewportLayout == ScreenAspectLayout.Tall;
		float inset = HazardStripes ? 0.16f : 0.12f;
		float padX = HazardStripes ? 32f : 18f;
		float padY = HazardStripes ? 30f : 16f;

		if (_messageLabel != null) {
			_messageLabel.text = ConfiguredText ?? string.Empty;
			_messageLabel.color = fg;
			_messageLabel.alignment = TextAlignmentOptions.Center;
		}

		if (hasArrow) {
			ApplyArrowLayout(hasIcon, hasText, isWide, isTall, inset, padX, padY);
		} else if ((mode == 3 || mode == 4) && hasIcon && hasText) {
			ApplyIconTextLayout(isWide, inset, padX, padY);
		} else {
			SetSlotAnchors(_iconSlotRect, inset, inset, 1f - inset, 1f - inset);
			SetSlotAnchors(_arrowSlotRect, inset, inset, 1f - inset, 1f - inset);
			if (_messageLabel != null) {
				UiPrimitives.StretchFull(_messageLabel.rectTransform, paddingX: padX, paddingY: padY);
			}
		}

		_cycleTime = 0f;
	}

	private void ApplyIconTextLayout(bool isWide, float inset, float padX, float padY) {
		if (isWide) {
			SetSlotAnchors(_iconSlotRect, inset * 0.6f, inset, 0.36f, 1f - inset);
			if (_messageLabel != null) {
				_messageLabel.alignment = TextAlignmentOptions.MidlineLeft;
				SetMessageRect(0.37f, 0f, 1f, 1f, 8f, padY, -padX, -padY);
			}
		} else {
			SetSlotAnchors(_iconSlotRect, inset, 0.46f, 1f - inset, 1f - inset * 0.7f);
			if (_messageLabel != null) {
				_messageLabel.alignment = TextAlignmentOptions.Center;
				SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
			}
		}
	}

	private void ApplyArrowLayout(bool hasIcon, bool hasText, bool isWide, bool isTall, float inset, float padX, float padY) {
		bool arrowOnLeft = ConfiguredArrow is ArrowDirection.Left or ArrowDirection.UpLeft or ArrowDirection.DownLeft;
		bool arrowOnTop = ConfiguredArrow is ArrowDirection.Up or ArrowDirection.UpLeft or ArrowDirection.UpRight;

		if (!hasIcon && !hasText) {
			SetSlotAnchors(_arrowSlotRect, inset, inset, 1f - inset, 1f - inset);
			return;
		}

		if (isWide) {
			float edge = HazardStripes ? 0.08f : 0.05f;
			if (hasIcon && hasText) {
				if (arrowOnLeft) {
					SetSlotAnchors(_arrowSlotRect, edge, inset, edge + 0.22f, 1f - inset);
					SetSlotAnchors(_iconSlotRect, 1f - edge - 0.22f, inset, 1f - edge, 1f - inset);
					if (_messageLabel != null) {
						_messageLabel.alignment = TextAlignmentOptions.MidlineRight;
						SetMessageRect(edge + 0.23f, 0f, 1f - edge - 0.23f, 1f, 6f, padY, -6f, -padY);
					}
				} else {
					SetSlotAnchors(_iconSlotRect, edge, inset, edge + 0.22f, 1f - inset);
					SetSlotAnchors(_arrowSlotRect, 1f - edge - 0.22f, inset, 1f - edge, 1f - inset);
					if (_messageLabel != null) {
						_messageLabel.alignment = TextAlignmentOptions.MidlineLeft;
						SetMessageRect(edge + 0.23f, 0f, 1f - edge - 0.23f, 1f, 6f, padY, -6f, -padY);
					}
				}
			} else if (hasText) {
				if (arrowOnLeft) {
					SetSlotAnchors(_arrowSlotRect, edge, inset, 0.34f, 1f - inset);
					if (_messageLabel != null) {
						_messageLabel.alignment = TextAlignmentOptions.MidlineLeft;
						SetMessageRect(0.35f, 0f, 1f, 1f, 8f, padY, -padX, -padY);
					}
				} else {
					SetSlotAnchors(_arrowSlotRect, 0.66f, inset, 1f - edge, 1f - inset);
					if (_messageLabel != null) {
						_messageLabel.alignment = TextAlignmentOptions.MidlineRight;
						SetMessageRect(0f, 0f, 0.65f, 1f, padX, padY, -8f, -padY);
					}
				}
			} else {
				if (arrowOnLeft) {
					SetSlotAnchors(_arrowSlotRect, edge, inset, 0.48f, 1f - inset);
					SetSlotAnchors(_iconSlotRect, 0.52f, inset, 1f - edge, 1f - inset);
				} else {
					SetSlotAnchors(_iconSlotRect, edge, inset, 0.48f, 1f - inset);
					SetSlotAnchors(_arrowSlotRect, 0.52f, inset, 1f - edge, 1f - inset);
				}
			}
			return;
		}

		if (isTall) {
			float vEdge = HazardStripes ? 0.08f : 0.06f;
			if (hasIcon && hasText) {
				if (arrowOnTop) {
					SetSlotAnchors(_arrowSlotRect, inset, 0.68f, 1f - inset, 1f - vEdge);
					SetSlotAnchors(_iconSlotRect, inset, 0.34f, 1f - inset, 0.66f);
					SetMessageRect(0f, 0f, 1f, 0.32f, padX, padY, -padX, -4f);
				} else {
					SetSlotAnchors(_iconSlotRect, inset, 0.68f, 1f - inset, 1f - vEdge);
					SetMessageRect(0f, 0.34f, 1f, 0.66f, padX, 4f, -padX, -4f);
					SetSlotAnchors(_arrowSlotRect, inset, vEdge, 1f - inset, 0.32f);
				}
			} else if (hasText) {
				if (arrowOnTop) {
					SetSlotAnchors(_arrowSlotRect, inset, 0.46f, 1f - inset, 1f - vEdge);
					SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
				} else {
					SetMessageRect(0f, 0.56f, 1f, 1f, padX, 4f, -padX, -padY);
					SetSlotAnchors(_arrowSlotRect, inset, vEdge, 1f - inset, 0.54f);
				}
			} else {
				if (arrowOnTop) {
					SetSlotAnchors(_arrowSlotRect, inset, 0.52f, 1f - inset, 1f - vEdge);
					SetSlotAnchors(_iconSlotRect, inset, vEdge, 1f - inset, 0.48f);
				} else {
					SetSlotAnchors(_iconSlotRect, inset, 0.52f, 1f - inset, 1f - vEdge);
					SetSlotAnchors(_arrowSlotRect, inset, vEdge, 1f - inset, 0.48f);
				}
			}
			return;
		}

		// Square (1x1): Icon + Arrow side-by-side on top half, text across bottom half
		float sidePad = inset * 0.6f;
		float topMax = 1f - inset * 0.7f;
		if (hasIcon && hasText) {
			if (arrowOnLeft) {
				SetSlotAnchors(_arrowSlotRect, sidePad, 0.46f, 0.48f, topMax);
				SetSlotAnchors(_iconSlotRect, 0.52f, 0.46f, 1f - sidePad, topMax);
			} else {
				SetSlotAnchors(_iconSlotRect, sidePad, 0.46f, 0.48f, topMax);
				SetSlotAnchors(_arrowSlotRect, 0.52f, 0.46f, 1f - sidePad, topMax);
			}
			SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
		} else if (hasText) {
			SetSlotAnchors(_arrowSlotRect, inset, 0.46f, 1f - inset, topMax);
			SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
		} else {
			if (arrowOnLeft) {
				SetSlotAnchors(_arrowSlotRect, sidePad, inset, 0.48f, 1f - inset);
				SetSlotAnchors(_iconSlotRect, 0.52f, inset, 1f - sidePad, 1f - inset);
			} else {
				SetSlotAnchors(_iconSlotRect, sidePad, inset, 0.48f, 1f - inset);
				SetSlotAnchors(_arrowSlotRect, 0.52f, inset, 1f - sidePad, 1f - inset);
			}
		}
	}

	private static void SetSlotAnchors(RectTransform slot, float xMin, float yMin, float xMax, float yMax) {
		if (slot == null) return;
		slot.anchorMin = new Vector2(xMin, yMin);
		slot.anchorMax = new Vector2(xMax, yMax);
		slot.offsetMin = Vector2.zero;
		slot.offsetMax = Vector2.zero;
	}

	private void SetMessageRect(float xMin, float yMin, float xMax, float yMax, float padLeft, float padBottom, float padRight, float padTop) {
		if (_messageLabel == null) return;
		RectTransform rt = _messageLabel.rectTransform;
		rt.anchorMin = new Vector2(xMin, yMin);
		rt.anchorMax = new Vector2(xMax, yMax);
		rt.offsetMin = new Vector2(padLeft, padBottom);
		rt.offsetMax = new Vector2(padRight, padTop);
	}

	private void Update() {
		if (_broadcastDirty) {
			_broadcastDirty = false;
			BroadcastConfig();
		}
		if (_visualDirty) {
			_visualDirty = false;
			ApplyStaticAppearance();
		}

		if (!IsScreenVisibleToPlayer()) return;

		if (HazardStripes && _hazardBorder != null) {
			_hazardOffset = (_hazardOffset + Time.deltaTime * HazardScrollSpeed) % 1f;
			_hazardBorder.uvRect = new Rect(_hazardOffset, 0f, _hazardUvScale.x, _hazardUvScale.y);
		}

		int mode = EffectiveMode;
		bool hasIcon = !string.IsNullOrEmpty(EffectiveIconKey) && _iconImage != null && _iconImage.texture != null;
		bool hasText = !string.IsNullOrWhiteSpace(ConfiguredText);
		bool hasArrow = mode == 4 && ConfiguredArrow != ArrowDirection.None && _arrowImage != null && _arrowImage.texture != null;
		Color fg = EffectiveFgColor;

		if (mode == 1 || (mode == 0 && hasIcon && !hasText)) {
			SetIconVisible(hasIcon, fg, 1f);
			SetTextVisible(false, fg);
			SetArrowVisible(false, fg);
			return;
		}
		if (mode == 2 || (mode == 0 && !hasIcon)) {
			SetIconVisible(false, fg, 1f);
			SetTextVisible(hasText, fg);
			SetArrowVisible(false, fg);
			return;
		}
		if (mode == 3) {
			SetIconVisible(hasIcon, fg, 1f);
			SetTextVisible(hasText, fg);
			SetArrowVisible(false, fg);
			return;
		}
		if (mode == 4) {
			SetIconVisible(hasIcon, fg, 1f);
			SetTextVisible(hasText, fg);
			SetArrowVisible(hasArrow, fg);
			return;
		}

		// Normal mode (0) with both icon and text: pulse icon 3 times, then show text
		SetArrowVisible(false, fg);
		float totalCycle = IconPhaseDuration + TextPhaseDuration;
		_cycleTime = (_cycleTime + Time.deltaTime) % totalCycle;

		if (_cycleTime < IconPhaseDuration) {
			float pulsePhase = (_cycleTime % PulseDuration) / PulseDuration;
			float wave = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);
			float alpha = Mathf.Lerp(0.35f, 1f, wave);
			float scale = Mathf.Lerp(0.92f, 1.04f, wave);
			Color pulsed = fg;
			pulsed.a = alpha;
			SetIconVisible(true, pulsed, scale);
			SetTextVisible(false, fg);
		} else {
			SetIconVisible(false, fg, 1f);
			SetTextVisible(true, fg);
		}
	}

	private void SetArrowVisible(bool visible, Color color) {
		if (_arrowImage == null) return;
		if (_arrowImage.gameObject.activeSelf != visible) {
			_arrowImage.gameObject.SetActive(visible);
		}
		if (visible) {
			_arrowImage.color = color;
		}
	}

	private void SetIconVisible(bool visible, Color color, float scale) {
		if (_iconImage == null) return;
		if (_iconImage.gameObject.activeSelf != visible) {
			_iconImage.gameObject.SetActive(visible);
		}
		if (visible) {
			_iconImage.color = color;
			if (_iconRect != null) {
				_iconRect.localScale = new Vector3(scale, scale, 1f);
			}
		}
	}

	private void SetTextVisible(bool visible, Color color) {
		if (_messageLabel == null) return;
		if (_messageLabel.gameObject.activeSelf != visible) {
			_messageLabel.gameObject.SetActive(visible);
		}
		if (visible) {
			_messageLabel.color = color;
		}
	}

	private static Texture2D GetHazardStripeTexture() {
		if (_hazardStripeTexture != null) return _hazardStripeTexture;

		const int size = 64;
		const int stripeCount = 2;
		Color[] pixels = new Color[size * size];
		float period = (float)size / stripeCount;
		float halfPeriod = period * 0.5f;

		for (int y = 0; y < size; y++) {
			for (int x = 0; x < size; x++) {
				float phase = (x + y + 1f) % period;
				float rise = Mathf.Clamp01(phase / 1.2f);
				float fall = Mathf.Clamp01((halfPeriod - phase) / 1.2f);
				pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Min(rise, fall));
			}
		}

		Texture2D tex = new(size, size, TextureFormat.RGBA32, mipChain: false) {
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Repeat,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels(pixels);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		_hazardStripeTexture = tex;
		return tex;
	}
}
