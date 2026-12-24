// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Assets.Scripts;
using Signage.Compat;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Optional Mon-O-Rail Console circuitboard that draws a London Underground-style octilinear
/// multi-line transit map with station selection, renaming, multi-platform merging,
/// line colours, and destination-filtered live moving train dots.
/// </summary>
public sealed class TransitMapCircuitboard : CircuitboardBase {
	/// <summary>
	/// Display configuration for a single Mon-O-Rail route line on the transit map.
	/// </summary>
	public sealed class LineConfig {
		public long RouteId { get; set; }
		public bool Enabled { get; set; } = true;
		public string Name { get; set; } = string.Empty;
		public int ColorIndex { get; set; } = TransitPalette.DefaultIndex;
	}

	/// <summary>
	/// Display and multi-platform merge configuration for a single Mon-O-Rail station stop.
	/// </summary>
	public sealed class StationConfig {
		public long ReferenceId { get; set; }
		public bool Enabled { get; set; } = true;
		public string DisplayName { get; set; } = string.Empty;
		public string MergeGroup { get; set; } = string.Empty;
	}

	public string MapTitle { get; set; } = "TRANSIT MAP";
	public string CurrentStationKey { get; set; } = string.Empty;
	public List<LineConfig> Lines { get; } = new();
	public List<StationConfig> Stations { get; } = new();

	private readonly TransitMapGraphState _graph = new();
	private readonly TransitMapMainStage _mainStage = new();
	private readonly TransitMapTrainOverlay _trainOverlay = new();
	private TransitMapConfigScreen _configScreen;
	private Texture2D _mapTexture;
	private Vector2 _lastViewportSize = new(400f, 400f);
	private float _nextTrainPollTime;
	private const float TrainPollInterval = 0.25f;

	internal Transform ConfigOwnerTransform => ConfigScreenRoot != null ? ConfigScreenRoot.transform : transform;

	/// <summary>Destroys the shared procedural train marker texture and sprite on plugin shutdown.</summary>
	internal static void ClearStaticResources() => TransitMapTrainOverlay.ClearStaticResources();

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	/// <inheritdoc />
	protected override void OnDestroy() {
		if (_mapTexture != null) {
			Destroy(_mapTexture);
			_mapTexture = null;
		}
		base.OnDestroy();
	}

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		_mainStage.Build(viewport, MapTitle, _trainOverlay);
		RefreshTopologyAndRedraw();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new TransitMapConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x > 32f && virtualSize.y > 32f) {
			_lastViewportSize = virtualSize;
			RedrawMap();
		}
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			if (!_graph.HasRoutes) {
				RefreshTopologyAndRedraw();
			}
			_configScreen?.ResetToMain();
		}
	}

	/// <summary>Rescans Mon-O-Rail routes, redraws the schematic, and broadcasts updated config to peers.</summary>
	internal void RefreshTopologyAndBroadcast() {
		RefreshTopologyAndRedraw();
		BroadcastConfig();
	}

	/// <summary>Updates the transit map title header and redraws/syncs the map.</summary>
	internal void SetMapTitle(string submitted) {
		MapTitle = string.IsNullOrWhiteSpace(submitted) ? "TRANSIT MAP" : submitted.Trim();
		NotifyMapMutated();
	}

	/// <summary>Redraws the transit schematic and broadcasts updated configuration to peers.</summary>
	internal void NotifyMapMutated() {
		RedrawMap();
		BroadcastConfig();
	}

	/// <summary>Returns the canonical schematic node key for a station stop (merge group key or stop reference ID).</summary>
	internal static string GetNodeKey(StationConfig st) =>
		!string.IsNullOrWhiteSpace(st.MergeGroup) ? $"M:{st.MergeGroup}" : $"S:{st.ReferenceId}";

	private void Update() {
		if (!IsScreenVisibleToPlayer()) return;

		_trainOverlay.GlideMarkers(Time.unscaledDeltaTime);

		if (Time.unscaledTime < _nextTrainPollTime) return;
		_nextTrainPollTime = Time.unscaledTime + TrainPollInterval;

		// Mon-O-Rail rebuilds TrainRouteManager.Routes after DeserializeSave, so hydrate
		// automatically on the first visible poll once routes become available.
		if (!_graph.HasRoutes && MonorailTopologyReader.ReadRoutes().Count > 0) {
			RefreshTopologyAndRedraw();
			return;
		}

		_graph.UpdateTrainDots(_trainOverlay, _lastViewportSize);
	}

	private void RefreshTopologyAndRedraw() {
		_graph.HydrateFromTopology(Lines, Stations);
		RedrawMap();
	}

	private void RedrawMap() {
		if (!ScreensBuilt || !_mainStage.IsBuilt || GameManager.IsBatchMode) return;
		_mainStage.ResetOverlay(MapTitle);
		_trainOverlay.Clear();
		_graph.ClearMappings();

		if (!_graph.TryBuildGraph(Lines, Stations, out var nodes, out var activeChains, out var lineById, out var stopById)) {
			_mainStage.ShowEmpty();
			return;
		}

		Texture2D tex = EnsureCanvasTexture(ref _mapTexture, _lastViewportSize, minAspect: 0.45f);
		if (activeChains.Count == 1) {
			var interchanges = _graph.DiscoverInterchanges(activeChains[0].Config.RouteId, nodes, lineById, stopById);
			bool horizontal = ScreenViewportScaler.ClassifyAspect(_lastViewportSize) == ScreenAspectLayout.Wide;
			_mainStage.RenderSingleLine(tex, activeChains[0], nodes, interchanges, horizontal, MapTitle, CurrentStationKey, _graph.NodeNormPos);
		} else {
			_mainStage.RenderMultiLine(tex, nodes, activeChains, _graph.NodeNormPos);
		}

		_graph.UpdateTrainDots(_trainOverlay, _lastViewportSize);
	}

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		RefreshTopologyAndRedraw();
		_configScreen?.RefreshAfterExternalUpdate(IsNormalMode);
	}

	/// <inheritdoc />
	public override string SerializePayload() => TransitMapPayloadCodec.Serialize(this);

	/// <inheritdoc />
	public override void DeserializePayload(string payload) => TransitMapPayloadCodec.Deserialize(this, payload);
}

/// <summary>
/// Builds the live transit map screen chrome (header, emblem, stage container, and legend card).
/// </summary>
internal static class TransitMapStageChrome {
	/// <summary>Constructs the header, schematic stage, label overlay, train overlay, and legend card inside <paramref name="viewport"/>.</summary>
	internal static void BuildStage(
		RectTransform viewport,
		string mapTitle,
		TransitMapTrainOverlay trainOverlay,
		out Image accentBar,
		out TextMeshProUGUI headerLabel,
		out TextMeshProUGUI subtitleLabel,
		out RawImage mapImage,
		out RectTransform labelOverlay,
		out GameObject legendCard,
		out TextMeshProUGUI emptyHint
	) {
		RectTransform surface = ScreenLayoutBuilder.CreateMaskedSurface(
			viewport, TransitMapRenderer.MapBg, "TransitSurface", new RectOffset(22, 22, 14, 14), spacing: 6f);

		BuildHeader(surface, mapTitle, out accentBar, out headerLabel, out subtitleLabel);
		ScreenBuilder.CreateDivider(surface);

		GameObject stage = UiPrimitives.CreateChild(surface, "TubeStage", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
		LayoutElement le = stage.GetComponent<LayoutElement>();
		le.flexibleWidth = 1f;
		le.flexibleHeight = 1f;
		mapImage = stage.GetComponent<RawImage>();
		mapImage.raycastTarget = false;

		GameObject labelsGo = UiPrimitives.CreateChild(stage.transform, "StationLabels", typeof(RectTransform));
		labelOverlay = labelsGo.GetComponent<RectTransform>();
		UiPrimitives.StretchFull(labelOverlay);

		GameObject trainsGo = UiPrimitives.CreateChild(stage.transform, "LiveTrains", typeof(RectTransform));
		RectTransform trainRt = trainsGo.GetComponent<RectTransform>();
		UiPrimitives.StretchFull(trainRt);
		trainOverlay.Bind(trainRt);

		legendCard = TransitMapStageRenderer.BuildLegendCard(stage.transform);

		emptyHint = UiPrimitives.CreateLabel(stage.transform, "NO ROUTES CONFIGURED", 15f, ScreenTheme.TextMuted, FontStyles.Bold);
		emptyHint.alignment = TextAlignmentOptions.Center;
		emptyHint.enableWordWrapping = true;
		emptyHint.raycastTarget = false;
		UiPrimitives.StretchFull(emptyHint.rectTransform, paddingX: 20f, paddingY: 20f);
	}

	private static void BuildHeader(
		RectTransform surface,
		string mapTitle,
		out Image accentBar,
		out TextMeshProUGUI headerLabel,
		out TextMeshProUGUI subtitleLabel
	) {
		GameObject accentBarGo = UiPrimitives.CreateChild(surface, "HeaderAccentBar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		accentBar = accentBarGo.GetComponent<Image>();
		accentBar.color = TransitPalette.GetColor(TransitPalette.DefaultIndex);
		accentBar.raycastTarget = false;
		UiPrimitives.SetFixedHeight(accentBarGo.GetComponent<LayoutElement>(), 6f, flexibleWidth: 1f);
		accentBarGo.SetActive(false);

		GameObject headerRow = ScreenBuilder.CreateRow(surface, "HeaderBar", height: 52f, spacing: 12f);
		GameObject titleCol = ScreenBuilder.CreateColumn(headerRow.transform, "TitleCol", spacing: 2f);
		titleCol.AddComponent<LayoutElement>().flexibleWidth = 1f;

		headerLabel = CreateHeaderLabel(titleCol.transform, (mapTitle ?? "TRANSIT MAP").ToUpperInvariant(), 26f, ScreenTheme.TextPrimary, FontStyles.Bold, 1.6f, 30f);
		subtitleLabel = CreateHeaderLabel(titleCol.transform, "MONORAIL NETWORK", 12f, ScreenTheme.TextMuted, FontStyles.Normal, 3.2f, 16f);

		Texture2D railIconTex = IconRegistry.GetPickerThumbnail(IconRegistry.MonorailPassengerKey);
		if (railIconTex != null) {
			GameObject iconGo = UiPrimitives.CreateChild(headerRow.transform, "MonorailEmblem", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
			UiPrimitives.SetFixedSize(iconGo.GetComponent<LayoutElement>(), 46f, 46f);
			RawImage emblem = iconGo.GetComponent<RawImage>();
			emblem.texture = railIconTex;
			emblem.color = ScreenTheme.VariantLight;
			emblem.raycastTarget = false;
		}
	}

	private static TextMeshProUGUI CreateHeaderLabel(
		Transform parent,
		string text,
		float size,
		Color color,
		FontStyles style,
		float charSpacing,
		float height
	) {
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(parent, text, size, color, style);
		lbl.characterSpacing = charSpacing;
		lbl.enableWordWrapping = false;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;
		UiPrimitives.SetFixedHeight(lbl.gameObject.AddComponent<LayoutElement>(), height, flexibleWidth: 1f);
		return lbl;
	}
}

/// <summary>
/// Owns the live transit map screen widgets and switches between empty, multi-line, and single-line renders.
/// </summary>
internal sealed class TransitMapMainStage {
	private Image _headerAccentBar;
	private TextMeshProUGUI _headerLabel;
	private TextMeshProUGUI _subtitleLabel;
	private RawImage _mapImage;
	private RectTransform _labelOverlay;
	private GameObject _legendCard;
	private Transform _legendList;
	private TextMeshProUGUI _emptyHint;

	internal bool IsBuilt => _mapImage != null;

	/// <summary>Builds the transit map stage widgets inside <paramref name="viewport"/>.</summary>
	internal void Build(RectTransform viewport, string mapTitle, TransitMapTrainOverlay trainOverlay) {
		TransitMapStageChrome.BuildStage(
			viewport,
			mapTitle,
			trainOverlay,
			out _headerAccentBar,
			out _headerLabel,
			out _subtitleLabel,
			out _mapImage,
			out _labelOverlay,
			out _legendCard,
			out _emptyHint);
		_legendList = _legendCard.transform;
	}

	/// <summary>Clears existing station labels and legend entries before a schematic redraw.</summary>
	internal void ResetOverlay(string mapTitle) {
		if (_headerLabel != null) _headerLabel.text = (mapTitle ?? "TRANSIT MAP").ToUpperInvariant();
		UiPrimitives.ClearChildren(_labelOverlay);
		if (_legendList != null) UiPrimitives.ClearChildren(_legendList);
		if (_legendCard != null) _legendCard.SetActive(false);
	}

	/// <summary>Displays the empty-network notice when no enabled lines or stations exist.</summary>
	internal void ShowEmpty() {
		if (_headerAccentBar != null) _headerAccentBar.gameObject.SetActive(false);
		if (_subtitleLabel != null) _subtitleLabel.text = "MONORAIL NETWORK";
		if (_emptyHint != null) _emptyHint.gameObject.SetActive(true);
		_mapImage.texture = null;
		_mapImage.color = Color.clear;
	}

	/// <summary>Renders a multi-line schematic network map with legend and station labels.</summary>
	internal void RenderMultiLine(
		Texture2D tex,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		List<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos
	) {
		PrepareActiveCanvas();
		if (_headerAccentBar != null) _headerAccentBar.gameObject.SetActive(false);
		if (_subtitleLabel != null) _subtitleLabel.text = "MONORAIL NETWORK";
		_mapImage.texture = tex;
		TransitMapStageRenderer.RenderMultiLine(tex, _legendCard, _legendList, _labelOverlay, nodes, activeChains, nodeNormPos);
	}

	/// <summary>Renders a single-line platform diagram with line header and interchange markers.</summary>
	internal void RenderSingleLine(
		Texture2D tex,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges,
		bool horizontal,
		string mapTitle,
		string currentStationKey,
		Dictionary<string, Vector2> nodeNormPos
	) {
		PrepareActiveCanvas();
		Color lineColor = TransitPalette.GetColor(chain.Config.ColorIndex);
		ApplySingleLineHeader(chain.Config, mapTitle, lineColor);
		_mapImage.texture = tex;
		TransitMapStageRenderer.RenderSingleLine(tex, _labelOverlay, chain, nodes, interchanges, horizontal, lineColor, currentStationKey, nodeNormPos);
	}

	private void PrepareActiveCanvas() {
		if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
		_mapImage.color = Color.white;
	}

	private void ApplySingleLineHeader(TransitMapCircuitboard.LineConfig config, string mapTitle, Color lineColor) {
		if (_headerAccentBar != null) {
			_headerAccentBar.color = lineColor;
			_headerAccentBar.gameObject.SetActive(true);
		}
		if (_headerLabel != null) {
			string lineTitle = !string.IsNullOrWhiteSpace(config.Name) ? config.Name : "LINE";
			_headerLabel.text = lineTitle.ToUpperInvariant();
		}
		if (_subtitleLabel != null) {
			bool hasCustomSubtitle = !string.IsNullOrWhiteSpace(mapTitle)
				&& !string.Equals(mapTitle.Trim(), "TRANSIT MAP", StringComparison.OrdinalIgnoreCase);
			_subtitleLabel.text = hasCustomSubtitle ? mapTitle.Trim().ToUpperInvariant() : "LINE DIAGRAM";
		}
	}
}

/// <summary>
/// Holds cached Mon-O-Rail routes and stop-to-node lookup maps for <see cref="TransitMapCircuitboard"/>.
/// </summary>
internal sealed class TransitMapGraphState {
	private List<MonorailTopologyReader.RouteInfo> _cachedRoutes = new();
	private readonly Dictionary<long, string> _stopIdToNodeKey = new();
	private readonly Dictionary<string, string> _stopNameToNodeKey = new(StringComparer.OrdinalIgnoreCase);

	internal Dictionary<string, Vector2> NodeNormPos { get; } = new();
	internal bool HasRoutes => _cachedRoutes.Count > 0;

	/// <summary>Clears cached station-to-node coordinate mappings before rebuilding the graph.</summary>
	internal void ClearMappings() {
		NodeNormPos.Clear();
		_stopIdToNodeKey.Clear();
		_stopNameToNodeKey.Clear();
	}

	/// <summary>Updates live train marker positions on <paramref name="overlay"/>.</summary>
	internal void UpdateTrainDots(TransitMapTrainOverlay overlay, Vector2 viewportSize) =>
		overlay.UpdateDots(_cachedRoutes, NodeNormPos, _stopIdToNodeKey, _stopNameToNodeKey, viewportSize);

	/// <summary>Reads current Mon-O-Rail routes and appends any newly discovered lines or stations.</summary>
	internal void HydrateFromTopology(
		List<TransitMapCircuitboard.LineConfig> lines,
		List<TransitMapCircuitboard.StationConfig> stations
	) {
		_cachedRoutes = MonorailTopologyReader.ReadRoutes();

		int nextColor = lines.Count;
		foreach (var route in _cachedRoutes) {
			if (!lines.Any(l => l.RouteId == route.RouteId)) {
				lines.Add(new TransitMapCircuitboard.LineConfig {
					RouteId = route.RouteId,
					Enabled = true,
					Name = $"Line {lines.Count + 1}",
					ColorIndex = (nextColor++) % TransitPalette.Count
				});
			}

			foreach (var stop in route.Stops.Where(s => !stations.Any(st => st.ReferenceId == s.ReferenceId))) {
				stations.Add(new TransitMapCircuitboard.StationConfig {
					ReferenceId = stop.ReferenceId,
					Enabled = true,
					DisplayName = stop.Name,
					MergeGroup = string.Empty
				});
			}
		}
	}

	/// <summary>Builds merged station nodes and active line chains for all currently enabled routes.</summary>
	internal bool TryBuildGraph(
		List<TransitMapCircuitboard.LineConfig> lines,
		List<TransitMapCircuitboard.StationConfig> stations,
		out Dictionary<string, TransitMapRenderer.MapNode> nodes,
		out List<TransitMapRenderer.ActiveLineChain> activeChains,
		out Dictionary<long, TransitMapCircuitboard.LineConfig> lineById,
		out Dictionary<long, TransitMapCircuitboard.StationConfig> stopById
	) {
		lineById = new Dictionary<long, TransitMapCircuitboard.LineConfig>(lines.Count);
		for (int i = 0; i < lines.Count; i++) {
			lineById[lines[i].RouteId] = lines[i];
		}
		stopById = new Dictionary<long, TransitMapCircuitboard.StationConfig>(stations.Count);
		for (int i = 0; i < stations.Count; i++) {
			stopById[stations[i].ReferenceId] = stations[i];
		}
		nodes = new Dictionary<string, TransitMapRenderer.MapNode>();
		activeChains = new List<TransitMapRenderer.ActiveLineChain>();

		foreach (var route in _cachedRoutes) {
			if (!lineById.TryGetValue(route.RouteId, out TransitMapCircuitboard.LineConfig lCfg) || !lCfg.Enabled) continue;

			List<string> chain = CollectRouteChain(route, lCfg, stopById, nodes);
			if (chain.Count >= 1) {
				activeChains.Add(new TransitMapRenderer.ActiveLineChain(lCfg, chain, route.Looping && chain.Count >= 3));
			}
		}

		return nodes.Count > 0 && activeChains.Count > 0;
	}

	/// <summary>Finds other transit lines intersecting each station node of <paramref name="activeRouteId"/>.</summary>
	internal Dictionary<string, List<TransitMapCircuitboard.LineConfig>> DiscoverInterchanges(
		long activeRouteId,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<long, TransitMapCircuitboard.LineConfig> lineById,
		Dictionary<long, TransitMapCircuitboard.StationConfig> stopById
	) {
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges = new(StringComparer.Ordinal);
		foreach (var route in _cachedRoutes) {
			if (route.RouteId == activeRouteId || !lineById.TryGetValue(route.RouteId, out TransitMapCircuitboard.LineConfig otherLine)) {
				continue;
			}
			RegisterRouteInterchanges(route, otherLine, nodes, stopById, interchanges);
		}
		return interchanges;
	}

	private List<string> CollectRouteChain(
		MonorailTopologyReader.RouteInfo route,
		TransitMapCircuitboard.LineConfig lCfg,
		Dictionary<long, TransitMapCircuitboard.StationConfig> stopById,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) {
		List<string> chain = new();
		foreach (var stop in route.Stops) {
			if (!stopById.TryGetValue(stop.ReferenceId, out TransitMapCircuitboard.StationConfig sCfg) || !sCfg.Enabled) continue;
			string key = RegisterStopNode(route.RouteId, stop, lCfg, sCfg, nodes);
			if (chain.Count == 0 || chain[chain.Count - 1] != key) {
				chain.Add(key);
			}
		}
		return chain;
	}

	private string RegisterStopNode(
		long routeId,
		MonorailTopologyReader.StationStopInfo stop,
		TransitMapCircuitboard.LineConfig lCfg,
		TransitMapCircuitboard.StationConfig sCfg,
		Dictionary<string, TransitMapRenderer.MapNode> nodes
	) {
		string key = TransitMapCircuitboard.GetNodeKey(sCfg);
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
		node.RouteIds.Add(routeId);
		node.StopCount++;
		return key;
	}

	private static void RegisterRouteInterchanges(
		MonorailTopologyReader.RouteInfo route,
		TransitMapCircuitboard.LineConfig otherLine,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<long, TransitMapCircuitboard.StationConfig> stopById,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges
	) {
		foreach (var stop in route.Stops) {
			if (!stopById.TryGetValue(stop.ReferenceId, out TransitMapCircuitboard.StationConfig sCfg)) continue;
			string key = TransitMapCircuitboard.GetNodeKey(sCfg);
			if (!nodes.ContainsKey(key)) continue;

			if (!interchanges.TryGetValue(key, out List<TransitMapCircuitboard.LineConfig> list)) {
				list = new List<TransitMapCircuitboard.LineConfig>();
				interchanges[key] = list;
			}
			if (!list.Any(l => l.RouteId == otherLine.RouteId)) {
				list.Add(otherLine);
			}
		}
	}
}

/// <summary>
/// Renders transit map textures and populates station labels and legend overlays onto the stage.
/// </summary>
internal static class TransitMapStageRenderer {
	/// <summary>Creates the floating top-left line legend card container.</summary>
	internal static GameObject BuildLegendCard(Transform stage) {
		GameObject card = UiPrimitives.CreateChild(
			stage, "LegendCard",
			typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
		RectTransform legendRt = card.GetComponent<RectTransform>();
		legendRt.anchorMin = new Vector2(0f, 1f);
		legendRt.anchorMax = new Vector2(0f, 1f);
		legendRt.pivot = new Vector2(0f, 1f);
		legendRt.anchoredPosition = new Vector2(10f, -10f);
		UiPrimitives.ConfigureSlicedImage(
			card.GetComponent<Image>(), ScreenAssets.DropdownPopup, new Color(1f, 1f, 1f, 0.92f));
		VerticalLayoutGroup legendLayout = card.GetComponent<VerticalLayoutGroup>();
		legendLayout.padding = new RectOffset(11, 12, 8, 8);
		legendLayout.spacing = 5f;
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

	/// <summary>Renders a multi-line network texture and populates legend rows and station labels.</summary>
	internal static void RenderMultiLine(
		Texture2D tex,
		GameObject legendCard,
		Transform legendList,
		RectTransform labelOverlay,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		List<TransitMapRenderer.ActiveLineChain> activeChains,
		Dictionary<string, Vector2> nodeNormPos
	) {
		TransitMapRenderer.Render(tex, nodes, activeChains, nodeNormPos);

		if (legendCard != null && legendList != null) {
			legendCard.SetActive(true);
			foreach (var chain in activeChains) {
				TransitMapLabelsOverlay.BuildLegendRow(legendList, chain, nodes);
			}
		}

		foreach (var kv in nodes) {
			if (nodeNormPos.TryGetValue(kv.Key, out Vector2 norm)) {
				TransitMapLabelsOverlay.CreateStationLabel(labelOverlay, kv.Value.Label, norm.x, norm.y);
			}
		}
	}

	/// <summary>Renders a single-line platform diagram texture and populates stop and interchange labels.</summary>
	internal static void RenderSingleLine(
		Texture2D tex,
		RectTransform labelOverlay,
		TransitMapRenderer.ActiveLineChain chain,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges,
		bool horizontal,
		Color lineColor,
		string currentStationKey,
		Dictionary<string, Vector2> nodeNormPos
	) {
		TransitMapRenderer.RenderSingleLine(tex, chain, horizontal, currentStationKey, interchanges, nodeNormPos);

		List<string> ordered = CollectOrderedVisibleStops(chain.NodeKeys, nodes, nodeNormPos);
		for (int i = 0; i < ordered.Count; i++) {
			CreateSingleLineStopLabel(labelOverlay, ordered[i], i, ordered.Count, horizontal, lineColor, currentStationKey, nodes, interchanges, nodeNormPos);
		}
	}

	private static List<string> CollectOrderedVisibleStops(
		List<string> nodeKeys,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<string, Vector2> nodeNormPos
	) {
		List<string> ordered = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < nodeKeys.Count; i++) {
			string k = nodeKeys[i];
			if (seen.Add(k) && nodes.ContainsKey(k) && nodeNormPos.ContainsKey(k)) {
				ordered.Add(k);
			}
		}
		return ordered;
	}

	private static void CreateSingleLineStopLabel(
		RectTransform labelOverlay,
		string key,
		int index,
		int totalStops,
		bool horizontal,
		Color lineColor,
		string currentStationKey,
		Dictionary<string, TransitMapRenderer.MapNode> nodes,
		Dictionary<string, List<TransitMapCircuitboard.LineConfig>> interchanges,
		Dictionary<string, Vector2> nodeNormPos
	) {
		TransitMapRenderer.MapNode node = nodes[key];
		Vector2 norm = nodeNormPos[key];
		bool isCurrent = !string.IsNullOrEmpty(currentStationKey) && key == currentStationKey;
		interchanges.TryGetValue(key, out List<TransitMapCircuitboard.LineConfig> otherLines);

		if (horizontal) {
			TransitMapLabelsOverlay.CreateHorizontalLineStopLabel(labelOverlay, node.Label, norm, above: (index & 1) == 0, isCurrent, lineColor, otherLines);
		} else {
			TransitMapLabelsOverlay.CreateVerticalLineStopLabel(labelOverlay, node.Label, norm, isCurrent, lineColor, otherLines, totalStops);
		}
	}
}

/// <summary>
/// Wire/save payload codec for <see cref="TransitMapCircuitboard"/> ("TMAP1|..." format).
/// </summary>
internal static class TransitMapPayloadCodec {
	private const int MaxLines = 64;
	private const int MaxStations = 256;
	private const int MaxLabelLength = 64;

	/// <summary>Encodes the transit map title, lines, stations, and current station marker into a <c>TMAP1</c> payload.</summary>
	internal static string Serialize(TransitMapCircuitboard board) {
		StringBuilder sb = new();
		sb.Append("TMAP1|").Append(PayloadEncoding.Encode(board.MapTitle ?? "TRANSIT MAP")).Append('|');
		for (int i = 0; i < board.Lines.Count; i++) {
			if (i > 0) sb.Append(';');
			TransitMapCircuitboard.LineConfig l = board.Lines[i];
			sb.Append(l.RouteId).Append(':').Append(l.Enabled ? '1' : '0').Append(':').Append(l.ColorIndex).Append(':')
				.Append(PayloadEncoding.Encode(l.Name));
		}
		sb.Append('|');
		for (int i = 0; i < board.Stations.Count; i++) {
			if (i > 0) sb.Append(';');
			TransitMapCircuitboard.StationConfig s = board.Stations[i];
			sb.Append(s.ReferenceId).Append(':').Append(s.Enabled ? '1' : '0').Append(':')
				.Append(PayloadEncoding.Encode(s.DisplayName)).Append(':')
				.Append(PayloadEncoding.Encode(s.MergeGroup));
		}
		if (!string.IsNullOrEmpty(board.CurrentStationKey)) {
			sb.Append('|').Append(PayloadEncoding.Encode(board.CurrentStationKey));
		}
		return sb.ToString();
	}

	/// <summary>Decodes a <c>TMAP1</c> payload string into <paramref name="board"/>.</summary>
	internal static void Deserialize(TransitMapCircuitboard board, string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 4 || parts[0] != "TMAP1") return;

		board.MapTitle = Clamp(PayloadEncoding.Decode(parts[1], "TRANSIT MAP"));
		board.CurrentStationKey = parts.Length >= 5 ? Clamp(PayloadEncoding.Decode(parts[4])) : string.Empty;
		ParseLinesPayload(board.Lines, parts[2]);
		ParseStationsPayload(board.Stations, parts[3]);
	}

	private static void ParseLinesPayload(List<TransitMapCircuitboard.LineConfig> lines, string raw) {
		lines.Clear();
		if (string.IsNullOrEmpty(raw)) return;
		HashSet<long> seenIds = new();
		foreach (string tok in raw.Split(';')) {
			if (lines.Count >= MaxLines) break;
			string[] f = tok.Split(':');
			if (f.Length < 4 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long rid) || !seenIds.Add(rid)) continue;
			if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int col) || !TransitPalette.IsValid(col)) {
				col = TransitPalette.DefaultIndex;
			}
			lines.Add(new TransitMapCircuitboard.LineConfig {
				RouteId = rid,
				Enabled = f[1] == "1",
				ColorIndex = col,
				Name = Clamp(PayloadEncoding.Decode(f[3]))
			});
		}
	}

	private static void ParseStationsPayload(List<TransitMapCircuitboard.StationConfig> stations, string raw) {
		stations.Clear();
		if (string.IsNullOrEmpty(raw)) return;
		HashSet<long> seenIds = new();
		foreach (string tok in raw.Split(';')) {
			if (stations.Count >= MaxStations) break;
			string[] f = tok.Split(':');
			if (f.Length < 4 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sid) || !seenIds.Add(sid)) continue;
			stations.Add(new TransitMapCircuitboard.StationConfig {
				ReferenceId = sid,
				Enabled = f[1] == "1",
				DisplayName = Clamp(PayloadEncoding.Decode(f[2])),
				MergeGroup = Clamp(PayloadEncoding.Decode(f[3]))
			});
		}
	}

	private static string Clamp(string value) =>
		!string.IsNullOrEmpty(value) && value.Length > MaxLabelLength ? value.Substring(0, MaxLabelLength) : (value ?? string.Empty);
}
