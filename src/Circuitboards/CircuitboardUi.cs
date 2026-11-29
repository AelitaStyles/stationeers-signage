// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Shared layout and widget helpers used across Signage's Console circuitboards.
/// </summary>
internal static class CircuitboardUi {
	/// <summary>
	/// Creates a rounded, masked live-screen surface with a vertical layout group.
	/// </summary>
	public static RectTransform CreateMaskedSurface(
		RectTransform viewport,
		Color backgroundColor,
		string name,
		RectOffset padding,
		float spacing
	) {
		var (surface, _) = ScreenBuilder.CreateRoundedSurface(viewport, backgroundColor, name);
		UnityEngine.UI.Mask mask = surface.gameObject.AddComponent<UnityEngine.UI.Mask>();
		mask.showMaskGraphic = true;
		ConfigureVerticalLayout(surface.gameObject.AddComponent<VerticalLayoutGroup>(), padding, spacing);
		return surface;
	}

	/// <summary>
	/// Creates a full-stretch vertical view container inside a stage.
	/// </summary>
	public static GameObject CreateVerticalView(RectTransform parent, string name, RectOffset padding, float spacing) {
		GameObject view = UiPrimitives.CreateChild(parent, name, typeof(RectTransform), typeof(VerticalLayoutGroup));
		UiPrimitives.StretchFull(view.GetComponent<RectTransform>());
		ConfigureVerticalLayout(view.GetComponent<VerticalLayoutGroup>(), padding, spacing);
		return view;
	}

	/// <summary>
	/// Creates a sub-page config header row with a "&lt; Back" button and a bold title label.
	/// </summary>
	public static TextMeshProUGUI CreateSubPageHeader(
		Transform parent,
		string title,
		Action onBack,
		string rowName = "SubPageHeader",
		bool ellipsis = false
	) {
		GameObject header = ScreenBuilder.CreateRow(parent, rowName, height: 32f, spacing: 8f);
		ScreenButtonBuilder.Create(header.transform, "< Back", onBack, height: 30f, width: 78f, ScreenVariant.Neutral);
		TextMeshProUGUI label = UiPrimitives.CreateLabel(header.transform, title, 18f, ScreenTheme.TextPrimary, FontStyles.Bold);
		label.alignment = TextAlignmentOptions.MidlineLeft;
		if (ellipsis) {
			label.overflowMode = TextOverflowModes.Ellipsis;
		}
		label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		return label;
	}

	/// <summary>
	/// Creates a framed 28x28 clickable colour chip aligned with config list row buttons.
	/// </summary>
	public static void CreateFramedColorChip(Transform parent, Color color, bool dimmed, Action onClick) {
		GameObject frame = UiPrimitives.CreateChild(
			parent, "SwatchFrame", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(frame.GetComponent<LayoutElement>(), 28f, 28f);
		Image frameImg = UiPrimitives.ConfigureSlicedImage(
			frame.GetComponent<Image>(), ScreenAssets.FlatFill, ScreenTheme.PanelBorder);

		Button btn = frame.GetComponent<Button>();
		btn.navigation = UiPrimitives.NoNavigation;
		btn.targetGraphic = frameImg;
		btn.onClick.AddListener(() => onClick?.Invoke());

		Color fillColor = dimmed ? new Color(color.r, color.g, color.b, 0.35f) : color;
		UiPrimitives.CreateStretchedImage(
			frame.transform, "Fill", ScreenAssets.FlatFill, fillColor,
			raycastTarget: false, sliced: true, offsetMin: new Vector2(2f, 2f), offsetMax: new Vector2(-2f, -2f));
	}

	/// <summary>
	/// Creates a config list row with an ON/OFF toggle button, a 28x28 colour chip, and a label button.
	/// </summary>
	public static void CreateColoredToggleRow(
		Transform parent,
		string rowName,
		bool isOn,
		Color chipColor,
		string label,
		Action onToggle,
		Action onSelect
	) {
		GameObject row = ScreenBuilder.CreateRow(parent, rowName, height: 30f, spacing: 5f);
		ScreenButtonBuilder.Create(
			row.transform, isOn ? "ON" : "OFF", onToggle,
			height: 28f, width: 46f, isOn ? ScreenVariant.Success : ScreenVariant.Neutral);
		CreateFramedColorChip(row.transform, chipColor, dimmed: !isOn, onSelect);
		ScreenButtonBuilder.Create(row.transform, label, onSelect, height: 28f, width: -1f, ScreenVariant.Neutral);
	}

	private static void ConfigureVerticalLayout(VerticalLayoutGroup layout, RectOffset padding, float spacing) {
		layout.padding = padding;
		layout.spacing = spacing;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = true;
		layout.childForceExpandHeight = false;
	}
}
