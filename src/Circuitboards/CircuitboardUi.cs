// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Shared layout and widget facade delegating to <see cref="ScreenLayoutBuilder"/> across Signage's Console circuitboards.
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
	) => ScreenLayoutBuilder.CreateMaskedSurface(viewport, backgroundColor, name, padding, spacing);

	/// <summary>
	/// Creates a full-stretch vertical view container inside a stage.
	/// </summary>
	public static GameObject CreateVerticalView(RectTransform parent, string name, RectOffset padding, float spacing) =>
		ScreenLayoutBuilder.CreateVerticalView(parent, name, padding, spacing);

	/// <summary>
	/// Creates a sub-page config header row with a "&lt; Back" button and a bold title label.
	/// </summary>
	public static TextMeshProUGUI CreateSubPageHeader(
		Transform parent,
		string title,
		Action onBack,
		string rowName = "SubPageHeader",
		bool ellipsis = false
	) => ScreenLayoutBuilder.CreateSubPageHeader(parent, title, onBack, rowName, ellipsis);

	/// <summary>
	/// Creates a framed 28x28 clickable colour chip aligned with config list row buttons.
	/// </summary>
	public static void CreateFramedColorChip(Transform parent, Color color, bool dimmed, Action onClick) =>
		ScreenLayoutBuilder.CreateFramedColorChip(parent, color, dimmed, onClick);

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
	) => ScreenLayoutBuilder.CreateColoredToggleRow(parent, rowName, isOn, chipColor, label, onToggle, onSelect);
}
