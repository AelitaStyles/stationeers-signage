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
public sealed partial class TransitMapCircuitboard : CircuitboardBase {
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
	public string CurrentStationKey = string.Empty;
	public readonly List<LineConfig> Lines = new();
	public readonly List<StationConfig> Stations = new();

	private List<MonorailTopologyReader.RouteInfo> _cachedRoutes = new();
	private readonly Dictionary<string, Vector2> _nodeNormPos = new();
	private readonly Dictionary<long, string> _stopIdToNodeKey = new();
	private readonly Dictionary<string, string> _stopNameToNodeKey = new(StringComparer.OrdinalIgnoreCase);

	// Live screen widgets
	private Image _headerAccentBar;
	private TextMeshProUGUI _headerLabel;
	private TextMeshProUGUI _subtitleLabel;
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
	private readonly List<float> _trainTargetAngle = new();

	private static Texture2D _trainMarkerTexture;
	private static Sprite _trainMarkerSprite;

	/// <summary>Destroys the shared procedural train marker texture and sprite on plugin shutdown.</summary>
	internal static void ClearStaticResources() {
		if (_trainMarkerSprite != null) {
			Destroy(_trainMarkerSprite);
			_trainMarkerSprite = null;
		}
		if (_trainMarkerTexture != null) {
			Destroy(_trainMarkerTexture);
			_trainMarkerTexture = null;
		}
	}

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
		RectTransform surface = ScreenLayoutBuilder.CreateMaskedSurface(
			viewport, TransitMapRenderer.MapBg, "TransitSurface", new RectOffset(22, 22, 14, 14), spacing: 6f);

		// Top line-colour accent bar (shown in single-line platform diagram mode, like London Underground diagrams).
		GameObject accentBarGo = UiPrimitives.CreateChild(surface, "HeaderAccentBar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		_headerAccentBar = accentBarGo.GetComponent<Image>();
		_headerAccentBar.color = TransitPalette.GetColor(TransitPalette.DefaultIndex);
		_headerAccentBar.raycastTarget = false;
		UiPrimitives.SetFixedHeight(accentBarGo.GetComponent<LayoutElement>(), 6f, flexibleWidth: 1f);
		accentBarGo.SetActive(false);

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

		_subtitleLabel = UiPrimitives.CreateLabel(
			titleCol.transform, "MONORAIL NETWORK", 12f, ScreenTheme.TextMuted, FontStyles.Normal);
		_subtitleLabel.characterSpacing = 3.2f;
		_subtitleLabel.enableWordWrapping = false;
		_subtitleLabel.overflowMode = TextOverflowModes.Ellipsis;
		_subtitleLabel.raycastTarget = false;
		UiPrimitives.SetFixedHeight(_subtitleLabel.gameObject.AddComponent<LayoutElement>(), 16f, flexibleWidth: 1f);

		Texture2D railIconTex = IconRegistry.GetPickerThumbnail(IconRegistry.MonorailPassengerKey);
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
			RedrawMap();
			BroadcastConfig();
		}, height: 32f);
		_titlePromptButton = titleBtn;

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_configListContent = content;

		// Sub-page for editing a single line (name, visibility, vanilla palette colour)
		_editLinePage = ScreenBuilder.CreatePage(viewport, "EditLinePage");
		ScreenLayoutBuilder.CreateSubPageHeader(_editLinePage.transform, "EDIT LINE", () => ShowConfigPage(editLine: false), "EditLineHeader");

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
			ScreenLayoutBuilder.CreateColoredToggleRow(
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

			string nodeKey = GetNodeKey(st);
			bool isHere = !string.IsNullOrEmpty(CurrentStationKey) && CurrentStationKey == nodeKey;
			ScreenButtonBuilder.Create(row.transform, "HERE", () => {
				CurrentStationKey = isHere ? string.Empty : nodeKey;
				RedrawMap();
				RebuildConfigList();
				BroadcastConfig();
			}, height: 28f, width: 52f, isHere ? ScreenVariant.Success : ScreenVariant.Neutral);

			ScreenButtonBuilder.Create(row.transform, "Merge", () => {
				TextPromptModal.Show("Merge Group", st.MergeGroup, submitted => {
					string oldKey = GetNodeKey(st);
					st.MergeGroup = (submitted ?? string.Empty).Trim();
					string newKey = GetNodeKey(st);
					if (!string.IsNullOrEmpty(CurrentStationKey)
						&& CurrentStationKey == oldKey
						&& !Stations.Any(other => GetNodeKey(other) == oldKey)) {
						CurrentStationKey = newKey;
					}
					RedrawMap();
					RebuildConfigList();
					BroadcastConfig();
				}, placeholder: "Group name (blank to clear)", owner: ConfigScreenRoot != null ? ConfigScreenRoot.transform : transform);
			}, height: 28f, width: 64f, string.IsNullOrWhiteSpace(st.MergeGroup) ? ScreenVariant.Neutral : ScreenVariant.Light);
		}
	}

	private static string GetNodeKey(StationConfig st) =>
		!string.IsNullOrWhiteSpace(st.MergeGroup) ? $"M:{st.MergeGroup}" : $"S:{st.ReferenceId}";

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
		if (!string.IsNullOrEmpty(CurrentStationKey)) {
			sb.Append('|').Append(PayloadEncoding.Encode(CurrentStationKey));
		}
		return sb.ToString();
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 4 || parts[0] != "TMAP1") return;

		MapTitle = PayloadEncoding.Decode(parts[1], "TRANSIT MAP");
		CurrentStationKey = parts.Length >= 5 ? PayloadEncoding.Decode(parts[4]) : string.Empty;

		Lines.Clear();
		if (!string.IsNullOrEmpty(parts[2])) {
			foreach (string tok in parts[2].Split(';')) {
				string[] f = tok.Split(':');
				if (f.Length < 4 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long rid)) continue;
				if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int col) || !TransitPalette.IsValid(col)) col = TransitPalette.DefaultIndex;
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
				if (f.Length < 4 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sid)) continue;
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
