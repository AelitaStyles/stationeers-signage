// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and manages the Lines/Stops configuration pages and line-edit sub-page
/// for <see cref="TransitMapCircuitboard"/>.
/// </summary>
internal sealed class TransitMapConfigScreen {
	private readonly TransitMapCircuitboard _board;

	private GameObject _mainConfigPage;
	private TransitMapLineEditorPage _lineEditor;
	private ScreenDialogOverlay _dialog;
	private bool _showingStationsTab;
	private Button _linesTabBtn;
	private Button _stationsTabBtn;
	private Button _titlePromptButton;
	private RectTransform _configListContent;

	public TransitMapConfigScreen(TransitMapCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds the main config page and line-edit sub-page inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildMainPage(viewport);
		_lineEditor = new TransitMapLineEditorPage(_board, () => ShowPage(editLine: false), RebuildList);
		_lineEditor.Build(viewport);
		_dialog = ScreenDialogOverlay.Create(viewport);
		ShowPage(editLine: false);
		SetTab(false);
	}

	/// <summary>Resets to the main config page and rebuilds the active tab list.</summary>
	public void ResetToMain() {
		_dialog?.Dismiss();
		ShowPage(editLine: false);
		RebuildList();
	}

	/// <summary>Rebuilds either the Lines or Stops list depending on the active tab.</summary>
	public void RebuildList() {
		if (_configListContent == null) return;
		UiPrimitives.ClearChildren(_configListContent);

		if (!_showingStationsTab) {
			BuildLinesList();
		} else {
			TransitMapStationListBuilder.Build(_configListContent, _board, _dialog, RebuildList);
		}
	}

	/// <summary>Refreshes all config widgets after an external network or save update.</summary>
	public void RefreshAfterExternalUpdate(bool isNormalMode) {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.MapTitle);
		if (!isNormalMode) {
			RebuildList();
			_lineEditor?.RefreshIfActive();
		}
	}

	private void BuildMainPage(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Transit Map");
		GameObject tabBar = ScreenButtonBuilder.CreateTabBar(hdrRow.transform, "Tabs", height: 26f);
		_linesTabBtn = ScreenButtonBuilder.CreateTab(tabBar.transform, "Lines", () => SetTab(false), width: 78f);
		_stationsTabBtn = ScreenButtonBuilder.CreateTab(tabBar.transform, "Stops", () => SetTab(true), width: 78f);

		GameObject actionRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 32f, spacing: 6f);
		ScreenButtonBuilder.Create(actionRow.transform, "Refresh Rail", () => {
			_board.RefreshTopologyAndBroadcast();
			RebuildList();
		}, height: 32f, width: 130f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(actionRow.transform, "Map Title", "TRANSIT MAP", _board.MapTitle, submitted => {
			_board.SetMapTitle(submitted);
			ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.MapTitle);
		}, height: 32f);
		_titlePromptButton = titleBtn;

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_configListContent = content;
	}

	private void SetTab(bool stationsTab) {
		_showingStationsTab = stationsTab;
		ScreenButtonBuilder.SetTabActive(_linesTabBtn, !stationsTab);
		ScreenButtonBuilder.SetTabActive(_stationsTabBtn, stationsTab);
		RebuildList();
	}

	private void ShowPage(bool editLine) {
		if (!editLine) _lineEditor?.ClearEditingIndex();
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editLine);
		_lineEditor?.SetActive(editLine);
	}

	private void OpenLineEditor(int lineIndex) {
		if (lineIndex < 0 || lineIndex >= _board.Lines.Count) return;
		_lineEditor?.SetEditingIndex(lineIndex);
		ShowPage(editLine: true);
	}

	private void BuildLinesList() {
		if (_board.Lines.Count == 0) {
			UiPrimitives.CreateLabel(_configListContent, "No routes found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}
		for (int i = 0; i < _board.Lines.Count; i++) {
			int lineIdx = i;
			TransitMapCircuitboard.LineConfig line = _board.Lines[i];
			ScreenLayoutBuilder.CreateColoredToggleRow(
				_configListContent,
				$"Line_{line.RouteId}",
				isOn: line.Enabled,
				TransitPalette.GetColor(line.ColorIndex),
				line.Name,
				onToggle: () => {
					line.Enabled = !line.Enabled;
					_board.NotifyMapMutated();
					RebuildList();
				},
				onSelect: () => OpenLineEditor(lineIdx));
		}
	}
}

/// <summary>Builds the interactive Stations tab rows and rename/merge prompts for <see cref="TransitMapConfigScreen"/>.</summary>
internal static class TransitMapStationListBuilder {
	/// <summary>Populates station rows inside <paramref name="listContent"/> for all discovered stops.</summary>
	internal static void Build(RectTransform listContent, TransitMapCircuitboard board, ScreenDialogOverlay dialog, System.Action onRebuild) {
		if (board.Stations.Count == 0) {
			UiPrimitives.CreateLabel(listContent, "No stations found.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			return;
		}
		foreach (TransitMapCircuitboard.StationConfig st in board.Stations) {
			BuildStationRow(listContent, board, dialog, st, onRebuild);
		}
	}

	private static void BuildStationRow(
		RectTransform listContent,
		TransitMapCircuitboard board,
		ScreenDialogOverlay dialog,
		TransitMapCircuitboard.StationConfig st,
		System.Action onRebuild
	) {
		GameObject row = ScreenBuilder.CreateRow(listContent, $"Stop_{st.ReferenceId}", height: 30f, spacing: 5f);
		ScreenButtonBuilder.Create(row.transform, st.Enabled ? "ON" : "OFF", () => {
			st.Enabled = !st.Enabled;
			board.NotifyMapMutated();
			onRebuild();
		}, height: 28f, width: 46f, st.Enabled ? ScreenVariant.Success : ScreenVariant.Neutral);

		string labelText = string.IsNullOrWhiteSpace(st.MergeGroup) ? st.DisplayName : $"{st.DisplayName} [{st.MergeGroup}]";
		ScreenButtonBuilder.Create(row.transform, labelText, () => PromptRenameStation(board, dialog, st, onRebuild), height: 28f, width: -1f, ScreenVariant.Neutral);

		string nodeKey = TransitMapCircuitboard.GetNodeKey(st);
		bool isHere = !string.IsNullOrEmpty(board.CurrentStationKey) && board.CurrentStationKey == nodeKey;
		ScreenButtonBuilder.Create(row.transform, "HERE", () => {
			board.CurrentStationKey = isHere ? string.Empty : nodeKey;
			board.NotifyMapMutated();
			onRebuild();
		}, height: 28f, width: 52f, isHere ? ScreenVariant.Success : ScreenVariant.Neutral);

		ScreenButtonBuilder.Create(
			row.transform, "Merge", () => PromptMergeGroup(board, dialog, st, onRebuild), height: 28f, width: 64f,
			string.IsNullOrWhiteSpace(st.MergeGroup) ? ScreenVariant.Neutral : ScreenVariant.Light);
	}

	private static void PromptRenameStation(
		TransitMapCircuitboard board,
		ScreenDialogOverlay dialog,
		TransitMapCircuitboard.StationConfig st,
		System.Action onRebuild
	) {
		dialog?.ShowPrompt(new ScreenDialogOverlay.PromptRequest {
			Title = "Rename Station",
			Placeholder = "Enter station name...",
			InitialValue = st.DisplayName,
			ConfirmLabel = "SAVE",
			OnSubmit = submitted => {
				if (string.IsNullOrWhiteSpace(submitted)) return;
				st.DisplayName = submitted.Trim();
				board.NotifyMapMutated();
				onRebuild();
			}
		});
	}

	private static void PromptMergeGroup(
		TransitMapCircuitboard board,
		ScreenDialogOverlay dialog,
		TransitMapCircuitboard.StationConfig st,
		System.Action onRebuild
	) {
		dialog?.ShowPrompt(new ScreenDialogOverlay.PromptRequest {
			Title = "Merge Group",
			Placeholder = "Group name (blank to clear)",
			InitialValue = st.MergeGroup,
			ConfirmLabel = "APPLY",
			AllowEmpty = true,
			OnSubmit = submitted => {
				string oldKey = TransitMapCircuitboard.GetNodeKey(st);
				st.MergeGroup = (submitted ?? string.Empty).Trim();
				string newKey = TransitMapCircuitboard.GetNodeKey(st);
				if (!string.IsNullOrEmpty(board.CurrentStationKey)
					&& board.CurrentStationKey == oldKey
					&& !board.Stations.Any(other => TransitMapCircuitboard.GetNodeKey(other) == oldKey)) {
					board.CurrentStationKey = newKey;
				}
				board.NotifyMapMutated();
				onRebuild();
			}
		});
	}
}

/// <summary>Sub-page editor for a single transit line's name, visibility, and colour.</summary>
internal sealed class TransitMapLineEditorPage {
	private readonly TransitMapCircuitboard _board;
	private readonly System.Action _onBack;
	private readonly System.Action _onLinesChanged;

	private GameObject _root;
	private Button _nameButton;
	private Toggle _visToggle;
	private List<Image> _swatches;
	private int _editingLineIndex = -1;

	public TransitMapLineEditorPage(TransitMapCircuitboard board, System.Action onBack, System.Action onLinesChanged) {
		_board = board;
		_onBack = onBack;
		_onLinesChanged = onLinesChanged;
	}

	/// <summary>Builds the line editor sub-page inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		_root = ScreenBuilder.CreatePage(viewport, "EditLinePage");
		ScreenLayoutBuilder.CreateSubPageHeader(_root.transform, "EDIT LINE", _onBack, "EditLineHeader");

		var (nameBtn, _) = ScreenInputBuilder.CreatePrompt(_root.transform, "Line Name", "Enter line name...", string.Empty, OnLineNameSubmitted, height: 32f);
		_nameButton = nameBtn;

		_visToggle = ScreenButtonBuilder.CreateToggle(_root.transform, "Visible on Map", true, OnLineVisToggled, height: 34f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Line Colour");
		_swatches = ScreenInputBuilder.CreateColorSwatchStrip(_root.transform, TransitPalette.GetSelectableColors(), TransitPalette.DefaultIndex, OnLineColorSelected);
		UiPrimitives.AddFlexSpacer(_root.transform);
	}

	/// <summary>Clears the currently selected line index.</summary>
	public void ClearEditingIndex() => _editingLineIndex = -1;

	/// <summary>Sets the line index to display in the editor sub-page.</summary>
	public void SetEditingIndex(int index) => _editingLineIndex = index;

	/// <summary>Shows or hides the line editor sub-page, refreshing its controls when shown.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
		if (active) RefreshWidgets();
	}

	/// <summary>Refreshes line editor controls when the sub-page is currently visible.</summary>
	public void RefreshIfActive() {
		if (_root != null && _root.activeSelf) RefreshWidgets();
	}

	private TransitMapCircuitboard.LineConfig GetEditingLine() =>
		_editingLineIndex >= 0 && _editingLineIndex < _board.Lines.Count ? _board.Lines[_editingLineIndex] : null;

	private void RefreshWidgets() {
		TransitMapCircuitboard.LineConfig line = GetEditingLine();
		if (line == null) {
			_onBack();
			return;
		}
		ScreenInputBuilder.SetPromptValue(_nameButton, line.Name);
		if (_visToggle != null) ScreenButtonBuilder.SetToggleState(_visToggle, line.Enabled);
		if (_swatches != null) ScreenInputBuilder.SetColorSwatchSelected(_swatches, line.ColorIndex);
	}

	private void OnLineNameSubmitted(string submitted) {
		TransitMapCircuitboard.LineConfig line = GetEditingLine();
		if (line == null) return;
		if (string.IsNullOrWhiteSpace(submitted)) {
			RefreshWidgets();
			return;
		}
		line.Name = submitted.Trim();
		RefreshWidgets();
		_board.NotifyMapMutated();
		_onLinesChanged();
	}

	private void OnLineVisToggled(bool isOn) {
		TransitMapCircuitboard.LineConfig line = GetEditingLine();
		if (line == null || line.Enabled == isOn) return;
		line.Enabled = isOn;
		_board.NotifyMapMutated();
		_onLinesChanged();
	}

	private void OnLineColorSelected(int idx) {
		TransitMapCircuitboard.LineConfig line = GetEditingLine();
		if (line == null) return;
		line.ColorIndex = idx;
		RefreshWidgets();
		_board.NotifyMapMutated();
		_onLinesChanged();
	}
}
