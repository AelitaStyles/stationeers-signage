// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Pictures;
using Signage.UI;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and manages the two-page configuration UI (slide list and slideshow settings)
/// for <see cref="PictureCircuitboard"/>.
/// </summary>
internal sealed class PictureBoardConfigScreen {
	/// <summary>The circuitboard this UI configures.</summary>
	private readonly PictureCircuitboard _board;

	/// <summary>Root of the slide list page.</summary>
	private GameObject _mainConfigPage;
	/// <summary>The slideshow settings sub-page.</summary>
	private PictureBoardSettingsPage _settingsPage;
	/// <summary>Label showing the slide count against the maximum.</summary>
	private TextMeshProUGUI _countBadge;
	/// <summary>Button that adds a slide.</summary>
	private Button _addBtn;
	/// <summary>Button that edits the selected slide.</summary>
	private Button _editBtn;
	/// <summary>Button that moves the selected slide earlier.</summary>
	private Button _upBtn;
	/// <summary>Button that moves the selected slide later.</summary>
	private Button _downBtn;
	/// <summary>Button that deletes the selected slide.</summary>
	private Button _deleteBtn;
	/// <summary>Scroll content holding the slide rows.</summary>
	private RectTransform _slideListContent;
	/// <summary>Row buttons for the slides currently listed.</summary>
	private readonly List<Button> _slideButtons = new();
	/// <summary>Thumbnail textures used by the listed rows, for change detection.</summary>
	private readonly List<Texture2D> _slideThumbTextures = new();

	/// <summary>Index of the selected slide, or -1 if none.</summary>
	public int SelectedSlideIndex { get; set; } = -1;

	/// <summary>Creates the config screen for the given board.</summary>
	public PictureBoardConfigScreen(PictureCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds the slide list and slideshow settings pages inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildSlideListPage(viewport);
		_settingsPage = new PictureBoardSettingsPage(_board, () => ShowSettingsPage(false));
		_settingsPage.Build(viewport);
		ShowSettingsPage(false);
	}

	/// <summary>Switches between the slide list page and the slideshow settings page.</summary>
	public void ShowSettingsPage(bool showSettings) {
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!showSettings);
		_settingsPage?.SetActive(showSettings);
	}

	/// <summary>Rebuilds the slide list UI and updates button interactability.</summary>
	public void RebuildSlideList() {
		if (_slideListContent == null) return;
		UiPrimitives.ClearChildren(_slideListContent);
		_slideButtons.Clear();
		_slideThumbTextures.Clear();

		IReadOnlyList<PictureSlide> slides = _board.Slides;
		if (SelectedSlideIndex >= slides.Count) {
			SelectedSlideIndex = slides.Count - 1;
		}

		List<int> indices = new(slides.Count);
		for (int i = 0; i < slides.Count; i++) {
			indices.Add(i);
		}

		if (_board.IsConfigScreenWide) {
			ScreenListBuilder.CreateMultiColumnGrid(_slideListContent, indices, columns: 2, rowPrefix: "SlidePair", rowHeight: 34f, spacing: 6f, renderCell: AddSlideButton);
		} else {
			for (int i = 0; i < indices.Count; i++) {
				AddSlideButton(_slideListContent, indices[i]);
			}
		}

		if (_countBadge != null) {
			_countBadge.text = $"{slides.Count} / {PictureBoardState.MaxSlides}";
		}
		SyncSlideSelection();
	}

	/// <summary>Syncs the settings dropdowns from the board's current values.</summary>
	public void SyncSettingsDropdowns() => _settingsPage?.SyncDropdowns();

	/// <summary>Rebuilds the slide list if any slide thumbnail matching <paramref name="hash"/> needs updating.</summary>
	public void RefreshThumbnailsForHash(string hash, Texture2D tex) {
		IReadOnlyList<PictureSlide> slides = _board.Slides;
		for (int i = 0; i < slides.Count; i++) {
			if (slides[i].Source == PictureSourceKind.CustomBlob
				&& slides[i].Key == hash
				&& (i >= _slideThumbTextures.Count || _slideThumbTextures[i] != tex)) {
				RebuildSlideList();
				return;
			}
		}
	}

	/// <summary>Builds the header, action row and scrolling slide list.</summary>
	private void BuildSlideListPage(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		_countBadge = PictureBoardListChrome.BuildHeader(_mainConfigPage.transform, () => ShowSettingsPage(true));
		PictureBoardListChrome.BuildActionRow(
			_mainConfigPage.transform,
			_board,
			() => SelectedSlideIndex,
			out _addBtn,
			out _editBtn,
			out _upBtn,
			out _downBtn,
			out _deleteBtn);

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_slideListContent = content;
		RebuildSlideList();
	}

	/// <summary>Adds a selectable row for the slide at the given index.</summary>
	private void AddSlideButton(Transform parent, int captured) {
		PictureSlide slide = _board.Slides[captured];
		Texture2D thumb = PictureCircuitboard.ResolveSlideTexture(slide);
		string label = slide.GetDisplayLabel(captured + 1);
		Button btn = ScreenListBuilder.CreateItem(parent, label, thumb, () => {
			SelectedSlideIndex = captured;
			SyncSlideSelection();
		}, selected: captured == SelectedSlideIndex, height: 34f);
		_slideButtons.Add(btn);
		_slideThumbTextures.Add(thumb);
	}

	/// <summary>Highlights the selected row and enables buttons that apply to it.</summary>
	private void SyncSlideSelection() {
		for (int i = 0; i < _slideButtons.Count; i++) {
			ScreenListBuilder.SetItemSelected(_slideButtons[i], i == SelectedSlideIndex);
		}
		int count = _board.Slides.Count;
		bool hasSel = SelectedSlideIndex >= 0 && SelectedSlideIndex < count;
		if (_addBtn != null) _addBtn.interactable = count < PictureBoardState.MaxSlides;
		if (_editBtn != null) _editBtn.interactable = hasSel;
		if (_upBtn != null) _upBtn.interactable = hasSel && SelectedSlideIndex > 0;
		if (_downBtn != null) _downBtn.interactable = hasSel && SelectedSlideIndex < count - 1;
		if (_deleteBtn != null) _deleteBtn.interactable = hasSel;
	}
}

/// <summary>Builds the header bar and slide CRUD action row for <see cref="PictureBoardConfigScreen"/>.</summary>
internal static class PictureBoardListChrome {
	/// <summary>Builds the title bar with the count badge and settings button, returning the badge.</summary>
	internal static TextMeshProUGUI BuildHeader(Transform parent, System.Action onOpenSettings) {
		var (hdr, _) = ScreenBuilder.CreateHeader(parent, "Picture");
		TextMeshProUGUI countBadge = UiPrimitives.CreateLabel(hdr.transform, "0 / 16", 13f, new Color(0.68f, 0.74f, 0.80f, 1f), FontStyles.Bold);
		countBadge.alignment = TextAlignmentOptions.MidlineRight;
		UiPrimitives.SetFixedSize(countBadge.gameObject.AddComponent<LayoutElement>(), width: 56f, height: 28f);
		ScreenButtonBuilder.CreateIconButton(
			hdr.transform, "Settings", ScreenAssets.SettingsGear, onOpenSettings,
			size: 30f, ScreenVariant.Neutral);
		return countBadge;
	}

	/// <summary>Builds the add, edit, reorder and delete buttons.</summary>
	internal static void BuildActionRow(
		Transform parent,
		PictureCircuitboard board,
		System.Func<int> getSelectedIndex,
		out Button addBtn,
		out Button editBtn,
		out Button upBtn,
		out Button downBtn,
		out Button deleteBtn
	) {
		GameObject actionRow = ScreenBuilder.CreateRow(parent, "ActionRow", height: 32f, spacing: 5f);
		addBtn = ScreenButtonBuilder.Create(actionRow.transform, "+ ADD", () => {
			if (board.Slides.Count < PictureBoardState.MaxSlides) {
				PicturePickerUI.OpenForSlide(board, -1);
			}
		}, height: 32f, width: -1f, ScreenVariant.Success);
		editBtn = ScreenButtonBuilder.Create(actionRow.transform, "EDIT", () => {
			int sel = getSelectedIndex();
			if (sel >= 0 && sel < board.Slides.Count) {
				PicturePickerUI.OpenForSlide(board, sel);
			}
		}, height: 32f, width: 58f, ScreenVariant.Neutral);
		upBtn = ScreenButtonBuilder.CreateIconButton(actionRow.transform, "MoveUp", ScreenAssets.ChevronUp, () => board.MoveSelectedSlide(-1), size: 32f, ScreenVariant.Neutral);
		downBtn = ScreenButtonBuilder.CreateIconButton(actionRow.transform, "MoveDown", ScreenAssets.ChevronDown, () => board.MoveSelectedSlide(1), size: 32f, ScreenVariant.Neutral);
		deleteBtn = ScreenButtonBuilder.Create(actionRow.transform, "DEL", board.DeleteSelectedSlide, height: 32f, width: 48f, ScreenVariant.Danger);
	}
}

/// <summary>Slideshow interval, transition, and playback settings sub-page for <see cref="PictureBoardConfigScreen"/>.</summary>
internal sealed class PictureBoardSettingsPage {
	/// <summary>The circuitboard this UI configures.</summary>
	private readonly PictureCircuitboard _board;
	/// <summary>Callback invoked when the back button is pressed.</summary>
	private readonly System.Action _onBack;

	/// <summary>Root of the settings page.</summary>
	private GameObject _root;
	/// <summary>Dropdown for the time each slide is shown.</summary>
	private TMP_Dropdown _intervalDropdown;
	/// <summary>Dropdown for the transition style.</summary>
	private TMP_Dropdown _transitionDropdown;
	/// <summary>Dropdown for the playback order.</summary>
	private TMP_Dropdown _playbackDropdown;

	/// <summary>Creates the settings page for the given board and back callback.</summary>
	public PictureBoardSettingsPage(PictureCircuitboard board, System.Action onBack) {
		_board = board;
		_onBack = onBack;
	}

	/// <summary>Builds the settings header and dropdowns inside the viewport.</summary>
	public void Build(RectTransform viewport) {
		_root = ScreenBuilder.CreatePage(viewport, "SettingsConfigPage");
		var (settingsHdr, _) = ScreenBuilder.CreateHeader(_root.transform, "Picture Settings");
		ScreenButtonBuilder.Create(settingsHdr.transform, "BACK", _onBack, height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Slide Interval");
		_intervalDropdown = ScreenInputBuilder.CreateDropdown(_root.transform, PictureBoardState.IntervalPresetLabels, _board.SetIntervalIndex, height: 34f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Transition");
		_transitionDropdown = ScreenInputBuilder.CreateDropdown(_root.transform, PictureBoardState.TransitionLabels, _board.SetTransitionMode, height: 34f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Playback Mode");
		_playbackDropdown = ScreenInputBuilder.CreateDropdown(_root.transform, PictureBoardState.PlaybackModeLabels, _board.SetPlaybackMode, height: 34f);

		SyncDropdowns();
	}

	/// <summary>Shows or hides the settings page.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
	}

	/// <summary>Sets the dropdowns to the board's values without firing change events.</summary>
	public void SyncDropdowns() {
		if (_intervalDropdown != null) {
			_intervalDropdown.SetValueWithoutNotify(Mathf.Clamp(_board.IntervalIndex, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1));
		}
		if (_transitionDropdown != null) {
			_transitionDropdown.SetValueWithoutNotify(Mathf.Clamp(_board.TransitionMode, 0, PictureBoardState.TransitionLabels.Length - 1));
		}
		if (_playbackDropdown != null) {
			_playbackDropdown.SetValueWithoutNotify(Mathf.Clamp(_board.PlaybackMode, 0, PictureBoardState.PlaybackModeLabels.Length - 1));
		}
	}
}
