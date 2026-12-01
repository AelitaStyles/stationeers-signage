// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Assets.Scripts;
using Signage.Compat;
using Signage.Icons;
using Signage.Signs;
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
		public long RouteId;
		public bool Enabled = true;
		public string Name = string.Empty;
		public int ColorIndex = TransitPalette.DefaultIndex;
	}

	/// <summary>
	/// Display and multi-platform merge configuration for a single Mon-O-Rail station stop.
	/// </summary>
	public sealed class StationConfig {
		public long ReferenceId;
		public bool Enabled = true;
		public string DisplayName = string.Empty;
		public string MergeGroup = string.Empty;
	}

	public string MapTitle = "TRANSIT MAP";
	public readonly List<LineConfig> Lines = new();
	public readonly List<StationConfig> Stations = new();

	private List<MonorailTopologyReader.RouteInfo> _cachedRoutes = new();
	private readonly Dictionary<string, Vector2> _nodeNormPos = new();
	private readonly Dictionary<long, string> _stopIdToNodeKey = new();
	private readonly Dictionary<string, string> _stopNameToNodeKey = new(StringComparer.OrdinalIgnoreCase);

	// Live screen widgets
	private TextMeshProUGUI _headerLabel;
	private RawImage _mapImage;
	private RectTransform _labelOverlay;
	private RectTransform _trainDotOverlay;
	private GameObject _legendCard;
	private Transform _legendList;
	private TextMeshProUGUI _emptyHint;
	private Texture2D _mapTexture;
	private Vector2 _lastViewportSize = new(400f, 400f);

	// Config screen widgets
	private GameObject _mainConfigPage;
	private GameObject _editLinePage;
	private bool _showingStationsTab;
	private Button _linesTabBtn;
	private Button _stationsTabBtn;
	private Button _titlePromptButton;
	private RectTransform _configListContent;
	private Button _editLineNameButton;
	private Toggle _editLineVisToggle;
	private List<Image> _editLineSwatches;
	private int _editingLineIndex = -1;

	private float _nextTrainPollTime;
	private const float TrainPollInterval = 0.25f;
	private readonly List<RectTransform> _trainDotPool = new();
	private readonly List<Vector2> _trainTargetPos = new();

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	protected override void OnDestroy() {
		if (_mapTexture != null) {
			Destroy(_mapTexture);
			_mapTexture = null;
		}
		base.OnDestroy();
	}

	protected override void BuildMainScreen(RectTransform viewport) {
		RectTransform surface = CircuitboardUi.CreateMaskedSurface(
			viewport, TransitMapRenderer.MapBg, "TransitSurface", new RectOffset(22, 22, 16, 14), spacing: 6f);

		// Concept-art style header: bold network title + tracked subtitle on left, monorail emblem on right
		GameObject headerRow = ScreenBuilder.CreateRow(surface, "HeaderBar", height: 52f, spacing: 12f);
		GameObject titleCol = ScreenBuilder.CreateColumn(headerRow.transform, "TitleCol", spacing: 2f);
		titleCol.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_headerLabel = UiPrimitives.CreateLabel(
			titleCol.transform, (MapTitle ?? "TRANSIT MAP").ToUpperInvariant(), 26f, ScreenTheme.TextPrimary, FontStyles.Bold);
		_headerLabel.characterSpacing = 1.6f;
		_headerLabel.enableWordWrapping = false;
		_headerLabel.overflowMode = TextOverflowModes.Ellipsis;
		_headerLabel.raycastTarget = false;
		UiPrimitives.SetFixedHeight(_headerLabel.gameObject.AddComponent<LayoutElement>(), 30f, flexibleWidth: 1f);

		TextMeshProUGUI subtitle = UiPrimitives.CreateLabel(
			titleCol.transform, "MONORAIL NETWORK", 12f, ScreenTheme.TextMuted, FontStyles.Normal);
		subtitle.characterSpacing = 3.2f;
		subtitle.enableWordWrapping = false;
		subtitle.raycastTarget = false;
		UiPrimitives.SetFixedHeight(subtitle.gameObject.AddComponent<LayoutElement>(), 16f, flexibleWidth: 1f);

		Texture2D railIconTex = IconRegistry.GetPickerThumbnail(SignIconId.MonorailPassenger);
		if (railIconTex != null) {
			GameObject iconGo = UiPrimitives.CreateChild(headerRow.transform, "MonorailEmblem", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
			UiPrimitives.SetFixedSize(iconGo.GetComponent<LayoutElement>(), 46f, 46f);
			RawImage emblem = iconGo.GetComponent<RawImage>();
			emblem.texture = railIconTex;
			emblem.color = ScreenTheme.VariantLight;
			emblem.raycastTarget = false;
		}

		ScreenBuilder.CreateDivider(surface);

		GameObject stage = UiPrimitives.CreateChild(surface, "TubeStage", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
		LayoutElement le = stage.GetComponent<LayoutElement>();
		le.flexibleWidth = 1f;
		le.flexibleHeight = 1f;
		_mapImage = stage.GetComponent<RawImage>();
		_mapImage.raycastTarget = false;

		GameObject labelsGo = UiPrimitives.CreateChild(stage.transform, "StationLabels", typeof(RectTransform));
		_labelOverlay = labelsGo.GetComponent<RectTransform>();
		UiPrimitives.StretchFull(_labelOverlay);

		GameObject trainsGo = UiPrimitives.CreateChild(stage.transform, "LiveTrains", typeof(RectTransform));
		_trainDotOverlay = trainsGo.GetComponent<RectTransform>();
		UiPrimitives.StretchFull(_trainDotOverlay);

		// Floating top-left legend card (concept-art style, auto-sized to active lines)
		_legendCard = UiPrimitives.CreateChild(
			stage.transform, "LegendCard",
			typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
		RectTransform legendRt = _legendCard.GetComponent<RectTransform>();
		legendRt.anchorMin = new Vector2(0f, 1f);
		legendRt.anchorMax = new Vector2(0f, 1f);
		legendRt.pivot = new Vector2(0f, 1f);
		legendRt.anchoredPosition = new Vector2(10f, -10f);
		UiPrimitives.ConfigureSlicedImage(
			_legendCard.GetComponent<Image>(), ScreenAssets.DropdownPopup, new Color(1f, 1f, 1f, 0.92f));
		VerticalLayoutGroup legendLayout = _legendCard.GetComponent<VerticalLayoutGroup>();
		legendLayout.padding = new RectOffset(11, 12, 8, 8);
		legendLayout.spacing = 5f;
		legendLayout.childControlWidth = true;
		legendLayout.childControlHeight = true;
		legendLayout.childForceExpandWidth = false;
		legendLayout.childForceExpandHeight = false;
		ContentSizeFitter legendFitter = _legendCard.GetComponent<ContentSizeFitter>();
		legendFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		legendFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		_legendList = _legendCard.transform;
		_legendCard.SetActive(false);

		_emptyHint = UiPrimitives.CreateLabel(
			stage.transform,
			"NO ROUTES CONFIGURED",
			15f, ScreenTheme.TextMuted, FontStyles.Bold);
		_emptyHint.alignment = TextAlignmentOptions.Center;
		_emptyHint.enableWordWrapping = true;
		_emptyHint.raycastTarget = false;
		UiPrimitives.StretchFull(_emptyHint.rectTransform, paddingX: 20f, paddingY: 20f);

		RefreshTopologyAndRedraw();
	}

	protected override void BuildConfigScreen(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Transit Map");
		GameObject tabBar = ScreenButtonBuilder.CreateTabBar(hdrRow.transform, "Tabs", height: 26f);
		_linesTabBtn = ScreenButtonBuilder.CreateTab(tabBar.transform, "Lines", () => SetConfigTab(false), width: 78f);
		_stationsTabBtn = ScreenButtonBuilder.CreateTab(tabBar.transform, "Stops", () => SetConfigTab(true), width: 78f);

		GameObject actionRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 32f, spacing: 6f);
		ScreenButtonBuilder.Create(actionRow.transform, "Refresh Rail", () => {
			RefreshTopologyAndRedraw();
			RebuildConfigList();
			BroadcastConfig();
		}, height: 32f, width: 130f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(actionRow.transform, "Map Title", "TRANSIT MAP", MapTitle, submitted => {
			MapTitle = string.IsNullOrWhiteSpace(submitted) ? "TRANSIT MAP" : submitted.Trim();
			ScreenInputBuilder.SetPromptValue(_titlePromptButton, MapTitle);
			if (_headerLabel != null) _headerLabel.text = MapTitle.ToUpperInvariant();
			BroadcastConfig();
		}, height: 32f);
		_titlePromptButton = titleBtn;

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_configListContent = content;

		// Sub-page for editing a single line (name, visibility, vanilla palette colour)
		_editLinePage = ScreenBuilder.CreatePage(viewport, "EditLinePage");
		CircuitboardUi.CreateSubPageHeader(_editLinePage.transform, "EDIT LINE", () => ShowConfigPage(editLine: false), "EditLineHeader");

		var (nameBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editLinePage.transform, "Line Name", "Enter line name...", string.Empty, submitted => {
				LineConfig line = GetEditingLine();
				if (line == null) return;
				if (string.IsNullOrWhiteSpace(submitted)) {
					RefreshEditLineWidgets();
					return;
				}
				line.Name = submitted.Trim();
				RefreshEditLineWidgets();
				RedrawMap();
				RebuildConfigList();
				BroadcastConfig();
			}, height: 32f);
		_editLineNameButton = nameBtn;

		_editLineVisToggle = ScreenButtonBuilder.CreateToggle(_editLinePage.transform, "Visible on Map", true, isOn => {
			LineConfig line = GetEditingLine();
			if (line == null || line.Enabled == isOn) return;
			line.Enabled = isOn;
			RedrawMap();
			RebuildConfigList();
			BroadcastConfig();
		}, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editLinePage.transform, "Line Colour");
		_editLineSwatches = ScreenInputBuilder.CreateColorSwatchStrip(
			_editLinePage.transform, TransitPalette.GetSelectableColors(), TransitPalette.DefaultIndex, idx => {
				LineConfig line = GetEditingLine();
				if (line == null) return;
				line.ColorIndex = idx;
				RefreshEditLineWidgets();
				RedrawMap();
				RebuildConfigList();
				BroadcastConfig();
			});

		UiPrimitives.AddFlexSpacer(_editLinePage.transform);

		ShowConfigPage(editLine: false);
		SetConfigTab(false);
	}

	private LineConfig GetEditingLine() =>
		(_editingLineIndex >= 0 && _editingLineIndex < Lines.Count) ? Lines[_editingLineIndex] : null;

	private void ShowConfigPage(bool editLine) {
		if (!editLine) _editingLineIndex = -1;
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editLine);
		if (_editLinePage != null) _editLinePage.SetActive(editLine);
		if (editLine) RefreshEditLineWidgets();
	}

	private void OpenLineEditor(int lineIndex) {
		if (lineIndex < 0 || lineIndex >= Lines.Count) return;
		_editingLineIndex = lineIndex;
		ShowConfigPage(editLine: true);
	}

	private void RefreshEditLineWidgets() {
		LineConfig line = GetEditingLine();
		if (line == null) {
			ShowConfigPage(editLine: false);
			return;
		}
		ScreenInputBuilder.SetPromptValue(_editLineNameButton, line.Name);
		if (_editLineVisToggle != null) ScreenButtonBuilder.SetToggleState(_editLineVisToggle, line.Enabled);
		if (_editLineSwatches != null) ScreenInputBuilder.SetColorSwatchSelected(_editLineSwatches, line.ColorIndex);
	}

	private void SetConfigTab(bool stationsTab) {
		_showingStationsTab = stationsTab;
		ScreenButtonBuilder.SetTabActive(_linesTabBtn, !stationsTab);
		ScreenButtonBuilder.SetTabActive(_stationsTabBtn, stationsTab);
		RebuildConfigList();
	}

	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x > 32f && virtualSize.y > 32f) {
			_lastViewportSize = virtualSize;
			RedrawMap();
		}
	}

	private void RefreshTopologyAndRedraw() {
		_cachedRoutes = MonorailTopologyReader.ReadRoutes();

		int nextColor = Lines.Count;
		foreach (var route in _cachedRoutes) {
			if (!Lines.Any(l => l.RouteId == route.RouteId)) {
				Lines.Add(new LineConfig {
					RouteId = route.RouteId,
					Enabled = true,
					Name = $"Line {Lines.Count + 1}",
					ColorIndex = (nextColor++) % TransitPalette.Count
				});
			}

			foreach (var stop in route.Stops) {
				if (!Stations.Any(s => s.ReferenceId == stop.ReferenceId)) {
					Stations.Add(new StationConfig {
						ReferenceId = stop.ReferenceId,
						Enabled = true,
						DisplayName = stop.Name,
						MergeGroup = string.Empty
					});
				}
			}
		}

		RedrawMap();
	}

	private void RebuildConfigList() {
		if (_configListContent == null) return;
		UiPrimitives.ClearChildren(_configListContent);

		if (!_showingStationsTab) {
			BuildLinesConfigList();
		} else {
			BuildStationsConfigList();
		}
	}

	private void BuildLinesConfigList() {
		if (Lines.Count == 0) {
			UiPrimitives.CreateLabel(_configListContent, "No routes found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}
		for (int i = 0; i < Lines.Count; i++) {
			int lineIdx = i;
			LineConfig line = Lines[i];
			CircuitboardUi.CreateColoredToggleRow(
				_configListContent,
				$"Line_{line.RouteId}",
				isOn: line.Enabled,
				TransitPalette.GetColor(line.ColorIndex),
				line.Name,
				onToggle: () => {
					line.Enabled = !line.Enabled;
					RedrawMap();
					RebuildConfigList();
					BroadcastConfig();
				},
				onSelect: () => OpenLineEditor(lineIdx));
		}
	}

	private void BuildStationsConfigList() {
		if (Stations.Count == 0) {
			UiPrimitives.CreateLabel(_configListContent, "No stations found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}
		foreach (StationConfig st in Stations) {
			GameObject row = ScreenBuilder.CreateRow(_configListContent, $"Stop_{st.ReferenceId}", height: 30f, spacing: 5f);
			ScreenButtonBuilder.Create(row.transform, st.Enabled ? "ON" : "OFF", () => {
				st.Enabled = !st.Enabled;
				RedrawMap();
				RebuildConfigList();
				BroadcastConfig();
			}, height: 28f, width: 46f, st.Enabled ? ScreenVariant.Success : ScreenVariant.Neutral);

			string labelText = string.IsNullOrWhiteSpace(st.MergeGroup) ? st.DisplayName : $"{st.DisplayName} [{st.MergeGroup}]";
			ScreenButtonBuilder.Create(row.transform, labelText, () => {
				TextPromptModal.Show("Rename Station", st.DisplayName, submitted => {
					if (!string.IsNullOrWhiteSpace(submitted)) {
						st.DisplayName = submitted.Trim();
						RedrawMap();
						RebuildConfigList();
						BroadcastConfig();
					}
				}, placeholder: "Enter station name...", owner: ConfigScreenRoot != null ? ConfigScreenRoot.transform : transform);
			}, height: 28f, width: -1f, ScreenVariant.Neutral);

			ScreenButtonBuilder.Create(row.transform, "Merge", () => {
				TextPromptModal.Show("Merge Group", st.MergeGroup, submitted => {
					st.MergeGroup = (submitted ?? string.Empty).Trim();
					RedrawMap();
					RebuildConfigList();
					BroadcastConfig();
				}, placeholder: "Group name (blank to clear)", owner: ConfigScreenRoot != null ? ConfigScreenRoot.transform : transform);
			}, height: 28f, width: 76f, string.IsNullOrWhiteSpace(st.MergeGroup) ? ScreenVariant.Neutral : ScreenVariant.Light);
		}
	}

	private static string GetNodeKey(StationConfig st) =>
		!string.IsNullOrWhiteSpace(st.MergeGroup) ? $"M:{st.MergeGroup}" : $"S:{st.ReferenceId}";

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
			if (_emptyHint != null) _emptyHint.gameObject.SetActive(true);
			_mapImage.texture = null;
			_mapImage.color = Color.clear;
			return;
		}
		if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
		_mapImage.color = Color.white;

		Texture2D tex = EnsureCanvasTexture(ref _mapTexture, _lastViewportSize, minAspect: 0.6f);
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

		UpdateLiveTrainDots();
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

	private void Update() {
		if (!IsScreenVisibleToPlayer()) return;

		// Smoothly glide active train pips toward their latest polled schematic coordinates.
		float glide = 1f - Mathf.Exp(-10f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
		for (int i = 0; i < _trainDotPool.Count && i < _trainTargetPos.Count; i++) {
			RectTransform rt = _trainDotPool[i];
			if (rt == null || !rt.gameObject.activeSelf) continue;
			Vector2 next = Vector2.Lerp(rt.anchorMin, _trainTargetPos[i], glide);
			rt.anchorMin = next;
			rt.anchorMax = next;
		}

		if (Time.unscaledTime < _nextTrainPollTime) return;
		_nextTrainPollTime = Time.unscaledTime + TrainPollInterval;

		// Mon-O-Rail rebuilds TrainRouteManager.Routes after DeserializeSave, so hydrate
		// automatically on the first visible poll once routes become available.
		if (_cachedRoutes.Count == 0) {
			var routes = MonorailTopologyReader.ReadRoutes();
			if (routes.Count > 0) {
				RefreshTopologyAndRedraw();
				return;
			}
		}

		UpdateLiveTrainDots();
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowConfigPage(editLine: false);
			if (_cachedRoutes.Count == 0) {
				RefreshTopologyAndRedraw();
			}
			RebuildConfigList();
		}
	}

	/// <summary>
	/// Renders live train pips along the schematic lines for trains operating on this map's routes.
	/// </summary>
	private void UpdateLiveTrainDots() {
		if (_trainDotOverlay == null || _nodeNormPos.Count == 0) return;

		List<MonorailTopologyReader.LiveTrainInfo> trains = MonorailTopologyReader.ReadLiveTrains();
		int activeDots = 0;

		for (int i = 0; i < trains.Count; i++) {
			var train = trains[i];
			if (!TryResolveTrainTargetNode(train, out var route, out string destKey, out Vector2 destPos)) {
				continue;
			}

			Vector2 dotPos = InterpolateTrainPosition(train, route, destKey, destPos);
			RectTransform rt;
			bool freshlyActivated = false;
			if (activeDots < _trainDotPool.Count) {
				rt = _trainDotPool[activeDots];
				if (!rt.gameObject.activeSelf) {
					rt.gameObject.SetActive(true);
					freshlyActivated = true;
				}
				_trainTargetPos[activeDots] = dotPos;
			} else {
				GameObject dot = UiPrimitives.CreateChild(_trainDotOverlay, $"TrainDot_{activeDots}", typeof(RectTransform), typeof(Image));
				rt = dot.GetComponent<RectTransform>();
				rt.pivot = new Vector2(0.5f, 0.5f);
				rt.anchoredPosition = Vector2.zero;
				rt.sizeDelta = new Vector2(16f, 16f);
				Image casing = dot.GetComponent<Image>();
				casing.sprite = ScreenAssets.CircleFill;
				casing.color = ScreenTheme.TextDark;
				casing.raycastTarget = false;

				GameObject coreGo = UiPrimitives.CreateChild(dot.transform, "Core", typeof(RectTransform), typeof(Image));
				UiPrimitives.StretchFull(coreGo.GetComponent<RectTransform>(), paddingX: 2.5f, paddingY: 2.5f);
				Image core = coreGo.GetComponent<Image>();
				core.sprite = ScreenAssets.CircleFill;
				core.color = new Color(1f, 0.86f, 0.22f, 1f);
				core.raycastTarget = false;

				_trainDotPool.Add(rt);
				_trainTargetPos.Add(dotPos);
				freshlyActivated = true;
			}

			if (freshlyActivated) {
				rt.anchorMin = dotPos;
				rt.anchorMax = dotPos;
			}
			activeDots++;
		}

		for (int i = activeDots; i < _trainDotPool.Count; i++) {
			if (_trainDotPool[i] != null && _trainDotPool[i].gameObject.activeSelf) {
				_trainDotPool[i].gameObject.SetActive(false);
			}
		}
	}

	private bool TryResolveTrainTargetNode(
		MonorailTopologyReader.LiveTrainInfo train,
		out MonorailTopologyReader.RouteInfo route,
		out string destKey,
		out Vector2 destPos
	) {
		route = _cachedRoutes.FirstOrDefault(r => r.RouteId == train.RouteId);
		destKey = null;
		destPos = Vector2.zero;

		// 1. Primary: match by RouteJunctionIndex on the train's route (survives station renames).
		if (route != null && train.TargetJunctionIndex >= 0) {
			var targetStop = route.Stops.FirstOrDefault(s => s.RouteJunctionIndex == train.TargetJunctionIndex);
			if (targetStop != null
				&& _stopIdToNodeKey.TryGetValue(targetStop.ReferenceId, out string keyByIdx)
				&& _nodeNormPos.TryGetValue(keyByIdx, out Vector2 posByIdx)) {
				destKey = keyByIdx;
				destPos = posByIdx;
				return true;
			}
		}

		// 2. Fallback: match by TargetStationName.
		if (!string.IsNullOrWhiteSpace(train.TargetStationName)
			&& _stopNameToNodeKey.TryGetValue(train.TargetStationName, out string keyByName)
			&& _nodeNormPos.TryGetValue(keyByName, out Vector2 posByName)) {
			destKey = keyByName;
			destPos = posByName;
			return true;
		}

		// 3. Fallback for parked/idle trains on a visible route: anchor to nearest visible stop on that route.
		if (route != null) {
			float bestDist = float.MaxValue;
			foreach (var s in route.Stops) {
				if (!_stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !_nodeNormPos.TryGetValue(k, out Vector2 p)) {
					continue;
				}
				float d = Vector3.Distance(train.WorldPosition, s.WorldPosition);
				if (d < bestDist) {
					bestDist = d;
					destKey = k;
					destPos = p;
				}
			}
			return destKey != null;
		}

		return false;
	}

	private Vector2 InterpolateTrainPosition(
		MonorailTopologyReader.LiveTrainInfo train,
		MonorailTopologyReader.RouteInfo route,
		string destKey,
		Vector2 destPos
	) {
		if (route == null || route.Stops.Count < 2) return destPos;

		// Find the destination stop and the nearest OTHER stop on the route so progress smoothly
		// traverses 0..1 across the entire segment instead of snapping at the midpoint.
		MonorailTopologyReader.StationStopInfo destStop = null;
		MonorailTopologyReader.StationStopInfo otherStop = null;
		float bestOtherDist = float.MaxValue;

		foreach (var s in route.Stops) {
			if (!_stopIdToNodeKey.TryGetValue(s.ReferenceId, out string k) || !_nodeNormPos.ContainsKey(k)) {
				continue;
			}
			if (k == destKey) {
				if (destStop == null || Vector3.Distance(train.WorldPosition, s.WorldPosition) < Vector3.Distance(train.WorldPosition, destStop.WorldPosition)) {
					destStop = s;
				}
			} else {
				float d = Vector3.Distance(train.WorldPosition, s.WorldPosition);
				if (d < bestOtherDist) {
					bestOtherDist = d;
					otherStop = s;
				}
			}
		}

		if (destStop == null || otherStop == null
			|| !_stopIdToNodeKey.TryGetValue(otherStop.ReferenceId, out string otherKey)
			|| !_nodeNormPos.TryGetValue(otherKey, out Vector2 otherPos)) {
			return destPos;
		}

		float distToDest = Vector3.Distance(train.WorldPosition, destStop.WorldPosition);
		// Snap dead-centre onto the station roundel when the train is parked/docked at the platform
		// (the locomotive's world position can sit a few metres off the station's pivot).
		if (distToDest <= 6f || (train.SpeedMetersPerSec < 0.25f && distToDest <= 14f)) {
			return destPos;
		}
		if (bestOtherDist <= 6f || (train.SpeedMetersPerSec < 0.25f && bestOtherDist <= 14f)) {
			return otherPos;
		}

		float total = bestOtherDist + distToDest;
		if (total < 0.01f) return destPos;

		return Vector2.Lerp(otherPos, destPos, Mathf.Clamp01(bestOtherDist / total));
	}

	public override void RefreshAfterExternalUpdate() {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, MapTitle);
		RefreshTopologyAndRedraw();
		if (!IsNormalMode) {
			RebuildConfigList();
			if (_editLinePage != null && _editLinePage.activeSelf) {
				RefreshEditLineWidgets();
			}
		}
	}

	public override string SerializePayload() {
		StringBuilder sb = new();
		sb.Append("TMAP1|").Append(PayloadEncoding.Encode(MapTitle ?? "TRANSIT MAP")).Append('|');
		for (int i = 0; i < Lines.Count; i++) {
			if (i > 0) sb.Append(';');
			var l = Lines[i];
			sb.Append(l.RouteId).Append(':').Append(l.Enabled ? '1' : '0').Append(':').Append(l.ColorIndex).Append(':')
				.Append(PayloadEncoding.Encode(l.Name));
		}
		sb.Append('|');
		for (int i = 0; i < Stations.Count; i++) {
			if (i > 0) sb.Append(';');
			var s = Stations[i];
			sb.Append(s.ReferenceId).Append(':').Append(s.Enabled ? '1' : '0').Append(':')
				.Append(PayloadEncoding.Encode(s.DisplayName)).Append(':')
				.Append(PayloadEncoding.Encode(s.MergeGroup));
		}
		return sb.ToString();
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 4 || parts[0] != "TMAP1") return;

		MapTitle = PayloadEncoding.Decode(parts[1], "TRANSIT MAP");

		Lines.Clear();
		if (!string.IsNullOrEmpty(parts[2])) {
			foreach (string tok in parts[2].Split(';')) {
				string[] f = tok.Split(':');
				if (f.Length < 4 || !long.TryParse(f[0], out long rid)) continue;
				if (!int.TryParse(f[2], out int col) || !TransitPalette.IsValid(col)) col = TransitPalette.DefaultIndex;
				Lines.Add(new LineConfig {
					RouteId = rid,
					Enabled = f[1] == "1",
					ColorIndex = col,
					Name = PayloadEncoding.Decode(f[3])
				});
			}
		}

		Stations.Clear();
		if (!string.IsNullOrEmpty(parts[3])) {
			foreach (string tok in parts[3].Split(';')) {
				string[] f = tok.Split(':');
				if (f.Length < 4 || !long.TryParse(f[0], out long sid)) continue;
				Stations.Add(new StationConfig {
					ReferenceId = sid,
					Enabled = f[1] == "1",
					DisplayName = PayloadEncoding.Decode(f[2]),
					MergeGroup = PayloadEncoding.Decode(f[3])
				});
			}
		}
	}
}
