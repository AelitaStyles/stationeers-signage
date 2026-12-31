// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and manages the main configuration page (message + icon picker) and coordinates the
/// display style settings page for <see cref="SignCircuitboard"/>.
/// </summary>
internal sealed class SignBoardConfigScreen {
	/// <summary>The circuitboard this UI configures.</summary>
	private readonly SignCircuitboard _board;

	/// <summary>Root of the message and icon page.</summary>
	private GameObject _mainConfigPage;
	/// <summary>The display style settings sub-page.</summary>
	private SignBoardSettingsPage _settingsPage;
	/// <summary>The category filter and icon list.</summary>
	private SignBoardIconPicker _iconPicker;
	/// <summary>Button that opens the message prompt.</summary>
	private Button _textPromptButton;

	/// <summary>Creates the config screen for the given board.</summary>
	public SignBoardConfigScreen(SignCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds both configuration pages inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildMainConfigPage(viewport);
		_settingsPage = new SignBoardSettingsPage(_board, () => ShowSettingsPage(false));
		_settingsPage.Build(viewport);
		ShowSettingsPage(false);
	}

	/// <summary>Switches between the main icon/message page and the style settings page.</summary>
	public void ShowSettingsPage(bool showSettings) {
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!showSettings);
		_settingsPage?.SetActive(showSettings);
	}

	/// <summary>Rebuilds the icon list for the currently selected category and viewport width.</summary>
	public void RebuildIconList() => _iconPicker?.Rebuild();

	/// <summary>Refreshes all config widgets after an external network or save update.</summary>
	public void RefreshAfterExternalUpdate() {
		ScreenInputBuilder.SetPromptValue(_textPromptButton, _board.ConfiguredText);
		_settingsPage?.Refresh();
		_iconPicker?.SyncSelection();
	}

	/// <summary>Builds the message prompt, settings button and icon picker.</summary>
	private void BuildMainConfigPage(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Sign");

		GameObject topRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "MessageRow", height: 52f, spacing: 6f);
		var (promptBtn, _) = ScreenInputBuilder.CreatePrompt(
			topRow.transform, "Sign Message", "Enter message...", _board.ConfiguredText, submitted => {
				_board.ConfiguredText = SignMarkdown.NormalizeNewlines(submitted);
				_board.NotifyConfigMutated();
			}, height: 52f, multiLine: true, markdown: true);
		_textPromptButton = promptBtn;

		ScreenButtonBuilder.CreateIconButton(
			topRow.transform, "Settings", ScreenAssets.SettingsGear, () => ShowSettingsPage(true),
			size: 34f, ScreenVariant.Neutral);

		_iconPicker = new SignBoardIconPicker(_board);
		_iconPicker.Build(_mainConfigPage.transform);
	}
}

/// <summary>Category filter and icon selection list for <see cref="SignBoardConfigScreen"/>.</summary>
internal sealed class SignBoardIconPicker {
	/// <summary>The circuitboard this UI configures.</summary>
	private readonly SignCircuitboard _board;
	/// <summary>Icon row buttons keyed by icon key.</summary>
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	/// <summary>Scroll content holding the icon rows.</summary>
	private RectTransform _iconListContent;
	/// <summary>Index of the chosen icon category filter.</summary>
	private int _selectedCategoryIndex;

	/// <summary>Creates an icon picker for the given board.</summary>
	public SignBoardIconPicker(SignCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds the category row and icon list under the parent.</summary>
	public void Build(Transform parent) {
		SignBoardIconFilter.BuildCategoryRow(parent, _selectedCategoryIndex, idx => {
			if (_selectedCategoryIndex == idx) return;
			_selectedCategoryIndex = idx;
			Rebuild();
		});

		var (_, content, _, _) = ScreenListBuilder.Create(parent, height: -1f);
		_iconListContent = content;
		Rebuild();
	}

	/// <summary>Repopulates the icon list for the current category and width.</summary>
	public void Rebuild() {
		if (_iconListContent == null) return;
		UiPrimitives.ClearChildren(_iconListContent);
		_iconButtons.Clear();

		List<string> keys = SignBoardIconFilter.CollectKeysForCategory(_selectedCategoryIndex);
		if (_board.IsConfigScreenWide) {
			ScreenListBuilder.CreateMultiColumnGrid(_iconListContent, keys, columns: 2, rowPrefix: "IconPair", rowHeight: 32f, spacing: 6f, renderCell: AddIconButton);
		} else {
			for (int i = 0; i < keys.Count; i++) AddIconButton(_iconListContent, keys[i]);
		}
	}

	/// <summary>Highlights the row matching the board's configured icon.</summary>
	public void SyncSelection() {
		string current = _board.ConfiguredIconKey ?? string.Empty;
		foreach (var kv in _iconButtons) {
			ScreenListBuilder.SetItemSelected(kv.Value, string.Equals(kv.Key, current, StringComparison.Ordinal));
		}
	}

	/// <summary>Adds a selectable row for an icon key, or the empty (None) choice.</summary>
	private void AddIconButton(Transform parent, string iconKey) {
		string captured = iconKey;
		if (string.IsNullOrEmpty(captured)) {
			_iconButtons[string.Empty] = ScreenListBuilder.CreateItem(
				parent, "(None)", (Texture)null, () => SelectIcon(string.Empty),
				selected: string.IsNullOrEmpty(_board.ConfiguredIconKey), height: 32f);
			return;
		}
		string name = IconRegistry.GetDisplayLabel(captured);
		Texture2D thumb = IconRegistry.GetPickerThumbnail(captured);
		_iconButtons[captured] = ScreenListBuilder.CreateItem(
			parent, name, thumb, () => SelectIcon(captured),
			selected: string.Equals(_board.ConfiguredIconKey, captured, StringComparison.Ordinal), height: 32f);
	}

	/// <summary>Sets the board's icon, notifies listeners and updates the highlight.</summary>
	private void SelectIcon(string iconKey) {
		_board.ConfiguredIconKey = iconKey ?? string.Empty;
		_board.NotifyConfigMutated();
		SyncSelection();
	}
}

/// <summary>Category filter dropdown builder and key matching helper for <see cref="SignBoardIconPicker"/>.</summary>
internal static class SignBoardIconFilter {
	/// <summary>Labels for the icon category dropdown.</summary>
	private static readonly string[] IconCategoryLabels = { "All Icons", "Safety & ISO", "Facilities", "Chemicals", "Custom" };

	/// <summary>Builds the category dropdown row.</summary>
	internal static void BuildCategoryRow(Transform parent, int initialIndex, Action<int> onChanged) {
		GameObject catRow = ScreenBuilder.CreateRow(parent, "IconCatRow", height: 28f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(catRow.transform, "Icon");
		TMP_Dropdown catDropdown = ScreenInputBuilder.CreateDropdown(catRow.transform, IconCategoryLabels, onChanged, height: 28f);
		catDropdown.SetValueWithoutNotify(initialIndex);
		UiPrimitives.SetFixedSize(catDropdown.GetComponent<LayoutElement>(), width: 170f, height: 28f);
	}

	/// <summary>Lists the icon keys in a category, starting with the empty (None) key.</summary>
	internal static List<string> CollectKeysForCategory(int categoryIndex) {
		List<string> keys = new() { string.Empty };
		keys.AddRange(IconRegistry.GetAllIconKeys().Where(k => MatchesIconCategory(k, categoryIndex)));
		return keys;
	}

	/// <summary>Whether an icon key belongs to the given category.</summary>
	private static bool MatchesIconCategory(string key, int categoryIndex) {
		if (string.IsNullOrEmpty(key)) return false;
		if (!IconRegistry.TryGetBuiltinId(key, out SignIconId id)) {
			if (key.StartsWith(IconRegistry.BuiltinPrefix, StringComparison.OrdinalIgnoreCase)) {
				return categoryIndex == 0 || categoryIndex == 2;
			}
			return categoryIndex == 0 || categoryIndex == 4;
		}
		int v = (int)id;
		return categoryIndex switch {
			1 => v >= 100 && v < 300,
			2 => v < 100 || (v >= 300 && v < 400),
			3 => v >= 400,
			4 => false,
			_ => true
		};
	}
}

/// <summary>Display mode, arrow direction, colour swatch, and hazard border settings page for <see cref="SignBoardConfigScreen"/>.</summary>
internal sealed class SignBoardSettingsPage {
	/// <summary>Labels for the arrow direction dropdown.</summary>
	private static readonly string[] ArrowLabels = { "None", "Left", "Right", "Up", "Down", "Up-Left", "Up-Right", "Down-Left", "Down-Right" };

	/// <summary>The circuitboard this UI configures.</summary>
	private readonly SignCircuitboard _board;
	/// <summary>Callback invoked when the back button is pressed.</summary>
	private readonly Action _onBack;

	/// <summary>Root of the settings page.</summary>
	private GameObject _root;
	/// <summary>Dropdown for the display mode.</summary>
	private TMP_Dropdown _modeDropdown;
	/// <summary>Section header for the arrow dropdown, hidden when unused.</summary>
	private GameObject _arrowHeader;
	/// <summary>Dropdown for the arrow direction.</summary>
	private TMP_Dropdown _arrowDropdown;
	/// <summary>Toggle for the hazard stripe border.</summary>
	private Toggle _hazardToggle;
	/// <summary>Background colour swatches.</summary>
	private List<Image> _bgSwatches;
	/// <summary>Foreground colour swatches.</summary>
	private List<Image> _fgSwatches;

	/// <summary>Creates the settings page for the given board and back callback.</summary>
	public SignBoardSettingsPage(SignCircuitboard board, Action onBack) {
		_board = board;
		_onBack = onBack;
	}

	/// <summary>Builds the mode, arrow, colour and border controls inside the viewport.</summary>
	public void Build(RectTransform viewport) {
		_root = ScreenBuilder.CreatePage(viewport, "SettingsConfigPage");
		var (settingsHdr, _) = ScreenBuilder.CreateHeader(_root.transform, "Sign Settings");
		ScreenButtonBuilder.Create(settingsHdr.transform, "BACK", _onBack, height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Display Mode");
		_modeDropdown = ScreenInputBuilder.CreateDropdown(_root.transform, SignCircuitboard.ModeLabels, OnModeSelected, height: 34f);

		_arrowHeader = ScreenBuilder.CreateSectionHeader(_root.transform, "Arrow Direction").gameObject;
		_arrowDropdown = ScreenInputBuilder.CreateDropdown(_root.transform, ArrowLabels, OnArrowSelected, height: 34f);

		Color[] palette = TransitPalette.GetSelectableColors();
		ScreenBuilder.CreateSectionHeader(_root.transform, "Background Colour");
		_bgSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_root.transform, palette, _board.BgColorIndex, idx => {
			_board.BgColorIndex = idx;
			_board.NotifyConfigMutated();
		}, height: 26f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Foreground Colour");
		_fgSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_root.transform, palette, _board.FgColorIndex, idx => {
			_board.FgColorIndex = idx;
			_board.NotifyConfigMutated();
		}, height: 26f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Border");
		_hazardToggle = ScreenButtonBuilder.CreateToggle(_root.transform, "Hazard Border", _board.HazardStripes, isOn => {
			if (_board.HazardStripes == isOn) return;
			_board.HazardStripes = isOn;
			_board.NotifyConfigMutated();
		}, height: 34f);

		Refresh();
	}

	/// <summary>Shows or hides the settings page.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
	}

	/// <summary>Updates every control from the board's current values.</summary>
	public void Refresh() {
		if (_modeDropdown != null) _modeDropdown.SetValueWithoutNotify(Mathf.Clamp(_board.ConfiguredMode, 0, SignCircuitboard.ModeLabels.Length - 1));
		if (_arrowDropdown != null) _arrowDropdown.SetValueWithoutNotify(Mathf.Clamp((int)_board.ConfiguredArrow, 0, ArrowLabels.Length - 1));
		SyncArrowSectionVisibility();
		ScreenInputBuilder.SetColorSwatchSelected(_bgSwatches, _board.BgColorIndex);
		ScreenInputBuilder.SetColorSwatchSelected(_fgSwatches, _board.FgColorIndex);
		ScreenButtonBuilder.SetToggleState(_hazardToggle, _board.HazardStripes);
	}

	/// <summary>Applies a newly chosen display mode.</summary>
	private void OnModeSelected(int idx) {
		int next = Mathf.Clamp(idx, 0, SignCircuitboard.ModeLabels.Length - 1);
		if (_board.ConfiguredMode == next) return;
		_board.ConfiguredMode = next;
		SyncArrowSectionVisibility();
		_board.NotifyConfigMutated();
	}

	/// <summary>Applies a newly chosen arrow direction.</summary>
	private void OnArrowSelected(int idx) {
		ArrowDirection next = Enum.IsDefined(typeof(ArrowDirection), idx) ? (ArrowDirection)idx : ArrowDirection.None;
		if (_board.ConfiguredArrow == next) return;
		_board.ConfiguredArrow = next;
		_board.NotifyConfigMutated();
	}

	/// <summary>Shows the arrow controls only for the mode that uses them.</summary>
	private void SyncArrowSectionVisibility() {
		bool show = _board.ConfiguredMode == 4;
		if (_arrowHeader != null) _arrowHeader.SetActive(show);
		if (_arrowDropdown != null) _arrowDropdown.gameObject.SetActive(show);
	}
}
