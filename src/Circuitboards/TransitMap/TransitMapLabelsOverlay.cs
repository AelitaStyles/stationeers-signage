// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Signs;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds station labels, interchange pills, and legend rows on top of the
/// <see cref="TransitMapCircuitboard"/> schematic texture.
/// </summary>
internal static class TransitMapLabelsOverlay {
	/// <summary>Creates a multi-line network station label with drop shadow at normalised coordinates.</summary>
	public static void CreateStationLabel(RectTransform labelOverlay, string text, float normX, float normY) =>
		TransitMapNetworkOverlay.CreateStationLabel(labelOverlay, text, normX, normY);

	/// <summary>Adds a single line legend row with colour dot and terminus summary.</summary>
	public static void BuildLegendRow(
		Transform legendList,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) => TransitMapNetworkOverlay.BuildLegendRow(legendList, chain, nodes);

	/// <summary>Creates a vertical single-line diagram stop label with optional interchange pills.</summary>
	public static void CreateVerticalLineStopLabel(
		RectTransform labelOverlay,
		string label,
		Vector2 norm,
		bool isCurrent,
		Color lineColor,
		List<TransitMapCircuitboard.LineConfig> otherLines,
		int totalStops
	) {
		float fontSize = ResolveVerticalStopFontSize(totalStops);
		float rowH = fontSize + 10f;

		GameObject rowGo = UiPrimitives.CreateChild(labelOverlay, $"VStop_{label}", typeof(RectTransform), typeof(HorizontalLayoutGroup));
		RectTransform rt = rowGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(norm.x + 0.065f, norm.y);
		rt.anchorMax = new Vector2(0.98f, norm.y);
		rt.pivot = new Vector2(0f, 0.5f);
		rt.sizeDelta = new Vector2(0f, rowH);
		rt.anchoredPosition = Vector2.zero;

		HorizontalLayoutGroup hlg = rowGo.GetComponent<HorizontalLayoutGroup>();
		hlg.spacing = 6f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		CreateStopNameBadge(rowGo.transform, label, fontSize, isCurrent, lineColor);
		if (otherLines != null) {
			for (int i = 0; i < otherLines.Count && i < 3; i++) {
				CreateInterchangePill(rowGo.transform, otherLines[i], compact: false);
			}
		}
	}

	/// <summary>Creates a horizontal single-line diagram stop label above or below the rail line.</summary>
	public static void CreateHorizontalLineStopLabel(
		RectTransform labelOverlay,
		string label,
		Vector2 norm,
		bool above,
		bool isCurrent,
		Color lineColor,
		List<TransitMapCircuitboard.LineConfig> otherLines
	) {
		GameObject colGo = UiPrimitives.CreateChild(labelOverlay, $"HStop_{label}", typeof(RectTransform), typeof(VerticalLayoutGroup));
		RectTransform rt = colGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(norm.x, above ? 0.57f : 0.06f);
		rt.anchorMax = new Vector2(norm.x, above ? 0.94f : 0.43f);
		rt.pivot = new Vector2(0.5f, above ? 0f : 1f);
		rt.sizeDelta = new Vector2(150f, 0f);
		rt.anchoredPosition = Vector2.zero;

		VerticalLayoutGroup vlg = colGo.GetComponent<VerticalLayoutGroup>();
		vlg.spacing = 3f;
		vlg.childAlignment = above ? TextAnchor.LowerCenter : TextAnchor.UpperCenter;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		bool hasOthers = otherLines != null && otherLines.Count > 0;
		if (above && hasOthers) CreateInterchangePillStrip(colGo.transform, otherLines);
		CreateStopNameBadge(colGo.transform, label, 13.5f, isCurrent, lineColor);
		if (!above && hasOthers) CreateInterchangePillStrip(colGo.transform, otherLines);
	}

	private static float ResolveVerticalStopFontSize(int totalStops) {
		if (totalStops <= 7) return 18f;
		return totalStops <= 12 ? 15f : 12.5f;
	}

	private static void CreateStopNameBadge(Transform parent, string label, float fontSize, bool isCurrent, Color lineColor) {
		if (!isCurrent) {
			TextMeshProUGUI txt = UiPrimitives.CreateLabel(parent, label, fontSize, ScreenTheme.TextPrimary, FontStyles.Bold);
			txt.enableWordWrapping = false;
			txt.overflowMode = TextOverflowModes.Ellipsis;
			txt.raycastTarget = false;
			return;
		}

		GameObject pillGo = UiPrimitives.CreateChild(parent, "CurrentPill", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
		Image bg = pillGo.GetComponent<Image>();
		bg.sprite = ScreenAssets.PillFill;
		bg.type = Image.Type.Sliced;
		bg.color = lineColor;
		bg.raycastTarget = false;

		HorizontalLayoutGroup hlg = pillGo.GetComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(8, 8, 2, 2);
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;

		ContentSizeFitter csf = pillGo.GetComponent<ContentSizeFitter>();
		csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		TextMeshProUGUI pillTxt = UiPrimitives.CreateLabel(pillGo.transform, label, fontSize, ScreenTheme.GetContrastTextColor(lineColor), FontStyles.Bold);
		pillTxt.enableWordWrapping = false;
		pillTxt.overflowMode = TextOverflowModes.Ellipsis;
		pillTxt.raycastTarget = false;
	}

	private static void CreateInterchangePillStrip(Transform parent, List<TransitMapCircuitboard.LineConfig> otherLines) {
		GameObject stripGo = UiPrimitives.CreateChild(parent, "Interchanges", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
		HorizontalLayoutGroup hlg = stripGo.GetComponent<HorizontalLayoutGroup>();
		hlg.spacing = 4f;
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		ContentSizeFitter csf = stripGo.GetComponent<ContentSizeFitter>();
		csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		for (int i = 0; i < otherLines.Count && i < 3; i++) {
			CreateInterchangePill(stripGo.transform, otherLines[i], compact: true);
		}
	}

	private static void CreateInterchangePill(Transform parent, TransitMapCircuitboard.LineConfig line, bool compact) {
		Color c = TransitPalette.GetColor(line.ColorIndex);
		GameObject pillGo = UiPrimitives.CreateChild(parent, $"Xfer_{line.RouteId}", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
		Image bg = pillGo.GetComponent<Image>();
		bg.sprite = ScreenAssets.PillFill;
		bg.type = Image.Type.Sliced;
		bg.color = c;
		bg.raycastTarget = false;

		HorizontalLayoutGroup hlg = pillGo.GetComponent<HorizontalLayoutGroup>();
		hlg.padding = compact ? new RectOffset(5, 5, 1, 1) : new RectOffset(6, 6, 2, 2);
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;

		ContentSizeFitter csf = pillGo.GetComponent<ContentSizeFitter>();
		csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		string name = !string.IsNullOrWhiteSpace(line.Name) ? line.Name : "Line";
		TextMeshProUGUI txt = UiPrimitives.CreateLabel(pillGo.transform, name, compact ? 9.5f : 11f, ScreenTheme.GetContrastTextColor(c), FontStyles.Bold);
		txt.enableWordWrapping = false;
		txt.overflowMode = TextOverflowModes.Ellipsis;
		txt.raycastTarget = false;
	}
}

/// <summary>Builds multi-line network station labels and legend rows for <see cref="TransitMapCircuitboard"/>.</summary>
internal static class TransitMapNetworkOverlay {
	/// <summary>Creates a drop-shadowed uppercase station label anchored at normalised schematic coordinates.</summary>
	internal static void CreateStationLabel(RectTransform labelOverlay, string text, float normX, float normY) {
		if (labelOverlay == null || string.IsNullOrWhiteSpace(text)) return;
		bool placeBelow = normY < 0.32f;
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(labelOverlay, text.ToUpperInvariant(), 13f, Color.white, FontStyles.Bold);
		lbl.alignment = placeBelow ? TextAlignmentOptions.Top : TextAlignmentOptions.Bottom;
		lbl.characterSpacing = 0.4f;
		lbl.lineSpacing = -4f;
		lbl.enableWordWrapping = true;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;
		RectTransform rt = lbl.rectTransform;
		rt.anchorMin = new Vector2(normX, normY);
		rt.anchorMax = new Vector2(normX, normY);
		rt.pivot = new Vector2(0.5f, placeBelow ? 1f : 0f);
		rt.anchoredPosition = new Vector2(0f, placeBelow ? -16f : 16f);
		rt.sizeDelta = new Vector2(180f, 36f);

		Shadow drop = lbl.gameObject.AddComponent<Shadow>();
		drop.effectColor = new Color(0f, 0f, 0f, 0.85f);
		drop.effectDistance = new Vector2(1f, -1f);
	}

	/// <summary>Adds a colour-coded line entry to the floating transit map legend card.</summary>
	internal static void BuildLegendRow(
		Transform legendList,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) {
		GameObject row = UiPrimitives.CreateChild(
			legendList, $"Leg_{chain.Config.RouteId}",
			typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
		UiPrimitives.ConfigureHorizontalLayout(row.GetComponent<HorizontalLayoutGroup>(), spacing: 8f, alignment: TextAnchor.MiddleLeft);
		UiPrimitives.SetFixedHeight(row.GetComponent<LayoutElement>(), 20f, flexibleWidth: 0f);

		GameObject dotGo = UiPrimitives.CreateChild(row.transform, "Dot", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(dotGo.GetComponent<LayoutElement>(), 13f, 13f);
		Image dotImg = dotGo.GetComponent<Image>();
		dotImg.sprite = ScreenAssets.CircleFill;
		dotImg.color = TransitPalette.GetColor(chain.Config.ColorIndex);
		dotImg.raycastTarget = false;

		string terminusSummary = FormatTerminusSummary(chain, nodes);
		string rich = string.IsNullOrEmpty(terminusSummary)
			? $"<b>{chain.Config.Name}</b>"
			: $"<b>{chain.Config.Name}</b><color=#9498A0>{terminusSummary}</color>";

		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(row.transform, rich, 13f, ScreenTheme.TextPrimary);
		lbl.richText = true;
		lbl.enableWordWrapping = false;
		lbl.raycastTarget = false;
	}

	private static string FormatTerminusSummary(
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) {
		if (chain.NodeKeys.Count < 2
			|| !nodes.TryGetValue(chain.NodeKeys[0], out var firstNode)
			|| !nodes.TryGetValue(chain.NodeKeys[chain.NodeKeys.Count - 1], out var lastNode)) {
			return string.Empty;
		}
		return chain.Looping
			? $"  >  {firstNode.Label} (Loop)"
			: $"  >  {firstNode.Label} - {lastNode.Label}";
	}
}
