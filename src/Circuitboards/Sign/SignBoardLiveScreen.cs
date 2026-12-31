// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.Circuitboards;

/// <summary>
/// Builds, lays out, and animates the live WorldSpace screen for <see cref="SignCircuitboard"/>.
/// </summary>
internal sealed class SignBoardLiveScreen {
	private const float PulseCount = 3f;
	private const float PulseDuration = 0.85f;
	private const float IconPhaseDuration = PulseCount * PulseDuration; // 2.55 s
	private const float TextPhaseDuration = 3.5f;
	private const float HazardBorderThickness = 18f;
	private const float HazardScrollSpeed = 0.55f;

	private Image _mainBg;
	private UnityEngine.UI.Mask _stageMask;
	private RawImage _hazardBorder;
	private Image _hazardInnerCard;
	private RectTransform _iconSlotRect;
	private RawImage _iconImage;
	private RectTransform _iconRect;
	private RectTransform _arrowSlotRect;
	private RawImage _arrowImage;
	private TextMeshProUGUI _messageLabel;

	private Vector2 _hazardUvScale = new(5f, 5f);
	private ScreenAspectLayout _viewportLayout = ScreenAspectLayout.Square;
	private float _cycleTime;
	private float _hazardOffset;

	/// <summary>Destroys cached static GPU textures and sprites on plugin teardown.</summary>
	public static void ClearStaticResources() => SignBoardStaticAssets.Clear();

	/// <summary>Builds all live screen widgets inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport, Color bg, Color fg, bool hazardStripes, string text) {
		var (stage, stageBg) = ScreenBuilder.CreateRoundedSurface(viewport, bg, "Stage");
		_mainBg = stageBg;

		_stageMask = stage.gameObject.AddComponent<UnityEngine.UI.Mask>();
		_stageMask.showMaskGraphic = true;
		_stageMask.enabled = hazardStripes;

		GameObject hazardGo = UiPrimitives.CreateChild(stage, "HazardStripes", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(hazardGo.GetComponent<RectTransform>());
		_hazardBorder = hazardGo.GetComponent<RawImage>();
		_hazardBorder.texture = SignBoardStaticAssets.GetHazardStripeTexture();
		_hazardBorder.uvRect = new Rect(0f, 0f, 5f, 5f);
		_hazardBorder.color = fg;
		_hazardBorder.raycastTarget = false;

		_hazardInnerCard = UiPrimitives.CreateStretchedImage(
			stage, "HazardInner", SignBoardStaticAssets.GetInnerCardSprite(), bg,
			raycastTarget: false, sliced: true,
			offsetMin: new Vector2(HazardBorderThickness, HazardBorderThickness),
			offsetMax: new Vector2(-HazardBorderThickness, -HazardBorderThickness));

		(_iconSlotRect, _iconRect, _iconImage) = UiPrimitives.CreateAspectRawImageSlot(stage, "Icon");
		(_arrowSlotRect, _, _arrowImage) = UiPrimitives.CreateAspectRawImageSlot(stage, "Arrow");
		_arrowImage.gameObject.SetActive(false);

		_messageLabel = UiPrimitives.CreateLabel(stage, text, 48f, fg, FontStyles.Bold);
		_messageLabel.alignment = TextAlignmentOptions.Center;
		_messageLabel.enableWordWrapping = true;
		_messageLabel.enableAutoSizing = true;
		_messageLabel.richText = true;
		_messageLabel.fontSizeMin = 12f;
		_messageLabel.fontSizeMax = 64f;
		_messageLabel.raycastTarget = false;
	}

	/// <summary>Updates aspect classification and hazard stripe UV scale on viewport resize.</summary>
	public void UpdateViewportSize(Vector2 virtualSize, float referenceSize) {
		_viewportLayout = ScreenViewportScaler.ClassifyAspect(virtualSize);
		_hazardUvScale = new Vector2(5f * (virtualSize.x / referenceSize), 5f * (virtualSize.y / referenceSize));
	}

	/// <summary>Reapplies static colours, textures, and slot layout from the board's current state.</summary>
	public void ApplyStaticAppearance(
		Color bg,
		Color fg,
		bool hazardStripes,
		int mode,
		string iconKey,
		ArrowDirection arrow,
		string text
	) {
		ApplyBackdropAndHazard(bg, fg, hazardStripes);
		Texture2D iconTex = ApplyIconAppearance(iconKey, fg, mode, arrow);
		Texture2D arrowTex = ApplyArrowAppearance(arrow, fg);

		if (_messageLabel != null) {
			_messageLabel.color = fg;
			_messageLabel.alignment = TextAlignmentOptions.Center;
		}

		ApplyContentLayout(mode, iconTex != null, !string.IsNullOrWhiteSpace(text), mode == 4 && arrowTex != null, hazardStripes, arrow);
		if (_messageLabel != null) {
			TextAlignmentOptions effectiveAlignment = SignBoardStaticAssets.ResolveAlignment(text, _messageLabel.alignment);
			_messageLabel.alignment = effectiveAlignment;
			_messageLabel.text = SignBoardStaticAssets.FormatMessage(text, effectiveAlignment);
		}
		_cycleTime = 0f;
	}

	/// <summary>Advances hazard border scrolling and pulse/display mode visibility each frame.</summary>
	public void Tick(float deltaTime, bool hazardStripes, int mode, string iconKey, ArrowDirection arrow, string text, Color fg) {
		if (hazardStripes && _hazardBorder != null) {
			_hazardOffset = (_hazardOffset + deltaTime * HazardScrollSpeed) % 1f;
			_hazardBorder.uvRect = new Rect(_hazardOffset, 0f, _hazardUvScale.x, _hazardUvScale.y);
		}

		bool hasIcon = !string.IsNullOrEmpty(iconKey) && _iconImage != null && _iconImage.texture != null;
		bool hasText = !string.IsNullOrWhiteSpace(text);
		bool hasArrow = mode == 4 && arrow != ArrowDirection.None && _arrowImage != null && _arrowImage.texture != null;

		if (TryApplyStaticModeVisibility(mode, hasIcon, hasText, hasArrow, fg)) {
			return;
		}

		TickPulseCycle(deltaTime, fg);
	}

	private void ApplyBackdropAndHazard(Color bg, Color fg, bool hazardStripes) {
		if (_mainBg != null) _mainBg.color = bg;
		if (_stageMask != null) _stageMask.enabled = hazardStripes;
		if (_hazardBorder != null) {
			_hazardBorder.gameObject.SetActive(hazardStripes);
			_hazardBorder.color = fg;
			_hazardBorder.uvRect = new Rect(_hazardOffset, 0f, _hazardUvScale.x, _hazardUvScale.y);
		}
		if (_hazardInnerCard != null) {
			_hazardInnerCard.gameObject.SetActive(hazardStripes);
			_hazardInnerCard.color = bg;
		}
	}

	private Texture2D ApplyIconAppearance(string iconKey, Color fg, int mode, ArrowDirection arrow) {
		Texture2D iconTex = !string.IsNullOrEmpty(iconKey) ? IconRegistry.GetIconTexture(iconKey) : null;
		if (_iconImage != null) {
			_iconImage.texture = iconTex;
			_iconImage.color = fg;
			bool flipExit = mode == 4
				&& string.Equals(iconKey, IconRegistry.IsoE001Key, StringComparison.Ordinal)
				&& arrow is ArrowDirection.Right or ArrowDirection.UpRight or ArrowDirection.DownRight;
			_iconImage.uvRect = flipExit ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f);
		}
		return iconTex;
	}

	private Texture2D ApplyArrowAppearance(ArrowDirection arrow, Color fg) {
		Texture2D arrowTex = arrow != ArrowDirection.None ? IconRegistry.GetArrowTexture(arrow) : null;
		if (_arrowImage != null) {
			_arrowImage.texture = arrowTex;
			_arrowImage.color = fg;
		}
		return arrowTex;
	}

	private void ApplyContentLayout(int mode, bool hasIcon, bool hasText, bool hasArrow, bool hazardStripes, ArrowDirection arrow) {
		float inset = hazardStripes ? 0.16f : 0.12f;
		float padX = hazardStripes ? 32f : 18f;
		float padY = hazardStripes ? 30f : 16f;

		if (hasArrow) {
			ApplyArrowLayout(hasIcon, hasText, hazardStripes, arrow, inset, padX, padY);
		} else if ((mode == 3 || mode == 4) && hasIcon && hasText) {
			ApplyIconTextLayout(_viewportLayout == ScreenAspectLayout.Wide, inset, padX, padY);
		} else {
			SetSlotAnchors(_iconSlotRect, inset, inset, 1f - inset, 1f - inset);
			SetSlotAnchors(_arrowSlotRect, inset, inset, 1f - inset, 1f - inset);
			if (_messageLabel != null) {
				UiPrimitives.StretchFull(_messageLabel.rectTransform, paddingX: padX, paddingY: padY);
			}
		}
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

	private void ApplyArrowLayout(bool hasIcon, bool hasText, bool hazardStripes, ArrowDirection arrow, float inset, float padX, float padY) {
		if (!hasIcon && !hasText) {
			SetSlotAnchors(_arrowSlotRect, inset, inset, 1f - inset, 1f - inset);
			return;
		}

		bool arrowOnLeft = arrow is ArrowDirection.Left or ArrowDirection.UpLeft or ArrowDirection.DownLeft;
		bool arrowOnTop = arrow is ArrowDirection.Up or ArrowDirection.UpLeft or ArrowDirection.UpRight;

		if (_viewportLayout == ScreenAspectLayout.Wide) {
			ApplyWideArrowLayout(hasIcon, hasText, arrowOnLeft, hazardStripes, inset, padX, padY);
		} else if (_viewportLayout == ScreenAspectLayout.Tall) {
			ApplyTallArrowLayout(hasIcon, hasText, arrowOnTop, hazardStripes, inset, padX, padY);
		} else {
			ApplySquareArrowLayout(hasIcon, hasText, arrowOnLeft, inset, padX, padY);
		}
	}

	private void ApplyWideArrowLayout(bool hasIcon, bool hasText, bool arrowOnLeft, bool hazardStripes, float inset, float padX, float padY) {
		float edge = hazardStripes ? 0.08f : 0.05f;
		if (hasIcon && hasText) {
			ApplyWideIconArrowTextLayout(arrowOnLeft, edge, inset, padY);
		} else if (hasText) {
			ApplyWideArrowTextLayout(arrowOnLeft, edge, inset, padX, padY);
		} else {
			SetSlotAnchors(arrowOnLeft ? _arrowSlotRect : _iconSlotRect, edge, inset, 0.48f, 1f - inset);
			SetSlotAnchors(arrowOnLeft ? _iconSlotRect : _arrowSlotRect, 0.52f, inset, 1f - edge, 1f - inset);
		}
	}

	private void ApplyWideIconArrowTextLayout(bool arrowOnLeft, float edge, float inset, float padY) {
		SetSlotAnchors(arrowOnLeft ? _arrowSlotRect : _iconSlotRect, edge, inset, edge + 0.22f, 1f - inset);
		SetSlotAnchors(arrowOnLeft ? _iconSlotRect : _arrowSlotRect, 1f - edge - 0.22f, inset, 1f - edge, 1f - inset);
		if (_messageLabel != null) {
			_messageLabel.alignment = arrowOnLeft ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
			SetMessageRect(edge + 0.23f, 0f, 1f - edge - 0.23f, 1f, 6f, padY, -6f, -padY);
		}
	}

	private void ApplyWideArrowTextLayout(bool arrowOnLeft, float edge, float inset, float padX, float padY) {
		if (arrowOnLeft) {
			SetSlotAnchors(_arrowSlotRect, edge, inset, 0.34f, 1f - inset);
			if (_messageLabel != null) {
				_messageLabel.alignment = TextAlignmentOptions.MidlineLeft;
				SetMessageRect(0.35f, 0f, 1f, 1f, 8f, padY, -padX, -padY);
			}
			return;
		}
		SetSlotAnchors(_arrowSlotRect, 0.66f, inset, 1f - edge, 1f - inset);
		if (_messageLabel != null) {
			_messageLabel.alignment = TextAlignmentOptions.MidlineRight;
			SetMessageRect(0f, 0f, 0.65f, 1f, padX, padY, -8f, -padY);
		}
	}

	private void ApplyTallArrowLayout(bool hasIcon, bool hasText, bool arrowOnTop, bool hazardStripes, float inset, float padX, float padY) {
		float vEdge = hazardStripes ? 0.08f : 0.06f;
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
			SetSlotAnchors(arrowOnTop ? _arrowSlotRect : _iconSlotRect, inset, 0.52f, 1f - inset, 1f - vEdge);
			SetSlotAnchors(arrowOnTop ? _iconSlotRect : _arrowSlotRect, inset, vEdge, 1f - inset, 0.48f);
		}
	}

	private void ApplySquareArrowLayout(bool hasIcon, bool hasText, bool arrowOnLeft, float inset, float padX, float padY) {
		float sidePad = inset * 0.6f;
		float topMax = 1f - inset * 0.7f;
		if (hasIcon && hasText) {
			SetSlotAnchors(arrowOnLeft ? _arrowSlotRect : _iconSlotRect, sidePad, 0.46f, 0.48f, topMax);
			SetSlotAnchors(arrowOnLeft ? _iconSlotRect : _arrowSlotRect, 0.52f, 0.46f, 1f - sidePad, topMax);
			SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
		} else if (hasText) {
			SetSlotAnchors(_arrowSlotRect, inset, 0.46f, 1f - inset, topMax);
			SetMessageRect(0f, 0f, 1f, 0.44f, padX, padY, -padX, -4f);
		} else {
			SetSlotAnchors(arrowOnLeft ? _arrowSlotRect : _iconSlotRect, sidePad, inset, 0.48f, 1f - inset);
			SetSlotAnchors(arrowOnLeft ? _iconSlotRect : _arrowSlotRect, 0.52f, inset, 1f - sidePad, 1f - inset);
		}
	}

	private bool TryApplyStaticModeVisibility(int mode, bool hasIcon, bool hasText, bool hasArrow, Color fg) {
		if (mode == 1 || (mode == 0 && hasIcon && !hasText)) {
			SetLayerVisibility(hasIcon, false, false, fg);
			return true;
		}
		if (mode == 2 || (mode == 0 && !hasIcon)) {
			SetLayerVisibility(false, hasText, false, fg);
			return true;
		}
		if (mode == 3) {
			SetLayerVisibility(hasIcon, hasText, false, fg);
			return true;
		}
		if (mode == 4) {
			SetLayerVisibility(hasIcon, hasText, hasArrow, fg);
			return true;
		}
		return false;
	}

	private void SetLayerVisibility(bool showIcon, bool showText, bool showArrow, Color fg) {
		SetIconVisible(showIcon, fg, 1f);
		SetTextVisible(showText, fg);
		SetArrowVisible(showArrow, fg);
	}

	private void TickPulseCycle(float deltaTime, Color fg) {
		SetArrowVisible(false, fg);
		float totalCycle = IconPhaseDuration + TextPhaseDuration;
		_cycleTime = (_cycleTime + deltaTime) % totalCycle;

		if (_cycleTime < IconPhaseDuration) {
			float pulsePhase = (_cycleTime % PulseDuration) / PulseDuration;
			float wave = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);
			Color pulsed = fg;
			pulsed.a = Mathf.Lerp(0.35f, 1f, wave);
			SetIconVisible(true, pulsed, Mathf.Lerp(0.92f, 1.04f, wave));
			SetTextVisible(false, fg);
		} else {
			SetIconVisible(false, fg, 1f);
			SetTextVisible(true, fg);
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

	private void SetArrowVisible(bool visible, Color color) {
		if (_arrowImage == null) return;
		if (_arrowImage.gameObject.activeSelf != visible) _arrowImage.gameObject.SetActive(visible);
		if (visible) _arrowImage.color = color;
	}

	private void SetIconVisible(bool visible, Color color, float scale) {
		if (_iconImage == null) return;
		if (_iconImage.gameObject.activeSelf != visible) _iconImage.gameObject.SetActive(visible);
		if (visible) {
			_iconImage.color = color;
			if (_iconRect != null) _iconRect.localScale = new Vector3(scale, scale, 1f);
		}
	}

	private void SetTextVisible(bool visible, Color color) {
		if (_messageLabel == null) return;
		if (_messageLabel.gameObject.activeSelf != visible) _messageLabel.gameObject.SetActive(visible);
		if (visible) _messageLabel.color = color;
	}
}

/// <summary>Caches procedural inner card sprites and diagonal hazard stripe textures for <see cref="SignBoardLiveScreen"/>.</summary>
internal static class SignBoardStaticAssets {
	private static Texture2D _hazardStripeTexture;
	private static Sprite _innerCardSprite;

	/// <summary>Resolves smart Markdown alignment for sign board copy.</summary>
	internal static TextAlignmentOptions ResolveAlignment(string text, TextAlignmentOptions baseAlignment) =>
		SignMarkdown.ResolveDisplayAlignment(text, baseAlignment);

	/// <summary>Formats Markdown-lite sign board copy into TMP rich text matching <paramref name="alignment"/>.</summary>
	internal static string FormatMessage(string text, TextAlignmentOptions alignment) =>
		SignMarkdown.FormatForDisplay(text, alignment);

	/// <summary>Destroys cached hazard stripe and inner card GPU assets.</summary>
	internal static void Clear() {
		if (_hazardStripeTexture != null) {
			Object.Destroy(_hazardStripeTexture);
			_hazardStripeTexture = null;
		}
		if (_innerCardSprite != null) {
			Texture2D tex = _innerCardSprite.texture;
			Object.Destroy(_innerCardSprite);
			if (tex != null) Object.Destroy(tex);
			_innerCardSprite = null;
		}
	}

	/// <summary>Returns the cached rounded inner card sprite used inside hazard borders.</summary>
	internal static Sprite GetInnerCardSprite() {
		if (_innerCardSprite == null) {
			_innerCardSprite = ProceduralSprites.CreateRounded(64, 64, radius: 22, borderWidth: 0, Color.white, Color.clear);
		}
		return _innerCardSprite;
	}

	/// <summary>Returns the cached diagonal scrolling hazard stripe texture.</summary>
	internal static Texture2D GetHazardStripeTexture() {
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
