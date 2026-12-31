// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and manages the three-page configuration UI (main, edit page, and settings/sensors)
/// for <see cref="InfopointCircuitboard"/>.
/// </summary>
internal sealed class InfopointConfigScreen {
	/// <summary>The pages of the config screen.</summary>
	private enum ConfigPageState {
		/// <summary>The page list and kiosk title.</summary>
		Main,
		/// <summary>The editor for a single page.</summary>
		EditPage,
		/// <summary>The accent colour and sensor settings.</summary>
		Settings
	}

	/// <summary>The circuitboard this UI configures.</summary>
	private readonly InfopointCircuitboard _board;

	/// <summary>Root of the main page.</summary>
	private GameObject _mainPage;
	/// <summary>Root of the page editor.</summary>
	private GameObject _editPage;
	/// <summary>The settings sub-page.</summary>
	private InfopointSettingsPage _settingsPage;
	/// <summary>Index of the page being edited.</summary>
	private int _editingPageIndex;

	/// <summary>Button that opens the kiosk title prompt.</summary>
	private Button _titlePromptButton;
	/// <summary>Scroll content holding the page rows.</summary>
	private RectTransform _pageListContent;
	/// <summary>Button that adds a page.</summary>
	private Button _addPageButton;
	/// <summary>Container rebuilt with the edit form for the current page.</summary>
	private GameObject _editFormContainer;
	/// <summary>Button that deletes the page being edited.</summary>
	private Button _deletePageButton;

	/// <summary>Creates the config screen for the given board.</summary>
	public InfopointConfigScreen(InfopointCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds all three configuration pages inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildMainPage(viewport);
		BuildEditPage(viewport);
		_settingsPage = new InfopointSettingsPage(_board, () => ShowPage(ConfigPageState.Main));
		_settingsPage.Build(viewport);
		ShowPage(ConfigPageState.Main);
	}

	/// <summary>Resets the configuration UI back to the main page.</summary>
	public void ShowMainPage() => ShowPage(ConfigPageState.Main);

	/// <summary>Rebuilds the topic page list when viewport width changes.</summary>
	public void RebuildPageList() {
		if (_pageListContent == null) return;
		_board.EnsureAtLeastOnePage();
		UiPrimitives.ClearChildren(_pageListContent);

		if (_addPageButton != null) {
			_addPageButton.interactable = _board.PageList.Count < InfopointCircuitboard.MaxPages;
		}

		List<int> indices = new(_board.PageList.Count);
		for (int i = 0; i < _board.PageList.Count; i++) {
			indices.Add(i);
		}

		if (_board.IsConfigScreenWide) {
			ScreenListBuilder.CreateMultiColumnGrid(_pageListContent, indices, columns: 2, rowPrefix: "PagePair", rowHeight: 32f, spacing: 6f, renderCell: AddPageRow);
		} else {
			for (int i = 0; i < indices.Count; i++) {
				AddPageRow(_pageListContent, indices[i]);
			}
		}
	}

	/// <summary>Refreshes all config UI widgets after an external network or save update.</summary>
	public void RefreshAfterExternalUpdate(bool isNormalMode) {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.Title);
		_settingsPage?.RefreshSwatches();
		if (!isNormalMode) {
			RebuildPageList();
			if (_editPage != null && _editPage.activeSelf) {
				RebuildEditPageForm();
			}
			_settingsPage?.RebuildSensorList();
		}
	}

	/// <summary>Builds the title prompt, settings button and page list.</summary>
	private void BuildMainPage(RectTransform viewport) {
		_mainPage = ScreenBuilder.CreatePage(viewport, "ConfigMainPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_mainPage.transform, "Infopoint");
		ScreenButtonBuilder.CreateIconButton(
			hdrRow.transform, "Settings", ScreenAssets.SettingsGear, () => ShowPage(ConfigPageState.Settings),
			size: 30f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_mainPage.transform, "Kiosk Title");
		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(
			_mainPage.transform, "Infopoint Title", "Enter title...", _board.Title, submitted => {
				_board.Title = string.IsNullOrWhiteSpace(submitted) ? "INFORMATION" : submitted.Trim();
				ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.Title);
				_board.NotifyConfigMutated();
			}, height: 32f);
		_titlePromptButton = titleBtn;

		GameObject pagesHdr = ScreenBuilder.CreateRow(_mainPage.transform, "PagesHdr", height: 26f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(pagesHdr.transform, "Pages");
		_addPageButton = ScreenButtonBuilder.Create(pagesHdr.transform, "+ Add Page", HandleAddPage, height: 24f, width: 102f, ScreenVariant.Neutral);

		var (_, pageList, _, _) = ScreenListBuilder.Create(_mainPage.transform, height: -1f);
		_pageListContent = pageList;
		RebuildPageList();
	}

	/// <summary>Builds the page editor shell with delete and back buttons.</summary>
	private void BuildEditPage(RectTransform viewport) {
		_editPage = ScreenBuilder.CreatePage(viewport, "ConfigEditPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_editPage.transform, "Edit Page");
		_deletePageButton = ScreenButtonBuilder.CreateIconButton(
			hdrRow.transform, "DeletePage", ScreenAssets.TrashCan, HandleDeleteEditingPage, size: 28f, ScreenVariant.Danger);
		ScreenButtonBuilder.Create(hdrRow.transform, "BACK", () => ShowPage(ConfigPageState.Main), height: 28f, width: 72f, ScreenVariant.Neutral);

		_editFormContainer = ScreenBuilder.CreatePage(_editPage.transform, "EditForm");
	}

	/// <summary>Shows one page, hides the others and refreshes its content.</summary>
	private void ShowPage(ConfigPageState page) {
		if (_mainPage != null) _mainPage.SetActive(page == ConfigPageState.Main);
		if (_editPage != null) _editPage.SetActive(page == ConfigPageState.EditPage);
		_settingsPage?.SetActive(page == ConfigPageState.Settings);

		if (page == ConfigPageState.Main) {
			RebuildPageList();
		} else if (page == ConfigPageState.EditPage) {
			RebuildEditPageForm();
		} else if (page == ConfigPageState.Settings) {
			_settingsPage?.RebuildSensorList();
		}
	}

	/// <summary>Adds a row that opens the page at the given index for editing.</summary>
	private void AddPageRow(Transform parent, int idx) {
		string label = string.IsNullOrWhiteSpace(_board.PageList[idx].Title) ? $"Page {idx + 1}" : _board.PageList[idx].Title;
		ScreenListBuilder.CreateItem(parent, $"{idx + 1}. {label}", () => {
			_editingPageIndex = idx;
			ShowPage(ConfigPageState.EditPage);
		}, selected: false, height: 32f);
	}

	/// <summary>Adds a new page, if there is room, and opens it for editing.</summary>
	private void HandleAddPage() {
		if (_board.PageList.Count >= InfopointCircuitboard.MaxPages) return;
		_board.PageList.Add(new InfopointCircuitboard.InfoPage {
			Title = $"Page {_board.PageList.Count + 1}",
			Body = string.Empty
		});
		_editingPageIndex = _board.PageList.Count - 1;
		_board.NotifyConfigMutated();
		ShowPage(ConfigPageState.EditPage);
	}

	/// <summary>Deletes the page being edited, keeping at least one page.</summary>
	private void HandleDeleteEditingPage() {
		if (_board.PageList.Count <= 1 || _editingPageIndex < 0 || _editingPageIndex >= _board.PageList.Count) return;
		_board.DeletePageAt(_editingPageIndex);
		ShowPage(ConfigPageState.Main);
	}

	/// <summary>Rebuilds the title and content prompts for the page being edited.</summary>
	private void RebuildEditPageForm() {
		if (_editFormContainer == null) return;
		_board.EnsureAtLeastOnePage();
		_editingPageIndex = Mathf.Clamp(_editingPageIndex, 0, _board.PageList.Count - 1);
		InfopointCircuitboard.InfoPage page = _board.PageList[_editingPageIndex];

		if (_deletePageButton != null) {
			_deletePageButton.gameObject.SetActive(_board.PageList.Count > 1);
		}

		UiPrimitives.ClearChildren(_editFormContainer.transform);

		ScreenBuilder.CreateSectionHeader(_editFormContainer.transform, "Page Title");
		ScreenInputBuilder.CreatePrompt(
			_editFormContainer.transform, "Page Title", "Enter page title...", page.Title, submitted => {
				page.Title = string.IsNullOrWhiteSpace(submitted) ? $"Page {_editingPageIndex + 1}" : submitted.Trim();
				_board.NotifyConfigMutated();
			}, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editFormContainer.transform, "Page Content");
		ScreenInputBuilder.CreatePrompt(
			_editFormContainer.transform, "Page Content", "Enter info text...", page.Body, submitted => {
				page.Body = submitted ?? string.Empty;
				_board.NotifyConfigMutated();
			}, height: -1f, multiLine: true, markdown: true);
	}
}

/// <summary>Settings sub-page (accent colour and linked occupancy sensors) for <see cref="InfopointConfigScreen"/>.</summary>
internal sealed class InfopointSettingsPage {
	/// <summary>The circuitboard this UI configures.</summary>
	private readonly InfopointCircuitboard _board;
	/// <summary>Callback invoked when the back button is pressed.</summary>
	private readonly System.Action _onBack;
	/// <summary>Root of the settings page.</summary>
	private GameObject _root;
	/// <summary>Accent colour swatches.</summary>
	private List<Image> _accentSwatches;
	/// <summary>Scroll content holding the sensor toggles.</summary>
	private RectTransform _sensorListContent;

	/// <summary>Creates the settings page for the given board and back callback.</summary>
	public InfopointSettingsPage(InfopointCircuitboard board, System.Action onBack) {
		_board = board;
		_onBack = onBack;
	}

	/// <summary>Builds the accent colour strip and sensor list inside the viewport.</summary>
	public void Build(RectTransform viewport) {
		_root = ScreenBuilder.CreatePage(viewport, "ConfigSettingsPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_root.transform, "Infopoint Settings");
		ScreenButtonBuilder.Create(hdrRow.transform, "BACK", _onBack, height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Accent Colour");
		_accentSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_root.transform, TransitPalette.GetSelectableColors(), _board.AccentColorIndex, idx => {
			_board.AccentColorIndex = idx;
			_board.NotifyConfigMutated();
		}, height: 26f);

		GameObject sensorRow = ScreenBuilder.CreateRow(_root.transform, "SensorHdr", height: 26f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(sensorRow.transform, "Presence Sensors");
		ScreenButtonBuilder.Create(sensorRow.transform, "Refresh", RebuildSensorList, height: 24f, width: 82f, ScreenVariant.Neutral);

		var (_, content, _, _) = ScreenListBuilder.Create(_root.transform, height: -1f);
		_sensorListContent = content;
		RebuildSensorList();
	}

	/// <summary>Shows or hides the settings page.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
	}
	/// <summary>Highlights the board's current accent colour.</summary>
	public void RefreshSwatches() => ScreenInputBuilder.SetColorSwatchSelected(_accentSwatches, _board.AccentColorIndex);

	/// <summary>Rebuilds the toggles for occupancy sensors on the data network.</summary>
	public void RebuildSensorList() {
		if (_sensorListContent == null) return;
		UiPrimitives.ClearChildren(_sensorListContent);

		List<OccupancySensor> sensors = _board.FindNetworkSensors();
		if (sensors.Count == 0) {
			TextMeshProUGUI empty = UiPrimitives.CreateLabel(
				_sensorListContent, "No Occupancy Sensors on data network.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			empty.enableWordWrapping = true;
			return;
		}

		foreach (OccupancySensor sensor in sensors) {
			long id = sensor.ReferenceId;
			string name = string.IsNullOrWhiteSpace(sensor.CustomName) ? sensor.DisplayName : sensor.CustomName;
			bool linked = _board.IsSensorLinked(id);
			ScreenButtonBuilder.CreateToggle(_sensorListContent, name, linked, isOn => _board.SetSensorLinked(sensor, isOn), height: 30f);
		}
	}
}

/// <summary>
/// Scans a console's data cable network for live occupancy sensors using explicit Unity null checks.
/// </summary>
internal static class InfopointSensorLookup {
	/// <summary>Returns all live occupancy sensors on <paramref name="hostConsole"/>'s data cable network.</summary>
	internal static List<OccupancySensor> Find(Console hostConsole) {
		List<OccupancySensor> result = new();
		if (hostConsole == null || hostConsole.DataCable == null || hostConsole.DataCable.CableNetwork == null) {
			return result;
		}
		var devices = hostConsole.DataCable.CableNetwork.DataDeviceList;
		if (devices == null) return result;
		foreach (Device dev in devices) {
			if (dev is OccupancySensor sensor && sensor.IsAlive()) {
				result.Add(sensor);
			}
		}
		return result;
	}
}
