// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Icons;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Searchable icon tile grid embedded in <see cref="DoorLabelUI"/> for picking door icon labels.
/// </summary>
internal sealed class DoorLabelIconPicker {
	private readonly Action<string> _onIconSelected;
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	private GameObject _section;
	private TMP_InputField _searchInput;
	private Transform _content;
	private int _builtIconCount;

	public bool IsSearchFocused => _searchInput != null && _searchInput.isFocused;

	public DoorLabelIconPicker(Action<string> onIconSelected) {
		_onIconSelected = onIconSelected;
	}

	/// <summary>Builds the searchable icon section inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_section = ModalBuilder.CreateSection(panel, "IconSection");
		_searchInput = InputFieldBuilder.Create(_section.transform, "Search", 48, height: 32f, multiLine: false);
		InputFieldBuilder.AttachSearchIcon(_searchInput);
		_searchInput.onValueChanged.AddListener(ApplySearchFilter);

		var (_, iconContent, _) = ScrollAreaBuilder.Create(
			_section.transform, 196f, useGrid: true, cellSize: new Vector2(73f, 54f), columns: 6);
		_content = iconContent;
		PopulateMissingTiles();
	}

	/// <summary>Populates any custom icons registered since the picker was last opened.</summary>
	public void EnsureUpToDate() {
		if (_content == null || _builtIconCount == IconRegistry.TotalIconCount) return;
		PopulateMissingTiles();
	}

	/// <summary>Clears the search input and unhides all icon tiles.</summary>
	public void ResetSearch() {
		if (_searchInput == null) return;
		_searchInput.SetTextWithoutNotify(string.Empty);
		ApplySearchFilter(string.Empty);
	}

	/// <summary>Shows or hides the icon picker section.</summary>
	public void SetVisible(bool visible) {
		if (_section != null) _section.SetActive(visible);
	}

	/// <summary>Highlights the currently selected icon tile.</summary>
	public void SyncSelection(string selectedKey) {
		string selected = selectedKey ?? string.Empty;
		foreach (var kv in _iconButtons) {
			TileBuilder.SetSelected(kv.Value, string.Equals(kv.Key, selected, StringComparison.Ordinal));
		}
	}

	/// <summary>Returns the first selectable icon key in the registry, excluding the blank circle key.</summary>
	public static string FirstSelectableIconKey() {
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (!string.IsNullOrEmpty(key) && key != IconRegistry.CircleKey) {
				return key;
			}
		}
		return string.Empty;
	}

	private void PopulateMissingTiles() {
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (!string.IsNullOrEmpty(key) && key != IconRegistry.CircleKey && !_iconButtons.ContainsKey(key)) {
				AddIconTile(_content, key);
			}
		}
		_builtIconCount = IconRegistry.TotalIconCount;
	}

	private void AddIconTile(Transform iconContent, string iconKey) {
		string captured = iconKey;
		Texture2D tex = IconRegistry.GetPickerThumbnail(captured);
		Button tile = TileBuilder.CreateIcon(iconContent, tex, IconRegistry.GetDisplayLabel(captured), () => _onIconSelected(captured));
		_iconButtons[captured] = tile;
	}

	private void ApplySearchFilter(string query) {
		string trimmed = (query ?? string.Empty).Trim();
		string[] tokens = string.IsNullOrEmpty(trimmed)
			? Array.Empty<string>()
			: trimmed.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

		foreach (var kv in _iconButtons) {
			kv.Value.gameObject.SetActive(MatchesTokens(kv.Key, tokens));
		}
	}

	private static bool MatchesTokens(string iconKey, string[] tokens) {
		if (tokens.Length == 0) return true;
		string haystack = $"{IconRegistry.GetDisplayLabel(iconKey).ToLowerInvariant()} {IconRegistry.GetSearchText(iconKey)}";
		for (int i = 0; i < tokens.Length; i++) {
			if (haystack.IndexOf(tokens[i], StringComparison.Ordinal) < 0) {
				return false;
			}
		}
		return true;
	}
}
