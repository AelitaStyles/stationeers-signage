// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and manages the configuration UI (platform list and single-platform editor)
/// for <see cref="TrainTimetableCircuitboard"/>.
/// </summary>
internal sealed class TrainTimetableConfigScreen {
	private readonly TrainTimetableCircuitboard _board;

	private GameObject _mainConfigPage;
	private GameObject _editStopPage;
	private Button _titlePromptButton;
	private RectTransform _configListContent;
	private Button _editStationNameButton;
	private Button _editPlatformButton;
	private Toggle _editWatchToggle;
	private List<Image> _editColorSwatches;
	private int _editingStopIndex = -1;

	public TrainTimetableConfigScreen(TrainTimetableCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds the main config page and stop-edit sub-page inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildMainPage(viewport);
		BuildEditStopPage(viewport);
		ShowPage(editStop: false);
		RebuildList();
	}

	/// <summary>Resets to the main config page and rebuilds the platform list.</summary>
	public void ResetToMain() {
		ShowPage(editStop: false);
		RebuildList();
	}

	/// <summary>Rebuilds the platform toggle list from the board's current stops.</summary>
	public void RebuildList() {
		if (_configListContent == null) return;
		UiPrimitives.ClearChildren(_configListContent);

		if (_board.Stops.Count == 0) {
			UiPrimitives.CreateLabel(_configListContent, "No stations found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}

		for (int i = 0; i < _board.Stops.Count; i++) {
			AddStopRow(_board.Stops[i], i);
		}
	}

	/// <summary>Refreshes all config widgets after an external network or save update.</summary>
	public void RefreshAfterExternalUpdate(bool isNormalMode) {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.BoardTitle);
		if (!isNormalMode) {
			RebuildList();
			if (_editStopPage != null && _editStopPage.activeSelf) {
				RefreshEditStopWidgets();
			}
		}
	}

	private void BuildMainPage(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Timetable");

		GameObject topRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 32f, spacing: 6f);
		ScreenButtonBuilder.Create(topRow.transform, "Refresh Stops", () => {
			_board.RefreshStationsAndBroadcast();
			RebuildList();
		}, height: 32f, width: 132f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(topRow.transform, "Board Title", "NEXT TRAINS", _board.BoardTitle, submitted => {
			_board.SetBoardTitle(submitted);
			ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.BoardTitle);
		}, height: 32f);
		_titlePromptButton = titleBtn;

		ScreenBuilder.CreateSectionHeader(_mainConfigPage.transform, "Platforms");
		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_configListContent = content;
	}

	private void BuildEditStopPage(RectTransform viewport) {
		_editStopPage = ScreenBuilder.CreatePage(viewport, "EditStopPage");
		ScreenLayoutBuilder.CreateSubPageHeader(_editStopPage.transform, "EDIT PLATFORM", () => ShowPage(editStop: false), "EditStopHeader");

		var (stationBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editStopPage.transform, "Station Name", "Enter station name...", string.Empty, OnStationNameSubmitted, height: 32f);
		_editStationNameButton = stationBtn;

		var (platBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editStopPage.transform, "Platform Label", "e.g. Plat 1", string.Empty, OnPlatformSubmitted, height: 32f);
		_editPlatformButton = platBtn;

		_editWatchToggle = ScreenButtonBuilder.CreateToggle(_editStopPage.transform, "Watch Platform", true, OnWatchToggled, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editStopPage.transform, "Line Colour");
		_editColorSwatches = ScreenInputBuilder.CreateColorSwatchStrip(
			_editStopPage.transform, TransitPalette.GetSelectableColors(), TransitPalette.DefaultIndex, OnColorSelected);

		UiPrimitives.AddFlexSpacer(_editStopPage.transform);
	}

	private void AddStopRow(TrainTimetableCircuitboard.WatchedStop stop, int stopIdx) {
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
				_board.NotifyStopsMutated();
				RebuildList();
			},
			onSelect: () => OpenStopEditor(stopIdx));
	}

	private TrainTimetableCircuitboard.WatchedStop GetEditingStop() =>
		_editingStopIndex >= 0 && _editingStopIndex < _board.Stops.Count ? _board.Stops[_editingStopIndex] : null;

	private void ShowPage(bool editStop) {
		if (!editStop) _editingStopIndex = -1;
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editStop);
		if (_editStopPage != null) _editStopPage.SetActive(editStop);
		if (editStop) RefreshEditStopWidgets();
	}

	private void OpenStopEditor(int stopIndex) {
		if (stopIndex < 0 || stopIndex >= _board.Stops.Count) return;
		_editingStopIndex = stopIndex;
		ShowPage(editStop: true);
	}

	private void RefreshEditStopWidgets() {
		TrainTimetableCircuitboard.WatchedStop stop = GetEditingStop();
		if (stop == null) {
			ShowPage(editStop: false);
			return;
		}
		ScreenInputBuilder.SetPromptValue(_editStationNameButton, stop.StationName);
		ScreenInputBuilder.SetPromptValue(_editPlatformButton, stop.PlatformLabel);
		if (_editWatchToggle != null) ScreenButtonBuilder.SetToggleState(_editWatchToggle, stop.Watched);
		if (_editColorSwatches != null) ScreenInputBuilder.SetColorSwatchSelected(_editColorSwatches, stop.LineColorIndex);
	}

	private void OnStationNameSubmitted(string submitted) {
		TrainTimetableCircuitboard.WatchedStop stop = GetEditingStop();
		if (stop == null) return;
		if (string.IsNullOrWhiteSpace(submitted)) {
			RefreshEditStopWidgets();
			return;
		}
		stop.StationName = submitted.Trim();
		CommitStopEdit();
	}

	private void OnPlatformSubmitted(string submitted) {
		TrainTimetableCircuitboard.WatchedStop stop = GetEditingStop();
		if (stop == null) return;
		if (string.IsNullOrWhiteSpace(submitted)) {
			RefreshEditStopWidgets();
			return;
		}
		stop.PlatformLabel = submitted.Trim();
		CommitStopEdit();
	}

	private void OnWatchToggled(bool isOn) {
		TrainTimetableCircuitboard.WatchedStop stop = GetEditingStop();
		if (stop == null || stop.Watched == isOn) return;
		stop.Watched = isOn;
		_board.NotifyStopsMutated();
		RebuildList();
	}

	private void OnColorSelected(int idx) {
		TrainTimetableCircuitboard.WatchedStop stop = GetEditingStop();
		if (stop == null) return;
		stop.LineColorIndex = idx;
		CommitStopEdit();
	}

	private void CommitStopEdit() {
		RefreshEditStopWidgets();
		_board.NotifyStopsMutated();
		RebuildList();
	}
}
