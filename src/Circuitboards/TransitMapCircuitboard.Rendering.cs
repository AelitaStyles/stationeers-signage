// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Signage.Signs;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Schematic map and single-line diagram rendering, station labels, interchange pills, and legend
/// builders for <see cref="TransitMapCircuitboard"/>.
/// </summary>
public sealed partial class TransitMapCircuitboard {
	private void RedrawMap() {
		if (!ScreensBuilt || _mapImage == null || GameManager.IsBatchMode) return;
		if (_headerLabel != null) _headerLabel.text = (MapTitle ?? "TRANSIT MAP").ToUpperInvariant();
		UiPrimitives.ClearChildren(_labelOverlay);
		UiPrimitives.ClearChildren(_trainDotOverlay);
		_trainDotPool.Clear();
		_trainTargetPos.Clear();
		if (_legendList != null) UiPrimitives.ClearChildren(_legendList);
		if (_legendCard != null) _legendCard.SetActive(false);
		_nodeNormPos.Clear();
		_stopIdToNodeKey.Clear();
		_stopNameToNodeKey.Clear();

		Dictionary<long, LineConfig> lineById = new(Lines.Count);
		foreach (LineConfig line in Lines) lineById[line.RouteId] = line;
		Dictionary<long, StationConfig> stopById = new(Stations.Count);
		foreach (StationConfig station in Stations) stopById[station.ReferenceId] = station;

		Dictionary<string, TransitMapRenderer.MapNode> nodes = new();
		List<TransitMapRenderer.ActiveLineChain> activeChains = new();

		foreach (var route in _cachedRoutes) {
			if (!lineById.TryGetValue(route.RouteId, out LineConfig lCfg) || !lCfg.Enabled) continue;

			List<string> chain = new();
			foreach (var stop in route.Stops) {
				if (!stopById.TryGetValue(stop.ReferenceId, out StationConfig sCfg) || !sCfg.Enabled) continue;
				string key = GetNodeKey(sCfg);
				_stopIdToNodeKey[stop.ReferenceId] = key;
				_stopNameToNodeKey[stop.Name] = key;
				if (!string.IsNullOrWhiteSpace(sCfg.DisplayName)) _stopNameToNodeKey[sCfg.DisplayName] = key;

				if (!nodes.TryGetValue(key, out TransitMapRenderer.MapNode node)) {
					node = new TransitMapRenderer.MapNode {
						Key = key,
						Label = !string.IsNullOrWhiteSpace(sCfg.MergeGroup) ? sCfg.MergeGroup : sCfg.DisplayName,
						PrimaryColorIndex = lCfg.ColorIndex
					};
					nodes[key] = node;
				}
				node.Positions.Add(new Vector2(stop.WorldPosition.x, stop.WorldPosition.z));
				node.RouteIds.Add(route.RouteId);
				node.StopCount++;

				if (chain.Count == 0 || chain[chain.Count - 1] != key) {
					chain.Add(key);
				}
			}

			if (chain.Count >= 1) {
				activeChains.Add(new TransitMapRenderer.ActiveLineChain(lCfg, chain, route.Looping && chain.Count >= 3));
			}
		}

		if (nodes.Count == 0 || activeChains.Count == 0) {
			if (_headerAccentBar != null) _headerAccentBar.gameObject.SetActive(false);
			if (_subtitleLabel != null) _subtitleLabel.text = "MONORAIL NETWORK";
			if (_emptyHint != null) _emptyHint.gameObject.SetActive(true);
			_mapImage.texture = null;
			_mapImage.color = Color.clear;
			return;
		}
		if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
		_mapImage.color = Color.white;

		Texture2D tex = EnsureCanvasTexture(ref _mapTexture, _lastViewportSize, minAspect: 0.45f);
		if (activeChains.Count == 1) {
			RedrawSingleLineDiagram(tex, activeChains[0], nodes, lineById, stopById);
		} else {
			if (_headerAccentBar != null) _headerAccentBar.gameObject.SetActive(false);
			if (_subtitleLabel != null) _subtitleLabel.text = "MONORAIL NETWORK";
			TransitMapRenderer.Render(tex, nodes, activeChains, _nodeNormPos);
			_mapImage.texture = tex;

			if (_legendCard != null && _legendList != null) {
				_legendCard.SetActive(true);
				foreach (var chain in activeChains) {
					BuildLegendRow(chain, nodes);
				}
			}

			foreach (var kv in nodes) {
				if (_nodeNormPos.TryGetValue(kv.Key, out Vector2 norm)) {
					CreateStationLabel(kv.Value.Label, norm.x, norm.y);
				}
			}
		}

		UpdateLiveTrainDots();
	}

	private void RedrawSingleLineDiagram(
		Texture2D tex,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<long, LineConfig> lineById,
		Dictionary<long, StationConfig> stopById
	) {
		Color lineColor = TransitPalette.GetColor(chain.Config.ColorIndex);
		if (_headerAccentBar != null) {
			_headerAccentBar.color = lineColor;
			_headerAccentBar.gameObject.SetActive(true);
		}
		if (_headerLabel != null) {
			string lineTitle = !string.IsNullOrWhiteSpace(chain.Config.Name) ? chain.Config.Name : "LINE";
			_headerLabel.text = lineTitle.ToUpperInvariant();
		}
		if (_subtitleLabel != null) {
			bool hasCustomSubtitle = !string.IsNullOrWhiteSpace(MapTitle)
				&& !string.Equals(MapTitle.Trim(), "TRANSIT MAP", StringComparison.OrdinalIgnoreCase);
			_subtitleLabel.text = hasCustomSubtitle ? MapTitle.Trim().ToUpperInvariant() : "LINE DIAGRAM";
		}

		// Discover interchange lines across all routes in the network (including lines hidden on this board).
		Dictionary<string, List<LineConfig>> interchanges = new(StringComparer.Ordinal);
		foreach (var route in _cachedRoutes) {
			if (route.RouteId == chain.Config.RouteId) continue;
			if (!lineById.TryGetValue(route.RouteId, out LineConfig otherLine)) continue;

			foreach (var stop in route.Stops) {
				if (!stopById.TryGetValue(stop.ReferenceId, out StationConfig sCfg)) continue;
				string key = GetNodeKey(sCfg);
				if (!nodes.ContainsKey(key)) continue;

				if (!interchanges.TryGetValue(key, out List<LineConfig> list)) {
					list = new List<LineConfig>();
					interchanges[key] = list;
				}
				if (!list.Any(l => l.RouteId == otherLine.RouteId)) {
					list.Add(otherLine);
				}
			}
		}

		bool horizontal = ScreenViewportScaler.ClassifyAspect(_lastViewportSize) == ScreenAspectLayout.Wide;
		TransitMapRenderer.RenderSingleLine(tex, chain, horizontal, CurrentStationKey, interchanges, _nodeNormPos);
		_mapImage.texture = tex;

		List<string> ordered = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < chain.NodeKeys.Count; i++) {
			string k = chain.NodeKeys[i];
			if (seen.Add(k) && nodes.ContainsKey(k) && _nodeNormPos.ContainsKey(k)) {
				ordered.Add(k);
			}
		}

		for (int i = 0; i < ordered.Count; i++) {
			string key = ordered[i];
			TransitMapRenderer.MapNode node = nodes[key];
			Vector2 norm = _nodeNormPos[key];
			bool isCurrent = !string.IsNullOrEmpty(CurrentStationKey) && key == CurrentStationKey;
			interchanges.TryGetValue(key, out List<LineConfig> otherLines);

			if (horizontal) {
				CreateHorizontalLineStopLabel(node.Label, norm, above: (i & 1) == 0, isCurrent, lineColor, otherLines);
			} else {
				CreateVerticalLineStopLabel(node.Label, norm, isCurrent, lineColor, otherLines, ordered.Count);
			}
		}
	}

	private void CreateVerticalLineStopLabel(
		string label,
		Vector2 norm,
		bool isCurrent,
		Color lineColor,
		List<LineConfig> otherLines,
		int totalStops
	) {
		float fontSize = totalStops <= 7 ? 18f : (totalStops <= 12 ? 15f : 12.5f);
		float rowH = fontSize + 10f;

		GameObject rowGo = UiPrimitives.CreateChild(_labelOverlay, $"VStop_{label}", typeof(RectTransform), typeof(HorizontalLayoutGroup));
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

	private void CreateHorizontalLineStopLabel(
		string label,
		Vector2 norm,
		bool above,
		bool isCurrent,
		Color lineColor,
		List<LineConfig> otherLines
	) {
		GameObject colGo = UiPrimitives.CreateChild(_labelOverlay, $"HStop_{label}", typeof(RectTransform), typeof(VerticalLayoutGroup));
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

		if (above && otherLines != null && otherLines.Count > 0) {
			CreateInterchangePillStrip(colGo.transform, otherLines);
		}
		CreateStopNameBadge(colGo.transform, label, 13.5f, isCurrent, lineColor);
		if (!above && otherLines != null && otherLines.Count > 0) {
			CreateInterchangePillStrip(colGo.transform, otherLines);
		}
	}

	private static void CreateStopNameBadge(Transform parent, string label, float fontSize, bool isCurrent, Color lineColor) {
		if (isCurrent) {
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

			TextMeshProUGUI txt = UiPrimitives.CreateLabel(pillGo.transform, label, fontSize, ScreenTheme.GetContrastTextColor(lineColor), FontStyles.Bold);
			txt.enableWordWrapping = false;
			txt.overflowMode = TextOverflowModes.Ellipsis;
			txt.raycastTarget = false;
		} else {
			TextMeshProUGUI txt = UiPrimitives.CreateLabel(parent, label, fontSize, ScreenTheme.TextPrimary, FontStyles.Bold);
			txt.enableWordWrapping = false;
			txt.overflowMode = TextOverflowModes.Ellipsis;
			txt.raycastTarget = false;
		}
	}

	private static void CreateInterchangePillStrip(Transform parent, List<LineConfig> otherLines) {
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

	private static void CreateInterchangePill(Transform parent, LineConfig line, bool compact) {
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

	private void BuildLegendRow(TransitMapRenderer.ActiveLineChain chain, Dictionary<string, TransitMapRenderer.MapNode> nodes) {
		GameObject row = UiPrimitives.CreateChild(
			_legendList, $"Leg_{chain.Config.RouteId}",
			typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
		UiPrimitives.ConfigureHorizontalLayout(row.GetComponent<HorizontalLayoutGroup>(), spacing: 8f, alignment: TextAnchor.MiddleLeft);
		UiPrimitives.SetFixedHeight(row.GetComponent<LayoutElement>(), 20f, flexibleWidth: 0f);

		// Flat solid circular line badge (matching Signage's rimless line dots)
		GameObject dotGo = UiPrimitives.CreateChild(row.transform, "Dot", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(dotGo.GetComponent<LayoutElement>(), 13f, 13f);
		Image dotImg = dotGo.GetComponent<Image>();
		dotImg.sprite = ScreenAssets.CircleFill;
		dotImg.color = TransitPalette.GetColor(chain.Config.ColorIndex);
		dotImg.raycastTarget = false;

		string terminusSummary = string.Empty;
		if (chain.NodeKeys.Count >= 2
			&& nodes.TryGetValue(chain.NodeKeys[0], out var firstNode)
			&& nodes.TryGetValue(chain.NodeKeys[chain.NodeKeys.Count - 1], out var lastNode)) {
			terminusSummary = chain.Looping
				? $"  >  {firstNode.Label} (Loop)"
				: $"  >  {firstNode.Label} - {lastNode.Label}";
		}

		string rich = $"<b>{chain.Config.Name}</b>";
		if (!string.IsNullOrEmpty(terminusSummary)) {
			rich += $"<color=#9498A0>{terminusSummary}</color>";
		}

		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(row.transform, rich, 13f, ScreenTheme.TextPrimary);
		lbl.richText = true;
		lbl.enableWordWrapping = false;
		lbl.raycastTarget = false;
	}

	private void CreateStationLabel(string text, float normX, float normY) {
		if (_labelOverlay == null || string.IsNullOrWhiteSpace(text)) return;
		bool placeBelow = normY < 0.32f;
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(_labelOverlay, text.ToUpperInvariant(), 13f, Color.white, FontStyles.Bold);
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
}
