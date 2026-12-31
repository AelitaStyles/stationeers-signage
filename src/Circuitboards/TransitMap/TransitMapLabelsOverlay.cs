// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Stationeers.ScreenKit;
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
	/// <summary>Populates track-aware, mixed-case station labels on a multi-line network map.</summary>
	public static void CreateNetworkLabels(
		RectTransform labelOverlay,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		IReadOnlyList<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos,
		string currentStationKey,
		Vector2 stageSize,
		float stageLineRadius,
		Vector2 legendFootprintPx
	) => TransitMapNetworkLabelBuilder.CreateAll(
		labelOverlay, nodes, activeChains, nodeNormPos, currentStationKey, stageSize, stageLineRadius, legendFootprintPx);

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

		GameObject pillGo = UiPrimitives.CreateChild(parent, "CurrentPill", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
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
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		TextMeshProUGUI pillTxt = UiPrimitives.CreateLabel(pillGo.transform, label, fontSize, ScreenTheme.GetContrastTextColor(lineColor), FontStyles.Bold);
		pillTxt.enableWordWrapping = false;
		pillTxt.overflowMode = TextOverflowModes.Ellipsis;
		pillTxt.raycastTarget = false;
	}

	private static void CreateInterchangePillStrip(Transform parent, List<TransitMapCircuitboard.LineConfig> otherLines) {
		GameObject stripGo = UiPrimitives.CreateChild(parent, "Interchanges", typeof(RectTransform), typeof(HorizontalLayoutGroup));
		HorizontalLayoutGroup hlg = stripGo.GetComponent<HorizontalLayoutGroup>();
		hlg.spacing = 4f;
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		for (int i = 0; i < otherLines.Count && i < 3; i++) {
			CreateInterchangePill(stripGo.transform, otherLines[i], compact: true);
		}
	}

	private static void CreateInterchangePill(Transform parent, TransitMapCircuitboard.LineConfig line, bool compact) {
		Color c = TransitMapColors.GetLineColor(line.ColorIndex);
		GameObject pillGo = UiPrimitives.CreateChild(parent, $"Xfer_{line.RouteId}", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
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
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		string name = !string.IsNullOrWhiteSpace(line.Name) ? line.Name : "Line";
		TextMeshProUGUI txt = UiPrimitives.CreateLabel(pillGo.transform, name, compact ? 9.5f : 11f, ScreenTheme.GetContrastTextColor(c), FontStyles.Bold);
		txt.enableWordWrapping = false;
		txt.overflowMode = TextOverflowModes.Ellipsis;
		txt.raycastTarget = false;
	}
}

/// <summary>
/// Prepares track-aware label inputs for multi-line network maps and dispatches widget creation.
/// </summary>
internal static class TransitMapNetworkLabelBuilder {
	internal static void CreateAll(
		RectTransform labelOverlay,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		IReadOnlyList<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos,
		string currentStationKey,
		Vector2 stageSize,
		float stageLineRadius,
		Vector2 legendFootprintPx
	) {
		if (labelOverlay == null || nodes.Count == 0) return;

		Dictionary<string, int> degrees = CountNodeDegrees(activeChains);
		List<(MapPoint2D a, MapPoint2D b)> segments = TransitMapRenderer.CollectStageSegments(
			activeChains, nodeNormPos, stageSize.x, stageSize.y);
		List<MapLabelInput> inputs = BuildInputs(nodes, nodeNormPos, degrees, currentStationKey, stageSize, stageLineRadius);

		MapRect2D legendRect = legendFootprintPx.x > 0f && legendFootprintPx.y > 0f
			? new MapRect2D(0f, stageSize.y - legendFootprintPx.y - 6f, legendFootprintPx.x + 8f, stageSize.y)
			: default;

		List<MapLabelPlacement> placements = TransitMapLabelPlacer.ComputePlacements(
			inputs, segments, stageSize.x, stageSize.y, legendRect);

		for (int i = 0; i < placements.Count; i++) {
			MapLabelPlacement p = placements[i];
			if (!nodes.TryGetValue(p.Key, out TransitMapRenderer.MapNode node) || !nodeNormPos.TryGetValue(p.Key, out Vector2 norm)) {
				continue;
			}
			bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && p.Key == currentStationKey;
			TransitMapNetworkOverlay.CreateStationLabel(labelOverlay, node, norm, p, isCurrent);
		}
	}

	private static Dictionary<string, int> CountNodeDegrees(IReadOnlyList<TransitMapRenderer.ActiveLineChain> activeChains) {
		Dictionary<string, HashSet<string>> neighbors = new(StringComparer.Ordinal);
		for (int c = 0; c < activeChains.Count; c++) {
			List<(string a, string b)> edges = activeChains[c].Edges;
			for (int i = 0; i < edges.Count; i++) {
				AddNeighbor(neighbors, edges[i].a, edges[i].b);
				AddNeighbor(neighbors, edges[i].b, edges[i].a);
			}
		}

		Dictionary<string, int> degrees = new(neighbors.Count, StringComparer.Ordinal);
		foreach (var kv in neighbors) {
			degrees[kv.Key] = kv.Value.Count;
		}
		return degrees;
	}

	private static void AddNeighbor(Dictionary<string, HashSet<string>> map, string fromKey, string toKey) {
		if (fromKey == toKey) return;
		if (!map.TryGetValue(fromKey, out HashSet<string> set)) {
			set = new HashSet<string>(StringComparer.Ordinal);
			map[fromKey] = set;
		}
		set.Add(toKey);
	}

	private static List<MapLabelInput> BuildInputs(
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<string, Vector2> nodeNormPos,
		Dictionary<string, int> degrees,
		string currentStationKey,
		Vector2 stageSize,
		float stageLineRadius
	) {
		float lineRadius = Mathf.Max(3.5f, stageLineRadius);
		List<MapLabelInput> inputs = new(nodes.Count);
		foreach (var kv in nodes) {
			if (string.IsNullOrWhiteSpace(kv.Value.Label) || !nodeNormPos.TryGetValue(kv.Key, out Vector2 norm)) continue;

			bool isInterchange = kv.Value.RouteIds.Count > 1 || kv.Value.StopCount > 1;
			bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && kv.Key == currentStationKey;
			float radius = lineRadius * (isInterchange ? 2.30f : 1.95f) * (isCurrent ? 1.16f : 1f) + 2f;
			var (estW, estH) = TransitMapLabelPlacer.EstimateLabelSize(kv.Value.Label, isCurrent);
			degrees.TryGetValue(kv.Key, out int degree);

			inputs.Add(new MapLabelInput(
				kv.Key,
				norm.x * stageSize.x,
				norm.y * stageSize.y,
				radius,
				estW,
				estH,
				degree,
				isCurrent));
		}
		return inputs;
	}
}

/// <summary>Builds multi-line network station label widgets at track-aware coordinates.</summary>
internal static class TransitMapNetworkOverlay {
	private const float NetworkFontSize = 13f;

	/// <summary>Creates a mixed-case station label (or subtle current-station pill) anchored at <paramref name="placement"/>.</summary>
	internal static void CreateStationLabel(
		RectTransform labelOverlay,
		TransitMapRenderer.MapNode node,
		Vector2 norm,
		MapLabelPlacement placement,
		bool isCurrent
	) {
		if (labelOverlay == null || string.IsNullOrWhiteSpace(node.Label)) return;

		if (isCurrent) {
			bool isInterchange = node.RouteIds.Count > 1 || node.StopCount > 1;
			Color pillColor = isInterchange ? ScreenTheme.VariantLight : TransitMapColors.GetLineColor(node.PrimaryColorIndex);
			TransitMapCurrentPillBuilder.Create(labelOverlay, node.Label.Trim(), norm, placement, pillColor, NetworkFontSize);
			return;
		}

		string displayText = node.Label.Trim();
		float boxW = Mathf.Max(44f, (placement.Bounds.MaxX - placement.Bounds.MinX) + 10f);
		float boxH = Mathf.Max(20f, (placement.Bounds.MaxY - placement.Bounds.MinY) + 4f);

		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(labelOverlay, displayText, NetworkFontSize, ScreenTheme.TextPrimary, FontStyles.Bold);
		lbl.alignment = ResolveTextAlignment(placement.Side);
		lbl.characterSpacing = 0.2f;
		lbl.lineSpacing = -2f;
		lbl.enableWordWrapping = true;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;

		RectTransform rt = lbl.rectTransform;
		rt.anchorMin = norm;
		rt.anchorMax = norm;
		rt.pivot = new Vector2(placement.PivotX, placement.PivotY);
		rt.anchoredPosition = new Vector2(placement.OffsetX, placement.OffsetY);
		rt.sizeDelta = new Vector2(boxW, boxH);
	}

	private static TextAlignmentOptions ResolveTextAlignment(MapLabelSide side) => side switch {
		MapLabelSide.Right       => TextAlignmentOptions.MidlineLeft,
		MapLabelSide.Left        => TextAlignmentOptions.MidlineRight,
		MapLabelSide.Top         => TextAlignmentOptions.Bottom,
		MapLabelSide.Bottom      => TextAlignmentOptions.Top,
		MapLabelSide.TopRight    => TextAlignmentOptions.BottomLeft,
		MapLabelSide.TopLeft     => TextAlignmentOptions.BottomRight,
		MapLabelSide.BottomRight => TextAlignmentOptions.TopLeft,
		_                        => TextAlignmentOptions.TopRight
	};
}

/// <summary>Builds the compact rounded pill badge for the current station on multi-line network maps.</summary>
internal static class TransitMapCurrentPillBuilder {
	internal static void Create(
		RectTransform labelOverlay,
		string displayText,
		Vector2 norm,
		MapLabelPlacement placement,
		Color pillColor,
		float fontSize
	) {
		float pillHeight = fontSize + 2.5f;
		GameObject rowGo = UiPrimitives.CreateChild(
			labelOverlay, "CurrentStationPill",
			typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
		RectTransform rt = rowGo.GetComponent<RectTransform>();
		rt.anchorMin = norm;
		rt.anchorMax = norm;
		rt.pivot = new Vector2(placement.PivotX, placement.PivotY);
		rt.anchoredPosition = new Vector2(placement.OffsetX, placement.OffsetY);
		rt.sizeDelta = new Vector2(0f, pillHeight);

		HorizontalLayoutGroup rowLayout = rowGo.GetComponent<HorizontalLayoutGroup>();
		rowLayout.childAlignment = TextAnchor.MiddleCenter;
		rowLayout.childControlWidth = true;
		rowLayout.childControlHeight = true;
		rowLayout.childForceExpandWidth = false;
		rowLayout.childForceExpandHeight = true;

		ContentSizeFitter csf = rowGo.GetComponent<ContentSizeFitter>();
		csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		csf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

		GameObject pillGo = UiPrimitives.CreateChild(
			rowGo.transform, "CurrentPill",
			typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
		Image bg = pillGo.GetComponent<Image>();
		bg.sprite = ScreenAssets.PillFill;
		bg.type = Image.Type.Sliced;
		bg.color = pillColor;
		bg.raycastTarget = false;

		HorizontalLayoutGroup hlg = pillGo.GetComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(6, 6, 0, 0);
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		TextMeshProUGUI pillTxt = UiPrimitives.CreateLabel(
			pillGo.transform, displayText, fontSize, ScreenTheme.GetContrastTextColor(pillColor), FontStyles.Bold);
		pillTxt.alignment = TextAlignmentOptions.Center;
		pillTxt.enableWordWrapping = false;
		pillTxt.overflowMode = TextOverflowModes.Overflow;
		pillTxt.raycastTarget = false;
	}
}

/// <summary>Creates the floating top-left legend card frame for <see cref="TransitMapCircuitboard"/>.</summary>
internal static class TransitMapLegendCard {
	/// <summary>Creates the floating top-left line legend card container.</summary>
	internal static GameObject Build(Transform stage) {
		GameObject card = UiPrimitives.CreateChild(
			stage, "LegendCard",
			typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
		RectTransform legendRt = card.GetComponent<RectTransform>();
		legendRt.anchorMin = new Vector2(0f, 1f);
		legendRt.anchorMax = new Vector2(0f, 1f);
		legendRt.pivot = new Vector2(0f, 1f);
		legendRt.anchoredPosition = new Vector2(10f, -10f);
		UiPrimitives.ConfigureSlicedImage(
			card.GetComponent<Image>(), ScreenAssets.DropdownPopup, new Color(0.84f, 0.86f, 0.90f, 0.94f));
		VerticalLayoutGroup legendLayout = card.GetComponent<VerticalLayoutGroup>();
		legendLayout.padding = new RectOffset(12, 14, 8, 8);
		legendLayout.spacing = 4f;
		legendLayout.childControlWidth = true;
		legendLayout.childControlHeight = true;
		legendLayout.childForceExpandWidth = false;
		legendLayout.childForceExpandHeight = false;
		ContentSizeFitter legendFitter = card.GetComponent<ContentSizeFitter>();
		legendFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		legendFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		card.SetActive(false);
		return card;
	}
}

/// <summary>
/// Builds columnar multi-line transit map legend rows (ringed colour dot, aligned line name,
/// chevron arrow, and terminus summary) faithful to the concept art while matching UIKit styling.
/// </summary>
internal static class TransitMapLegendBuilder {
	private const float RowHeight = 22f;
	private const float RowSpacing = 4f;
	private const float DotOuterSize = 16f;
	private const float ChevronSize = 11f;
	private static readonly Color MetaTextColor = Color.Lerp(ScreenTheme.TextMuted, ScreenTheme.TextPrimary, 0.28f);

	/// <summary>Estimates the top-left legend card's pixel footprint and aligned line-name column width.</summary>
	internal static (float widthPx, float heightPx, float nameColWidthPx) EstimateFootprint(
		IReadOnlyList<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) {
		if (activeChains == null || activeChains.Count == 0) {
			return (0f, 0f, 0f);
		}

		int maxNameLen = 6;
		int maxTermLen = 0;
		for (int i = 0; i < activeChains.Count; i++) {
			string name = activeChains[i].Config.Name ?? string.Empty;
			if (name.Length > maxNameLen) maxNameLen = name.Length;
			string summary = FormatTerminusSummary(activeChains[i], nodes);
			if (summary.Length > maxTermLen) maxTermLen = summary.Length;
		}

		float nameColWidth = Mathf.Clamp(maxNameLen * 6.5f + 4f, 52f, 118f);
		float heightPx = 10f + 16f + activeChains.Count * RowHeight + Mathf.Max(0, activeChains.Count - 1) * RowSpacing;
		float widthPx = 10f + 26f + DotOuterSize + 8f + nameColWidth
			+ (maxTermLen > 0 ? 8f + ChevronSize + 8f + maxTermLen * 6.8f : 0f);
		return (widthPx, heightPx, nameColWidth);
	}

	/// <summary>Populates columnar legend rows inside <paramref name="legendList"/>.</summary>
	internal static void BuildLegendRows(
		Transform legendList,
		IReadOnlyList<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		float nameColWidthPx
	) {
		for (int i = 0; i < activeChains.Count; i++) {
			BuildRow(legendList, activeChains[i], nodes, nameColWidthPx);
		}
	}

	private static void BuildRow(
		Transform legendList,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		float nameColWidthPx
	) {
		GameObject row = UiPrimitives.CreateChild(
			legendList, $"Leg_{chain.Config.RouteId}",
			typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
		HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
		hlg.spacing = 8f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;
		UiPrimitives.SetFixedHeight(row.GetComponent<LayoutElement>(), RowHeight, flexibleWidth: 0f);

		CreateRingedDot(row.transform, TransitMapColors.GetLineColor(chain.Config.ColorIndex));
		CreateLineNameColumn(row.transform, chain.Config.Name, nameColWidthPx);

		string terminusSummary = FormatTerminusSummary(chain, nodes);
		if (!string.IsNullOrEmpty(terminusSummary)) {
			CreateChevronAndTermini(row.transform, terminusSummary);
		}
	}

	private static void CreateRingedDot(Transform parent, Color lineColor) {
		GameObject rimGo = UiPrimitives.CreateChild(parent, "Dot", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(rimGo.GetComponent<LayoutElement>(), DotOuterSize, DotOuterSize);
		Image rimImg = rimGo.GetComponent<Image>();
		rimImg.sprite = ScreenAssets.CircleFill;
		rimImg.color = TransitMapColors.GetDotBorderColor(lineColor);
		rimImg.raycastTarget = false;

		GameObject coreGo = UiPrimitives.CreateChild(rimGo.transform, "Core", typeof(RectTransform), typeof(Image));
		UiPrimitives.StretchFull(coreGo.GetComponent<RectTransform>(), paddingX: 2f, paddingY: 2f);
		Image coreImg = coreGo.GetComponent<Image>();
		coreImg.sprite = ScreenAssets.CircleFill;
		coreImg.color = lineColor;
		coreImg.raycastTarget = false;
	}

	private static void CreateLineNameColumn(Transform parent, string name, float nameColWidthPx) {
		string label = !string.IsNullOrWhiteSpace(name) ? name.Trim() : "Line";
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(parent, label, 12.5f, ScreenTheme.TextPrimary, FontStyles.Bold);
		lbl.alignment = TextAlignmentOptions.MidlineLeft;
		lbl.enableWordWrapping = false;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;
		LayoutElement le = lbl.gameObject.AddComponent<LayoutElement>();
		le.minWidth = nameColWidthPx;
		le.preferredWidth = nameColWidthPx;
		le.flexibleWidth = 0f;
	}

	private static void CreateChevronAndTermini(Transform parent, string terminusSummary) {
		GameObject arrowGo = UiPrimitives.CreateChild(parent, "Arrow", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(arrowGo.GetComponent<LayoutElement>(), ChevronSize, ChevronSize);
		Image arrowImg = arrowGo.GetComponent<Image>();
		arrowImg.sprite = ScreenAssets.ChevronRight;
		arrowImg.color = MetaTextColor;
		arrowImg.raycastTarget = false;

		TextMeshProUGUI termLbl = UiPrimitives.CreateLabel(parent, terminusSummary, 12f, MetaTextColor, FontStyles.Normal);
		termLbl.alignment = TextAlignmentOptions.MidlineLeft;
		termLbl.enableWordWrapping = false;
		termLbl.raycastTarget = false;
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
			? $"{firstNode.Label} (Loop)"
			: $"{firstNode.Label} - {lastNode.Label}";
	}
}
