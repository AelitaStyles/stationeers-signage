using System;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Shared layout building blocks for Signage modal windows (SignPickerUI and PicturePickerUI).
/// </summary>
internal static class SignageUiHelpers {
	public static readonly Color SwatchBorderColor = new(0.22f, 0.25f, 0.30f, 1f);
	private static Sprite _searchIconSprite;

	/// <summary>
	/// Attaches a monochrome magnifying-glass icon to the left side of a TMP_InputField
	/// and pads its text viewport so placeholder and typed text clear the icon cleanly.
	/// </summary>
	public static void AttachSearchIcon(TMP_InputField input) {
		if (input == null) return;

		if (input.textViewport != null) {
			Vector2 min = input.textViewport.offsetMin;
			input.textViewport.offsetMin = new Vector2(Mathf.Max(min.x, 30f), min.y);
		}

		GameObject iconGo = new GameObject("SearchIcon", typeof(RectTransform), typeof(Image));
		iconGo.transform.SetParent(input.transform, false);
		RectTransform rt = iconGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 0.5f);
		rt.anchorMax = new Vector2(0f, 0.5f);
		rt.pivot = new Vector2(0f, 0.5f);
		rt.sizeDelta = new Vector2(15f, 15f);
		rt.anchoredPosition = new Vector2(9f, 0f);

		Image img = iconGo.GetComponent<Image>();
		img.sprite = GetSearchIconSprite();
		img.color = UiTheme.TextMuted;
		img.raycastTarget = false;
	}

	private static Sprite GetSearchIconSprite() {
		if (_searchIconSprite != null) return _searchIconSprite;

		const int size = 32;
		Color32[] px = new Color32[size * size];
		// Ring centred at (13, 19) with radius 7.5 and stroke width 2.6; handle from (18.5, 13.5) to (27, 5)
		Vector2 center = new(13f, 19f);
		const float ringRadius = 7.5f;
		const float halfStroke = 1.45f;
		Vector2 hStart = new(18.5f, 13.5f);
		Vector2 hEnd = new(26.8f, 5.2f);
		Vector2 hDir = hEnd - hStart;
		float hLenSq = hDir.sqrMagnitude;

		for (int y = 0; y < size; y++) {
			int row = y * size;
			for (int x = 0; x < size; x++) {
				Vector2 p = new(x + 0.5f, y + 0.5f);
				float ringDist = Mathf.Abs(Vector2.Distance(p, center) - ringRadius);
				float t = Mathf.Clamp01(Vector2.Dot(p - hStart, hDir) / hLenSq);
				float handleDist = Vector2.Distance(p, hStart + hDir * t);
				float d = Mathf.Min(ringDist, handleDist);
				float cov = Mathf.Clamp01(halfStroke + 0.7f - d);
				byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255);
				px[row + x] = new Color32(255, 255, 255, a);
			}
		}

		Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false) {
			name = "Signage_SearchIcon",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		tex.SetPixels32(px);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		_searchIconSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
		return _searchIconSprite;
	}

	/// <summary>
	/// Creates a non-expanding vertical section container with consistent spacing.
	/// </summary>
	public static GameObject CreateSection(Transform parent, string name, float spacing = 5f) {
		GameObject go = CreateVerticalContainer(parent, name, spacing);
		go.GetComponent<LayoutElement>().flexibleHeight = 0f;
		return go;
	}

	/// <summary>
	/// Creates a flexible vertical pane that fills remaining modal height.
	/// </summary>
	public static GameObject CreateFlexPane(Transform parent, string name, float spacing = 8f) {
		GameObject go = CreateVerticalContainer(parent, name, spacing);
		LayoutElement le = go.GetComponent<LayoutElement>();
		le.flexibleHeight = 1f;
		le.flexibleWidth = 1f;
		return go;
	}

	/// <summary>
	/// Adds a flexible horizontal spacer inside a row layout.
	/// </summary>
	public static void AddFlexSpacer(Transform rowParent, string name = "Spacer") {
		GameObject spacer = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
		spacer.transform.SetParent(rowParent, false);
		spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;
	}

	/// <summary>
	/// Creates a recessed dark panel using Stationeers' sliced UiAssets.RecessedSurface sprite.
	/// </summary>
	public static GameObject CreateRecessedBox(Transform parent, string name, float minHeight, bool flexibleHeight) {
		GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		go.transform.SetParent(parent, false);
		Image bg = go.GetComponent<Image>();
		bg.sprite = UiAssets.RecessedSurface;
		bg.type = Image.Type.Sliced;
		bg.color = Color.white;

		LayoutElement le = go.GetComponent<LayoutElement>();
		le.minHeight = minHeight;
		if (!flexibleHeight) {
			le.preferredHeight = minHeight;
			le.flexibleHeight = 0f;
		} else {
			le.flexibleHeight = 1f;
			le.flexibleWidth = 1f;
		}
		return go;
	}

	/// <summary>
	/// Creates a centred, non-raycasted status/empty-state label stretched across parent with padding.
	/// </summary>
	public static TextMeshProUGUI CreateCenteredOverlayLabel(Transform parent, string text, float padX = 20f, float padY = 12f) {
		TextMeshProUGUI label = UiPrimitives.CreateLabel(parent, text, 13f, UiTheme.TextMuted);
		label.alignment = TextAlignmentOptions.Center;
		label.raycastTarget = false;
		RectTransform rt = label.GetComponent<RectTransform>();
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = new Vector2(padX, padY);
		rt.offsetMax = new Vector2(-padX, -padY);
		return label;
	}

	/// <summary>
	/// Creates a standard Cancel / Confirm modal footer row and returns the Confirm button.
	/// </summary>
	public static Button CreateCancelConfirmFooter(Transform parent, Action onCancel, Action onConfirm) {
		GameObject footer = ModalBuilder.CreateRow(parent, "Footer", 38f, 12f);
		ButtonBuilder.Create(footer.transform, "Cancel", onCancel, height: 36f, width: 150f);
		AddFlexSpacer(footer.transform, "FooterSpacer");
		return ButtonBuilder.Create(footer.transform, "Confirm", onConfirm, height: 36f, width: 150f);
	}

	/// <summary>
	/// Creates a colour swatch button with an inset fill and returns its highlightable outer border Image.
	/// </summary>
	public static Image CreateColorSwatchButton(Transform parent, Color swatchColor, Action onClick) {
		GameObject go = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
		go.transform.SetParent(parent, false);
		LayoutElement le = go.GetComponent<LayoutElement>();
		le.preferredHeight = 26f;
		le.minWidth = 24f;
		le.flexibleWidth = 1f;

		Image border = go.GetComponent<Image>();
		border.color = SwatchBorderColor;

		GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
		fillGo.transform.SetParent(go.transform, false);
		RectTransform fillRt = fillGo.GetComponent<RectTransform>();
		fillRt.anchorMin = Vector2.zero;
		fillRt.anchorMax = Vector2.one;
		fillRt.offsetMin = new Vector2(2f, 2f);
		fillRt.offsetMax = new Vector2(-2f, -2f);
		Image fill = fillGo.GetComponent<Image>();
		fill.color = swatchColor;
		fill.raycastTarget = false;

		Button btn = go.GetComponent<Button>();
		btn.targetGraphic = border;
		if (onClick != null) {
			btn.onClick.AddListener(() => onClick());
		}
		return border;
	}

	private static GameObject CreateVerticalContainer(Transform parent, string name, float spacing) {
		GameObject go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
		go.transform.SetParent(parent, false);
		VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
		vlg.spacing = spacing;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = true;
		vlg.childForceExpandHeight = false;
		return go;
	}
}
