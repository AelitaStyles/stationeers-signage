// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Configuration screen builders, topic page editing, and linked occupancy sensor discovery for
/// <see cref="InfopointCircuitboard"/>.
/// </summary>
public sealed partial class InfopointCircuitboard {
	// --- Config Screen ---

	protected override void BuildConfigScreen(RectTransform viewport) {
		BuildConfigMainPage(viewport);
		BuildConfigEditPage(viewport);
		BuildConfigSettingsPage(viewport);
		ShowConfigPage(ConfigPageState.Main);
	}

	private void BuildConfigMainPage(RectTransform viewport) {
		_configMainPage = ScreenBuilder.CreatePage(viewport, "ConfigMainPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_configMainPage.transform, "Infopoint");
		ScreenButtonBuilder.CreateIconButton(
			hdrRow.transform, "Settings", ScreenAssets.SettingsGear, () => ShowConfigPage(ConfigPageState.Settings),
			size: 30f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_configMainPage.transform, "Kiosk Title");
		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(
			_configMainPage.transform, "Infopoint Title", "Enter title...", Title, submitted => {
				Title = string.IsNullOrWhiteSpace(submitted) ? "INFORMATION" : submitted.Trim();
				ScreenInputBuilder.SetPromptValue(_titlePromptButton, Title);
				ApplyVisualState();
				BroadcastConfig();
			}, height: 32f);
		_titlePromptButton = titleBtn;

		GameObject pagesHdr = ScreenBuilder.CreateRow(_configMainPage.transform, "PagesHdr", height: 26f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(pagesHdr.transform, "Pages");
		_addPageButton = ScreenButtonBuilder.Create(pagesHdr.transform, "+ Add Page", HandleAddPage, height: 24f, width: 102f, ScreenVariant.Neutral);

		var (_, pageList, _, _) = ScreenListBuilder.Create(_configMainPage.transform, height: -1f);
		_pageListContent = pageList;
		RebuildConfigPageList();
	}

	private void BuildConfigEditPage(RectTransform viewport) {
		_configEditPage = ScreenBuilder.CreatePage(viewport, "ConfigEditPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_configEditPage.transform, "Edit Page");
		_deletePageButton = ScreenButtonBuilder.CreateIconButton(
			hdrRow.transform, "DeletePage", ScreenAssets.TrashCan, HandleDeleteEditingPage, size: 28f, ScreenVariant.Danger);
		ScreenButtonBuilder.Create(hdrRow.transform, "BACK", () => ShowConfigPage(ConfigPageState.Main), height: 28f, width: 72f, ScreenVariant.Neutral);

		_editFormContainer = ScreenBuilder.CreatePage(_configEditPage.transform, "EditForm");
	}

	private void BuildConfigSettingsPage(RectTransform viewport) {
		_configSettingsPage = ScreenBuilder.CreatePage(viewport, "ConfigSettingsPage");
		var (hdrRow, _) = ScreenBuilder.CreateHeader(_configSettingsPage.transform, "Infopoint Settings");
		ScreenButtonBuilder.Create(hdrRow.transform, "BACK", () => ShowConfigPage(ConfigPageState.Main), height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_configSettingsPage.transform, "Accent Colour");
		_accentSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_configSettingsPage.transform, TransitPalette.GetSelectableColors(), AccentColorIndex, idx => {
			AccentColorIndex = idx;
			ApplyVisualState();
			BroadcastConfig();
		}, height: 26f);

		GameObject sensorRow = ScreenBuilder.CreateRow(_configSettingsPage.transform, "SensorHdr", height: 26f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(sensorRow.transform, "Presence Sensors");
		ScreenButtonBuilder.Create(sensorRow.transform, "Refresh", RebuildSensorList, height: 24f, width: 82f, ScreenVariant.Neutral);

		var (_, content, _, _) = ScreenListBuilder.Create(_configSettingsPage.transform, height: -1f);
		_sensorListContent = content;
		RebuildSensorList();
	}

	private void ShowConfigPage(ConfigPageState page) {
		if (_configMainPage != null) _configMainPage.SetActive(page == ConfigPageState.Main);
		if (_configEditPage != null) _configEditPage.SetActive(page == ConfigPageState.EditPage);
		if (_configSettingsPage != null) _configSettingsPage.SetActive(page == ConfigPageState.Settings);

		if (page == ConfigPageState.Main) {
			RebuildConfigPageList();
		} else if (page == ConfigPageState.EditPage) {
			RebuildEditPageForm();
		} else if (page == ConfigPageState.Settings) {
			RebuildSensorList();
		}
	}

	private void HandleAddPage() {
		if (Pages.Count >= MaxPages) return;
		Pages.Add(new InfoPage {
			Title = $"Page {Pages.Count + 1}",
			Body = string.Empty
		});
		_editingPageIndex = Pages.Count - 1;
		ApplyVisualState();
		BroadcastConfig();
		ShowConfigPage(ConfigPageState.EditPage);
	}

	private void HandleDeleteEditingPage() {
		if (Pages.Count <= 1 || _editingPageIndex < 0 || _editingPageIndex >= Pages.Count) return;
		Pages.RemoveAt(_editingPageIndex);
		_activePageIndex = Mathf.Clamp(_activePageIndex, 0, Pages.Count - 1);
		ApplyVisualState();
		BroadcastConfig();
		ShowConfigPage(ConfigPageState.Main);
	}

	private void RebuildConfigPageList() {
		if (_pageListContent == null) return;
		EnsureAtLeastOnePage();
		UiPrimitives.ClearChildren(_pageListContent);

		if (_addPageButton != null) {
			_addPageButton.interactable = Pages.Count < MaxPages;
		}

		List<int> indices = new(Pages.Count);
		for (int i = 0; i < Pages.Count; i++) {
			indices.Add(i);
		}

		void AddPageRow(Transform parent, int idx) {
			string label = string.IsNullOrWhiteSpace(Pages[idx].Title) ? $"Page {idx + 1}" : Pages[idx].Title;
			ScreenListBuilder.CreateItem(parent, $"{idx + 1}. {label}", () => {
				_editingPageIndex = idx;
				ShowConfigPage(ConfigPageState.EditPage);
			}, selected: false, height: 32f);
		}

		if (IsConfigWide) {
			ScreenListBuilder.PopulateTwoColumn(_pageListContent, indices, AddPageRow, rowHeight: 32f, spacing: 6f, rowPrefix: "PagePair");
		} else {
			for (int i = 0; i < indices.Count; i++) {
				AddPageRow(_pageListContent, indices[i]);
			}
		}
	}

	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		RebuildConfigPageList();
	}

	private void RebuildEditPageForm() {
		if (_editFormContainer == null) return;
		EnsureAtLeastOnePage();
		_editingPageIndex = Mathf.Clamp(_editingPageIndex, 0, Pages.Count - 1);
		InfoPage page = Pages[_editingPageIndex];

		if (_deletePageButton != null) {
			_deletePageButton.gameObject.SetActive(Pages.Count > 1);
		}

		UiPrimitives.ClearChildren(_editFormContainer.transform);

		ScreenBuilder.CreateSectionHeader(_editFormContainer.transform, "Page Title");
		ScreenInputBuilder.CreatePrompt(
			_editFormContainer.transform, "Page Title", "Enter page title...", page.Title, submitted => {
				page.Title = string.IsNullOrWhiteSpace(submitted) ? $"Page {_editingPageIndex + 1}" : submitted.Trim();
				ApplyVisualState();
				BroadcastConfig();
			}, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editFormContainer.transform, "Page Content");
		ScreenInputBuilder.CreatePrompt(
			_editFormContainer.transform, "Page Content", "Enter info text...", page.Body, submitted => {
				page.Body = submitted ?? string.Empty;
				ApplyVisualState();
				BroadcastConfig();
			}, height: -1f, multiLine: true, markdown: true);
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowConfigPage(ConfigPageState.Main);
		}
	}

	private void RebuildSensorList() {
		if (_sensorListContent == null) return;
		UiPrimitives.ClearChildren(_sensorListContent);

		List<OccupancySensor> sensors = FindNetworkSensors();
		if (sensors.Count == 0) {
			TextMeshProUGUI empty = UiPrimitives.CreateLabel(
				_sensorListContent, "No Occupancy Sensors on data network.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			empty.enableWordWrapping = true;
			return;
		}

		foreach (OccupancySensor sensor in sensors) {
			long id = sensor.ReferenceId;
			string name = string.IsNullOrWhiteSpace(sensor.CustomName) ? sensor.DisplayName : sensor.CustomName;
			bool linked = LinkedSensorIds.Contains(id);
			ScreenButtonBuilder.CreateToggle(_sensorListContent, name, linked, isOn => {
				if (isOn) {
					LinkedSensorIds.Add(id);
					if (sensor.IsTriggered) {
						_currentlyTriggeredSensors.Add(id);
						_sensorClearedAt = -1f;
						OpenDefaultView();
					}
				} else {
					LinkedSensorIds.Remove(id);
					_currentlyTriggeredSensors.Remove(id);
				}
				BroadcastConfig();
			}, height: 30f);
		}
	}

	private List<OccupancySensor> FindNetworkSensors() {
		List<OccupancySensor> result = new();
		var devices = HostConsole?.DataCable?.CableNetwork?.DataDeviceList;
		if (devices == null) return result;
		foreach (Device dev in devices) {
			if (dev is OccupancySensor sensor && sensor.IsAlive()) {
				result.Add(sensor);
			}
		}
		return result;
	}
}
