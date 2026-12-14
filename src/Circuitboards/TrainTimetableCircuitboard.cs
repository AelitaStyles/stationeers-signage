// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Assets.Scripts;
using Signage.Compat;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Optional Mon-O-Rail Console circuitboard displaying a London Underground / National Rail-style
/// amber LED "Next Trains" timetable for one or more watched station platforms.
/// </summary>
public sealed class TrainTimetableCircuitboard : CircuitboardBase {
	/// <summary>
	/// Configuration for a single Mon-O-Rail station stop monitored by the timetable board.
	/// </summary>
	public sealed class WatchedStop {
		public long ReferenceId;
		public bool Watched;
		public string StationName = string.Empty;
		public string PlatformLabel = "Plat 1";
		public int LineColorIndex = TransitPalette.DefaultIndex;
	}

	public string BoardTitle = "NEXT TRAINS";
	public readonly List<WatchedStop> Stops = new();

	private List<MonorailTopologyReader.RouteInfo> _cachedRoutes = new();
	private readonly Dictionary<long, object> _stopJunctions = new();

	// Live screen widgets
	private TextMeshProUGUI _headerTitle;
	private RectTransform _rowsContainer;
	private TextMeshProUGUI _emptyLabel;
	private int _maxVisibleRows = 4;
	private readonly List<TimetableRowView> _rowViews = new();

	private sealed class TimetableRowView {
		public (long trainId, long stationId) Key;
		public RectTransform Root;
		public CanvasGroup Group;
		public RectTransform SwipeBar;
		public Image DotHalo;
		public Image DotFill;
		public TextMeshProUGUI OrdinalLabel;
		public TextMeshProUGUI DestLabel;
		public TextMeshProUGUI PlatformLabel;
		public TextMeshProUGUI EtaLabel;

		public bool IsBoarding;
		public bool IsExiting;
		public float BoardingProgress;
		public float EnterProgress;
		public float ExitProgress;
		public float CurrentY;
		public float TargetY;
	}

	private const float RowHeight = 38f;
	private const float RowGap = 6f;
	private const float RowPitch = RowHeight + RowGap;
	private const float TopInset = 6f;
	private const float SwipeInDuration = 0.38f;
	private const float SwipeOutDuration = 0.32f;
	private const float FadeInDuration = 0.22f;

	// Config screen widgets
	private GameObject _mainConfigPage;
	private GameObject _editStopPage;
	private Button _titlePromptButton;
	private RectTransform _configListContent;
	private Button _editStationNameButton;
	private Button _editPlatformButton;
	private Toggle _editWatchToggle;
	private List<Image> _editColorSwatches;
	private int _editingStopIndex = -1;

	private float _nextPollTime;
	private const float PollInterval = 0.5f;

	private static readonly Color LedBg = ScreenTheme.LcdBlack;
	private static readonly Color AmberMain = new(1.00f, 0.72f, 0.14f, 1f);
	private static readonly Color AmberDim = new(0.70f, 0.50f, 0.12f, 1f);

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	protected override void BuildMainScreen(RectTransform viewport) {
		ScreenBuilder.SetBackdropColor(MainScreenRoot, LedBg);

		GameObject hdr = ScreenBuilder.CreateRow(viewport, "LedHeader", height: 34f, spacing: 8f);
		_headerTitle = UiPrimitives.CreateLabel(hdr.transform, BoardTitle.ToUpperInvariant(), 22f, AmberMain, FontStyles.Bold);
		_headerTitle.characterSpacing = 2f;
		_headerTitle.alignment = TextAlignmentOptions.MidlineLeft;
		_headerTitle.raycastTarget = false;
		_headerTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		ScreenBuilder.CreateDivider(viewport);

		GameObject rowsGo = UiPrimitives.CreateChild(viewport, "TimetableRows", typeof(RectTransform), typeof(RectMask2D), typeof(LayoutElement));
		LayoutElement le = rowsGo.GetComponent<LayoutElement>();
		le.flexibleWidth = 1f;
		le.flexibleHeight = 1f;
		_rowsContainer = rowsGo.GetComponent<RectTransform>();

		_emptyLabel = UiPrimitives.CreateLabel(
			rowsGo.transform, "No trains due", 20f, AmberDim, FontStyles.Bold);
		_emptyLabel.alignment = TextAlignmentOptions.Center;
		_emptyLabel.raycastTarget = false;
		RectTransform emptyRt = _emptyLabel.rectTransform;
		emptyRt.anchorMin = new Vector2(0f, 1f);
		emptyRt.anchorMax = new Vector2(1f, 1f);
		emptyRt.pivot = new Vector2(0.5f, 1f);
		emptyRt.anchoredPosition = new Vector2(0f, -TopInset);
		emptyRt.sizeDelta = new Vector2(0f, 40f);

		RefreshStations();
		RefreshTimetableRows();
	}

	protected override void BuildConfigScreen(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Timetable");

		GameObject topRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 32f, spacing: 6f);
		ScreenButtonBuilder.Create(topRow.transform, "Refresh Stops", () => {
			RefreshStations();
			RebuildConfigList();
			BroadcastConfig();
		}, height: 32f, width: 132f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(topRow.transform, "Board Title", "NEXT TRAINS", BoardTitle, submitted => {
			BoardTitle = string.IsNullOrWhiteSpace(submitted) ? "NEXT TRAINS" : submitted.Trim();
			ScreenInputBuilder.SetPromptValue(_titlePromptButton, BoardTitle);
			if (_headerTitle != null) _headerTitle.text = BoardTitle.ToUpperInvariant();
			BroadcastConfig();
		}, height: 32f);
		_titlePromptButton = titleBtn;

		ScreenBuilder.CreateSectionHeader(_mainConfigPage.transform, "Platforms");
		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_configListContent = content;

		// Sub-page for editing a single platform/station (name, platform label, watched toggle, line colour)
		_editStopPage = ScreenBuilder.CreatePage(viewport, "EditStopPage");
		ScreenLayoutBuilder.CreateSubPageHeader(_editStopPage.transform, "EDIT PLATFORM", () => ShowConfigPage(editStop: false), "EditStopHeader");

		var (stationBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editStopPage.transform, "Station Name", "Enter station name...", string.Empty, submitted => {
				WatchedStop stop = GetEditingStop();
				if (stop == null) return;
				if (string.IsNullOrWhiteSpace(submitted)) {
					RefreshEditStopWidgets();
					return;
				}
				stop.StationName = submitted.Trim();
				RefreshEditStopWidgets();
				RefreshTimetableRows();
				RebuildConfigList();
				BroadcastConfig();
			}, height: 32f);
		_editStationNameButton = stationBtn;

		var (platBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editStopPage.transform, "Platform Label", "e.g. Plat 1", string.Empty, submitted => {
				WatchedStop stop = GetEditingStop();
				if (stop == null) return;
				if (string.IsNullOrWhiteSpace(submitted)) {
					RefreshEditStopWidgets();
					return;
				}
				stop.PlatformLabel = submitted.Trim();
				RefreshEditStopWidgets();
				RefreshTimetableRows();
				RebuildConfigList();
				BroadcastConfig();
			}, height: 32f);
		_editPlatformButton = platBtn;

		_editWatchToggle = ScreenButtonBuilder.CreateToggle(_editStopPage.transform, "Watch Platform", true, isOn => {
			WatchedStop stop = GetEditingStop();
			if (stop == null || stop.Watched == isOn) return;
			stop.Watched = isOn;
			RefreshTimetableRows();
			RebuildConfigList();
			BroadcastConfig();
		}, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editStopPage.transform, "Line Colour");
		_editColorSwatches = ScreenInputBuilder.CreateColorSwatchStrip(
			_editStopPage.transform, TransitPalette.GetSelectableColors(), TransitPalette.DefaultIndex, idx => {
				WatchedStop stop = GetEditingStop();
				if (stop == null) return;
				stop.LineColorIndex = idx;
				RefreshEditStopWidgets();
				RefreshTimetableRows();
				RebuildConfigList();
				BroadcastConfig();
			});

		UiPrimitives.AddFlexSpacer(_editStopPage.transform);

		ShowConfigPage(editStop: false);
		RebuildConfigList();
	}

	private WatchedStop GetEditingStop() =>
		(_editingStopIndex >= 0 && _editingStopIndex < Stops.Count) ? Stops[_editingStopIndex] : null;

	private void ShowConfigPage(bool editStop) {
		if (!editStop) _editingStopIndex = -1;
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editStop);
		if (_editStopPage != null) _editStopPage.SetActive(editStop);
		if (editStop) RefreshEditStopWidgets();
	}

	private void OpenStopEditor(int stopIndex) {
		if (stopIndex < 0 || stopIndex >= Stops.Count) return;
		_editingStopIndex = stopIndex;
		ShowConfigPage(editStop: true);
	}

	private void RefreshEditStopWidgets() {
		WatchedStop stop = GetEditingStop();
		if (stop == null) {
			ShowConfigPage(editStop: false);
			return;
		}
		ScreenInputBuilder.SetPromptValue(_editStationNameButton, stop.StationName);
		ScreenInputBuilder.SetPromptValue(_editPlatformButton, stop.PlatformLabel);
		if (_editWatchToggle != null) ScreenButtonBuilder.SetToggleState(_editWatchToggle, stop.Watched);
		if (_editColorSwatches != null) ScreenInputBuilder.SetColorSwatchSelected(_editColorSwatches, stop.LineColorIndex);
	}

	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		_maxVisibleRows = Mathf.Clamp(Mathf.FloorToInt((virtualSize.y - 80f) / 48f), 3, 10);
		RefreshTimetableRows();
	}

	private void RefreshStations() {
		_cachedRoutes = MonorailTopologyReader.ReadRoutes();
		_stopJunctions.Clear();

		int idx = 0;
		foreach (var route in _cachedRoutes) {
			foreach (var stop in route.Stops) {
				if (stop.JunctionObject != null) {
					_stopJunctions[stop.ReferenceId] = stop.JunctionObject;
				}
				if (!Stops.Any(s => s.ReferenceId == stop.ReferenceId)) {
					Stops.Add(new WatchedStop {
						ReferenceId = stop.ReferenceId,
						Watched = Stops.Count == 0,
						StationName = stop.Name,
						PlatformLabel = $"Plat {(idx % 4) + 1}",
						LineColorIndex = idx % TransitPalette.Count
					});
					idx++;
				}
			}
		}
	}

	private void RebuildConfigList() {
		if (_configListContent == null) return;
		UiPrimitives.ClearChildren(_configListContent);

		if (Stops.Count == 0) {
			UiPrimitives.CreateLabel(_configListContent, "No stations found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}

		for (int i = 0; i < Stops.Count; i++) {
			int stopIdx = i;
			WatchedStop stop = Stops[i];
			string rowLabel = string.IsNullOrWhiteSpace(stop.PlatformLabel)
				? stop.StationName
				: $"{stop.StationName}  ({stop.PlatformLabel})";
			ScreenLayoutBuilder.CreateColoredToggleRow(
				_configListContent,
				$"Stop_{stop.ReferenceId}",
				isOn: stop.Watched,
				TransitPalette.GetColor(stop.LineColorIndex),
				rowLabel,
				onToggle: () => {
					stop.Watched = !stop.Watched;
					RefreshTimetableRows();
					RebuildConfigList();
					BroadcastConfig();
				},
				onSelect: () => OpenStopEditor(stopIdx));
		}
	}

	private void Update() {
		if (!IsScreenVisibleToPlayer()) return;

		AnimateRows(Time.unscaledDeltaTime);

		if (Time.unscaledTime < _nextPollTime) return;
		_nextPollTime = Time.unscaledTime + PollInterval;
		RefreshTimetableRows();
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowConfigPage(editStop: false);
			if (_stopJunctions.Count == 0) {
				RefreshStations();
			}
			RebuildConfigList();
		}
	}

	private void AnimateRows(float dt) {
		if (_rowViews.Count == 0 || _rowsContainer == null) return;
		float clampedDt = Mathf.Min(dt, 0.05f);
		float containerWidth = Mathf.Max(320f, _rowsContainer.rect.width + 24f);
		float yLerp = 1f - Mathf.Exp(-11f * clampedDt);

		for (int i = _rowViews.Count - 1; i >= 0; i--) {
			TimetableRowView row = _rowViews[i];
			if (row.Root == null) {
				_rowViews.RemoveAt(i);
				continue;
			}

			// Smooth vertical slide into target slot
			row.CurrentY = Mathf.Abs(row.TargetY - row.CurrentY) < 0.25f
				? row.TargetY
				: Mathf.Lerp(row.CurrentY, row.TargetY, yLerp);

			// Smooth boarding amber highlight swipe-in / swipe-out
			float targetBoard = row.IsBoarding ? 1f : 0f;
			if (!Mathf.Approximately(row.BoardingProgress, targetBoard)) {
				row.BoardingProgress = Mathf.MoveTowards(row.BoardingProgress, targetBoard, clampedDt / SwipeInDuration);
				ApplyBoardingVisuals(row);
			}

			if (row.IsExiting) {
				row.ExitProgress = Mathf.MoveTowards(row.ExitProgress, 1f, clampedDt / SwipeOutDuration);
				float eased = row.ExitProgress * row.ExitProgress * row.ExitProgress; // cubic ease-in
				row.Root.anchoredPosition = new Vector2(containerWidth * eased, row.CurrentY);
				if (row.Group != null) row.Group.alpha = 1f - row.ExitProgress;

				if (row.ExitProgress >= 1f) {
					Destroy(row.Root.gameObject);
					_rowViews.RemoveAt(i);
				}
			} else {
				if (row.EnterProgress < 1f) {
					row.EnterProgress = Mathf.MoveTowards(row.EnterProgress, 1f, clampedDt / FadeInDuration);
					if (row.Group != null) row.Group.alpha = row.EnterProgress;
				}
				row.Root.anchoredPosition = new Vector2(0f, row.CurrentY);
			}
		}

		// Show empty state once all exiting rows have finished swiping out
		if (_emptyLabel != null && _rowViews.Count == 0 && !_emptyLabel.gameObject.activeSelf) {
			_emptyLabel.gameObject.SetActive(true);
		}
	}

	private static void ApplyBoardingVisuals(TimetableRowView row) {
		float t = row.BoardingProgress;
		float eased = 1f - (1f - t) * (1f - t) * (1f - t); // cubic ease-out

		if (row.SwipeBar != null) {
			row.SwipeBar.anchorMax = new Vector2(eased, 1f);
		}

		// Cross-fade text from amber to crisp black once the yellow highlight sweeps past the midpoint
		float inkBlend = Mathf.SmoothStep(0.25f, 0.65f, eased);
		Color mainInk = Color.Lerp(AmberMain, ScreenTheme.TextDark, inkBlend);
		Color dimInk = Color.Lerp(AmberDim, ScreenTheme.TextDark, inkBlend);

		if (row.OrdinalLabel != null) row.OrdinalLabel.color = dimInk;
		if (row.DestLabel != null) row.DestLabel.color = mainInk;
		if (row.PlatformLabel != null) row.PlatformLabel.color = dimInk;
		if (row.EtaLabel != null) row.EtaLabel.color = mainInk;
		if (row.DotHalo != null) row.DotHalo.color = new Color(ScreenTheme.TextDark.r, ScreenTheme.TextDark.g, ScreenTheme.TextDark.b, inkBlend * 0.85f);
	}

	private TimetableRowView CreateRowView((long trainId, long stationId) key, float initialY, bool startBoarding) {
		GameObject rowGo = UiPrimitives.CreateChild(
			_rowsContainer, $"Row_{key.trainId}_{key.stationId}",
			typeof(RectTransform), typeof(CanvasGroup));
		RectTransform rt = rowGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(1f, 1f);
		rt.pivot = new Vector2(0.5f, 1f);
		rt.offsetMin = new Vector2(4f, 0f);
		rt.offsetMax = new Vector2(-4f, 0f);
		rt.sizeDelta = new Vector2(-8f, RowHeight);
		rt.anchoredPosition = new Vector2(0f, initialY);

		CanvasGroup group = rowGo.GetComponent<CanvasGroup>();
		group.alpha = 0f;
		group.blocksRaycasts = false;
		group.interactable = false;

		// Left-to-right swiping yellow boarding highlight bar
		GameObject barGo = UiPrimitives.CreateChild(rowGo.transform, "BoardingBar", typeof(RectTransform), typeof(Image));
		RectTransform barRt = barGo.GetComponent<RectTransform>();
		barRt.anchorMin = new Vector2(0f, 0f);
		barRt.anchorMax = new Vector2(startBoarding ? 1f : 0f, 1f);
		barRt.offsetMin = Vector2.zero;
		barRt.offsetMax = Vector2.zero;
		Image barImg = UiPrimitives.ConfigureSlicedImage(barGo.GetComponent<Image>(), ScreenAssets.FlatFill, AmberMain);
		barImg.raycastTarget = false;

		// Inner horizontal layout for row content
		GameObject contentGo = UiPrimitives.CreateChild(rowGo.transform, "Content", typeof(RectTransform), typeof(HorizontalLayoutGroup));
		UiPrimitives.StretchFull(contentGo.GetComponent<RectTransform>());
		UiPrimitives.ConfigureHorizontalLayout(
			contentGo.GetComponent<HorizontalLayoutGroup>(),
			spacing: 8f,
			padding: new RectOffset(8, 8, 2, 2),
			alignment: TextAnchor.MiddleLeft);

		TextMeshProUGUI ord = UiPrimitives.CreateLabel(contentGo.transform, "1st", 16f, AmberDim, FontStyles.Bold);
		ord.raycastTarget = false;
		UiPrimitives.SetFixedSize(ord.gameObject.AddComponent<LayoutElement>(), 36f, 34f);

		// Line colour dot with dark contrast halo that fades in only when boarding on yellow
		GameObject dotHaloGo = UiPrimitives.CreateChild(contentGo.transform, "LineDotHalo", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(dotHaloGo.GetComponent<LayoutElement>(), 16f, 16f);
		Image dotHalo = dotHaloGo.GetComponent<Image>();
		dotHalo.sprite = ScreenAssets.CircleFill;
		dotHalo.color = Color.clear;
		dotHalo.raycastTarget = false;

		GameObject dotFillGo = UiPrimitives.CreateChild(dotHaloGo.transform, "Fill", typeof(RectTransform), typeof(Image));
		UiPrimitives.StretchFull(dotFillGo.GetComponent<RectTransform>(), paddingX: 1.5f, paddingY: 1.5f);
		Image dotFill = dotFillGo.GetComponent<Image>();
		dotFill.sprite = ScreenAssets.CircleFill;
		dotFill.raycastTarget = false;

		TextMeshProUGUI dest = UiPrimitives.CreateLabel(contentGo.transform, string.Empty, 19f, AmberMain, FontStyles.Bold);
		dest.enableWordWrapping = false;
		dest.overflowMode = TextOverflowModes.Ellipsis;
		dest.raycastTarget = false;
		dest.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		TextMeshProUGUI plat = UiPrimitives.CreateLabel(contentGo.transform, string.Empty, 15f, AmberDim, FontStyles.Bold);
		plat.alignment = TextAlignmentOptions.MidlineRight;
		plat.raycastTarget = false;
		UiPrimitives.SetFixedSize(plat.gameObject.AddComponent<LayoutElement>(), 68f, 34f);

		TextMeshProUGUI eta = UiPrimitives.CreateLabel(contentGo.transform, string.Empty, 19f, AmberMain, FontStyles.Bold);
		eta.alignment = TextAlignmentOptions.MidlineRight;
		eta.enableWordWrapping = false;
		eta.raycastTarget = false;
		UiPrimitives.SetFixedSize(eta.gameObject.AddComponent<LayoutElement>(), 108f, 34f);

		TimetableRowView view = new() {
			Key = key,
			Root = rt,
			Group = group,
			SwipeBar = barRt,
			DotHalo = dotHalo,
			DotFill = dotFill,
			OrdinalLabel = ord,
			DestLabel = dest,
			PlatformLabel = plat,
			EtaLabel = eta,
			IsBoarding = startBoarding,
			BoardingProgress = 0f,
			EnterProgress = 0f,
			CurrentY = initialY,
			TargetY = initialY
		};
		ApplyBoardingVisuals(view);
		return view;
	}

	private void RefreshTimetableRows() {
		if (_rowsContainer == null) return;
		if (_headerTitle != null) _headerTitle.text = (BoardTitle ?? "NEXT TRAINS").ToUpperInvariant();

		List<WatchedStop> watched = Stops.Where(s => s.Watched).ToList();
		if (watched.Count == 0) {
			MarkAllRowsExiting();
			if (_emptyLabel != null) {
				_emptyLabel.text = "No platforms selected";
				if (_rowViews.Count == 0) _emptyLabel.gameObject.SetActive(true);
			}
			return;
		}

		bool showPlatformCol = watched.Count > 1;
		Dictionary<long, WatchedStop> watchedById = new(watched.Count);
		Dictionary<long, object> watchedJunctions = new(watched.Count);
		foreach (WatchedStop w in watched) {
			watchedById[w.ReferenceId] = w;
			if (_stopJunctions.TryGetValue(w.ReferenceId, out object junc) && MonorailTopologyReader.IsJunctionAlive(junc)) {
				watchedJunctions[w.ReferenceId] = junc;
			}
		}

		// Re-read topology if saved stops haven't resolved their live junction objects yet (e.g. fresh load).
		if (watchedJunctions.Count == 0 && watched.Count > 0) {
			RefreshStations();
			foreach (WatchedStop w in watched) {
				if (_stopJunctions.TryGetValue(w.ReferenceId, out object junc) && MonorailTopologyReader.IsJunctionAlive(junc)) {
					watchedJunctions[w.ReferenceId] = junc;
				}
			}
		}

		var inbound = MonorailTopologyReader.ReadInboundArrivals(watchedJunctions);
		List<(long trainId, long stationId, double etaSec, bool isBoarding, string trainName, string plat, string etaText, Color lineCol)> arrivals = new(inbound.Count);

		foreach (var info in inbound) {
			if (!watchedById.TryGetValue(info.StationReferenceId, out WatchedStop match)) continue;
			string etaText = info.IsBoarding ? "Boarding" : FormatEta(info.EtaSeconds);
			arrivals.Add((info.TrainId, info.StationReferenceId, info.EtaSeconds, info.IsBoarding, info.TrainName, match.PlatformLabel, etaText, TransitPalette.GetColor(match.LineColorIndex)));
		}

		arrivals.Sort((a, b) => a.etaSec.CompareTo(b.etaSec));

		int count = Mathf.Min(arrivals.Count, _maxVisibleRows);
		if (count == 0) {
			MarkAllRowsExiting();
			if (_emptyLabel != null) {
				_emptyLabel.text = "No trains due";
				if (_rowViews.Count == 0) _emptyLabel.gameObject.SetActive(true);
			}
			return;
		}
		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);

		HashSet<(long, long)> seenKeys = new();
		for (int i = 0; i < count; i++) {
			var a = arrivals[i];
			var key = (a.trainId, a.stationId);
			seenKeys.Add(key);
			float targetY = -(TopInset + i * RowPitch);

			TimetableRowView view = _rowViews.FirstOrDefault(r => !r.IsExiting && r.Key == key);
			if (view == null) {
				view = CreateRowView(key, targetY, a.isBoarding);
				_rowViews.Add(view);
			}

			view.TargetY = targetY;
			view.IsBoarding = a.isBoarding;
			view.OrdinalLabel.text = FormatOrdinal(i + 1);
			view.DotFill.color = a.lineCol;
			view.DestLabel.text = a.trainName;
			view.PlatformLabel.gameObject.SetActive(showPlatformCol);
			view.PlatformLabel.text = a.plat;
			view.EtaLabel.text = a.etaText;
		}

		// Any previously active row that is no longer inbound swipes out cleanly
		foreach (TimetableRowView row in _rowViews) {
			if (!row.IsExiting && !seenKeys.Contains(row.Key)) {
				row.IsExiting = true;
			}
		}
	}

	private void MarkAllRowsExiting() {
		foreach (TimetableRowView row in _rowViews) {
			row.IsExiting = true;
		}
	}

	private static string FormatEta(double seconds) {
		if (seconds <= 0.0) return "--";
		int total = (int)Math.Ceiling(seconds);
		int hours = total / 3600;
		int mins = (total % 3600) / 60;
		int secs = total % 60;
		if (hours > 0) return $"{hours}h{mins}m{secs}s";
		if (mins > 0) return $"{mins}m{secs}s";
		return $"{secs}s";
	}

	private static string FormatOrdinal(int n) => n switch {
		1 => "1st",
		2 => "2nd",
		3 => "3rd",
		_ => $"{n}th"
	};

	public override void RefreshAfterExternalUpdate() {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, BoardTitle);
		RefreshStations();
		RefreshTimetableRows();
		if (!IsNormalMode) {
			RebuildConfigList();
			if (_editStopPage != null && _editStopPage.activeSelf) {
				RefreshEditStopWidgets();
			}
		}
	}

	public override string SerializePayload() {
		StringBuilder sb = new();
		sb.Append("TTBL1|").Append(PayloadEncoding.Encode(BoardTitle ?? "NEXT TRAINS")).Append('|');
		for (int i = 0; i < Stops.Count; i++) {
			if (i > 0) sb.Append(';');
			var s = Stops[i];
			sb.Append(s.ReferenceId).Append(':').Append(s.Watched ? '1' : '0').Append(':').Append(s.LineColorIndex).Append(':')
				.Append(PayloadEncoding.Encode(s.StationName)).Append(':')
				.Append(PayloadEncoding.Encode(s.PlatformLabel ?? "Plat 1"));
		}
		return sb.ToString();
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 3 || parts[0] != "TTBL1") return;

		BoardTitle = PayloadEncoding.Decode(parts[1], "NEXT TRAINS");

		Stops.Clear();
		if (!string.IsNullOrEmpty(parts[2])) {
			foreach (string tok in parts[2].Split(';')) {
				string[] f = tok.Split(':');
				if (f.Length < 5 || !long.TryParse(f[0], out long sid)) continue;
				if (!int.TryParse(f[2], out int col) || !TransitPalette.IsValid(col)) col = TransitPalette.DefaultIndex;
				Stops.Add(new WatchedStop {
					ReferenceId = sid,
					Watched = f[1] == "1",
					LineColorIndex = col,
					StationName = PayloadEncoding.Decode(f[3]),
					PlatformLabel = PayloadEncoding.Decode(f[4], "Plat 1")
				});
			}
		}
	}
}
