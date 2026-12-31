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
using Object = UnityEngine.Object;

namespace Signage.UI;

/// <summary>
/// Searchable icon grid and cached arrow dropdown sprite list for <see cref="SignPickerUI"/>.
/// </summary>
internal sealed class SignPickerIconSection {
	private readonly Action<string> _onIconSelected;
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	private GameObject _section;
	private TMP_InputField _searchInput;
	private Transform _content;
	private int _builtCustomIconCount;

	public SignPickerIconSection(Action<string> onIconSelected) {
		_onIconSelected = onIconSelected;
	}

	/// <summary>Builds the searchable icon grid inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		SignIconGridChrome.Build(panel, ApplySearchFilter, out _section, out _searchInput, out _content);
		AddIconTile(_content, string.Empty);
		AddIconTile(_content, IconRegistry.CircleKey);
		foreach (string key in IconRegistry.GetAllIconKeys().Where(k => !string.IsNullOrEmpty(k) && k != IconRegistry.CircleKey)) {
			AddIconTile(_content, key);
		}
		_builtCustomIconCount = IconRegistry.TotalIconCount;
	}

	/// <summary>Adds any custom icons registered since the picker was last opened.</summary>
	public void EnsureUpToDate() {
		if (_content == null || _builtCustomIconCount == IconRegistry.TotalIconCount) return;
		foreach (string key in IconRegistry.GetAllIconKeys().Where(k => !string.IsNullOrEmpty(k) && !_iconButtons.ContainsKey(k))) {
			AddIconTile(_content, key);
		}
		_builtCustomIconCount = IconRegistry.TotalIconCount;
	}

	/// <summary>Clears the search query and shows all icon tiles.</summary>
	public void ResetSearch() {
		if (_searchInput == null) return;
		_searchInput.SetTextWithoutNotify(string.Empty);
		ApplySearchFilter(string.Empty);
	}

	/// <summary>Shows or hides the icon section.</summary>
	public void SetVisible(bool visible) {
		if (_section != null) _section.SetActive(visible);
	}

	/// <summary>Highlights the tile matching <paramref name="face"/>'s selected icon.</summary>
	public void SyncHighlight(SignFaceState face) {
		bool circlePicked = face.IsCircleIcon || face.HasLineBadge;
		string highlightedIcon = circlePicked ? IconRegistry.CircleKey : (face.IconKey ?? string.Empty);
		foreach (var kv in _iconButtons) {
			TileBuilder.SetSelected(kv.Value, string.Equals(kv.Key, highlightedIcon, StringComparison.Ordinal));
		}
	}

	private void AddIconTile(Transform iconContent, string iconKey) {
		string captured = iconKey ?? string.Empty;
		Texture2D tex = IconRegistry.GetPickerThumbnail(captured);
		string label = string.IsNullOrEmpty(captured) ? "None" : IconRegistry.GetDisplayLabel(captured);
		Button tile = TileBuilder.CreateIcon(iconContent, tex, label, () => _onIconSelected(captured));
		_iconButtons[captured] = tile;
	}

	private void ApplySearchFilter(string query) =>
		SignIconGridChrome.ApplySearchFilter(_iconButtons, query);
}

/// <summary>Builds the icon picker section chrome and filters tiles by search query.</summary>
internal static class SignIconGridChrome {
	/// <summary>Builds the searchable icon grid section inside <paramref name="panel"/>.</summary>
	internal static void Build(
		Transform panel,
		Action<string> onSearchChanged,
		out GameObject section,
		out TMP_InputField searchInput,
		out Transform content
	) {
		section = ModalBuilder.CreateSection(panel, "IconSection");
		searchInput = InputFieldBuilder.Create(section.transform, "Search", 48, height: 32f, multiLine: false);
		InputFieldBuilder.AttachSearchIcon(searchInput);
		searchInput.onValueChanged.AddListener(val => onSearchChanged(val));

		var (_, iconContent, _) = ScrollAreaBuilder.Create(section.transform, 184f, useGrid: true, cellSize: new Vector2(73f, 54f), columns: 6);
		content = iconContent;
	}

	/// <summary>Shows only icon tiles matching all whitespace-separated tokens in <paramref name="query"/>.</summary>
	internal static void ApplySearchFilter(Dictionary<string, Button> iconButtons, string query) {
		string trimmed = (query ?? string.Empty).Trim();
		string[] tokens = string.IsNullOrEmpty(trimmed)
			? Array.Empty<string>()
			: trimmed.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

		foreach (var kv in iconButtons) {
			kv.Value.gameObject.SetActive(MatchesTokens(kv.Key, tokens));
		}
	}

	private static bool MatchesTokens(string iconKey, string[] tokens) {
		if (tokens.Length == 0) return true;
		if (string.IsNullOrEmpty(iconKey)) return false;

		string haystack = $"{IconRegistry.GetDisplayLabel(iconKey).ToLowerInvariant()} {IconRegistry.GetSearchText(iconKey)}";
		for (int i = 0; i < tokens.Length; i++) {
			if (haystack.IndexOf(tokens[i], StringComparison.Ordinal) < 0) {
				return false;
			}
		}
		return true;
	}
}

/// <summary>Caches dropdown sprites for all <see cref="ArrowDirection"/> entries.</summary>
internal static class SignArrowDropdownCache {
	private static readonly string[] ArrowLabels = {
		"None", "Left", "Right", "Up", "Down", "Up-Left", "Up-Right", "Down-Left", "Down-Right"
	};

	private static List<(string label, Sprite icon)> _cachedArrowOptions;
	private static Texture2D _blankArrowTexture;

	/// <summary>Returns cached dropdown options pairing each <see cref="ArrowDirection"/> label with its sprite.</summary>
	internal static List<(string label, Sprite icon)> GetOptions() {
		if (_cachedArrowOptions != null) return _cachedArrowOptions;

		_blankArrowTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false) {
			hideFlags = HideFlags.HideAndDontSave
		};
		_blankArrowTexture.SetPixel(0, 0, Color.clear);
		_blankArrowTexture.Apply(false, true);
		Sprite blankSprite = Sprite.Create(_blankArrowTexture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f));
		blankSprite.hideFlags = HideFlags.HideAndDontSave;

		_cachedArrowOptions = new List<(string, Sprite)>(ArrowLabels.Length);
		for (int i = 0; i < ArrowLabels.Length; i++) {
			ArrowDirection dir = (ArrowDirection)i;
			Texture2D tex = dir != ArrowDirection.None ? IconRegistry.GetArrowTexture(dir) : null;
			Sprite sprite = tex != null
				? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f))
				: blankSprite;
			if (sprite != null) sprite.hideFlags = HideFlags.HideAndDontSave;
			_cachedArrowOptions.Add((ArrowLabels[i], sprite));
		}
		return _cachedArrowOptions;
	}

	/// <summary>Destroys cached arrow dropdown sprites and placeholder texture on plugin teardown.</summary>
	internal static void Shutdown() {
		if (_cachedArrowOptions != null) {
			HashSet<Sprite> destroyed = new();
			foreach (var (_, sprite) in _cachedArrowOptions) {
				if (sprite != null && destroyed.Add(sprite)) Object.Destroy(sprite);
			}
			_cachedArrowOptions = null;
		}
		if (_blankArrowTexture != null) {
			Object.Destroy(_blankArrowTexture);
			_blankArrowTexture = null;
		}
	}
}
