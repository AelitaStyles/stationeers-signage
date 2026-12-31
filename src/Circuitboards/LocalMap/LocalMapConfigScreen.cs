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
/// Builds and manages the Local Map configuration pages (scan, rotate, title, room list,
/// and per-room name/visibility/colour editor) for <see cref="LocalMapCircuitboard"/>.
/// </summary>
internal sealed class LocalMapConfigScreen {
	private readonly LocalMapCircuitboard _board;

	private GameObject _mainConfigPage;
	private Button _titlePromptButton;
	private Button _rotateButton;
	private RectTransform _roomListContent;
	private LocalMapRoomEditorPage _roomEditor;

	public LocalMapConfigScreen(LocalMapCircuitboard board) {
		_board = board;
	}

	/// <summary>Builds the main config page and room-edit sub-page inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		BuildMainPage(viewport);
		_roomEditor = new LocalMapRoomEditorPage(_board, () => ShowPage(editRoom: false), RebuildRoomList);
		_roomEditor.Build(viewport);
		ShowPage(editRoom: false);
		RebuildRoomList();
	}

	/// <summary>Resets to the main config page and rebuilds the room list.</summary>
	public void ResetToMain() {
		ShowPage(editRoom: false);
		RebuildRoomList();
	}

	/// <summary>Rebuilds the room toggle list from the current floor-plan snapshot.</summary>
	public void RebuildRoomList() {
		if (_roomListContent == null) return;
		UiPrimitives.ClearChildren(_roomListContent);

		LocalMapSnapshot snap = _board.Snapshot;
		if (snap == null || snap.Rooms.Count == 0) {
			TextMeshProUGUI empty = UiPrimitives.CreateLabel(
				_roomListContent, "No rooms scanned yet.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			empty.enableWordWrapping = true;
			return;
		}

		for (int i = 0; i < snap.Rooms.Count; i++) {
			AddRoomRow(snap.Rooms[i], i);
		}
	}

	/// <summary>Refreshes all config controls after an external network or save update.</summary>
	public void RefreshAfterExternalUpdate(bool isNormalMode) {
		UpdateRotateLabel();
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.MapTitle);
		if (!isNormalMode) {
			RebuildRoomList();
			_roomEditor?.RefreshIfActive();
		}
	}

	private void BuildMainPage(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Local Map");

		GameObject actionRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 34f, spacing: 6f);
		ScreenButtonBuilder.Create(actionRow.transform, "Scan Floor Plan", _board.HandleScanClicked, height: 34f, width: -1f, ScreenVariant.Neutral);
		_rotateButton = ScreenButtonBuilder.Create(actionRow.transform, $"Rot {_board.RotationQuarterTurns * 90}°", () => {
			_board.RotateClockwise();
			UpdateRotateLabel();
		}, height: 34f, width: 96f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(
			_mainConfigPage.transform, "Map Title", "FLOOR PLAN", _board.MapTitle, submitted => {
				_board.SetMapTitle(submitted);
				ScreenInputBuilder.SetPromptValue(_titlePromptButton, _board.MapTitle);
			}, height: 32f);
		_titlePromptButton = titleBtn;

		ScreenBuilder.CreateSectionHeader(_mainConfigPage.transform, "Rooms");
		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_roomListContent = content;
	}

	private void AddRoomRow(LocalMapSnapshot.RoomEntry room, int roomIdx) {
		Color chipColor = room.ColorIndex >= 0
			? TransitPalette.GetColor(room.ColorIndex)
			: LocalMapRenderer.ResolveRoomFill(-1, roomIdx);
		ScreenLayoutBuilder.CreateColoredToggleRow(
			_roomListContent,
			$"Room_{room.RoomId}",
			isOn: !room.Hidden,
			chipColor,
			$"{room.Name} ({room.Cells.Count})",
			onToggle: () => {
				room.Hidden = !room.Hidden;
				_board.NotifyMapMutated();
				RebuildRoomList();
			},
			onSelect: () => OpenRoomEditor(roomIdx));
	}

	private void ShowPage(bool editRoom) {
		if (!editRoom) _roomEditor?.ClearEditingIndex();
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editRoom);
		_roomEditor?.SetActive(editRoom);
	}

	private void OpenRoomEditor(int roomIndex) {
		LocalMapSnapshot snap = _board.Snapshot;
		if (snap == null || roomIndex < 0 || roomIndex >= snap.Rooms.Count) return;
		_roomEditor?.SetEditingIndex(roomIndex);
		ShowPage(editRoom: true);
	}

	private void UpdateRotateLabel() =>
		ScreenButtonBuilder.SetLabel(_rotateButton, $"Rot {_board.RotationQuarterTurns * 90}°");
}

/// <summary>Sub-page editor for a single room's name, visibility, and palette colour.</summary>
internal sealed class LocalMapRoomEditorPage {
	private readonly LocalMapCircuitboard _board;
	private readonly System.Action _onBack;
	private readonly System.Action _onRoomsChanged;

	private GameObject _root;
	private TextMeshProUGUI _headerLabel;
	private Button _nameButton;
	private Toggle _visToggle;
	private List<Image> _swatches;
	private int _editingRoomIndex = -1;

	public LocalMapRoomEditorPage(LocalMapCircuitboard board, System.Action onBack, System.Action onRoomsChanged) {
		_board = board;
		_onBack = onBack;
		_onRoomsChanged = onRoomsChanged;
	}

	/// <summary>Builds the room editor sub-page inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport) {
		_root = ScreenBuilder.CreatePage(viewport, "EditRoomPage");
		_headerLabel = ScreenLayoutBuilder.CreateSubPageHeader(_root.transform, "EDIT ROOM", _onBack, "EditHeader", ellipsis: true);

		var (editNameBtn, _) = ScreenInputBuilder.CreatePrompt(_root.transform, "Room Name", "Enter room name...", string.Empty, OnRoomNameSubmitted, height: 32f);
		_nameButton = editNameBtn;

		_visToggle = ScreenButtonBuilder.CreateToggle(_root.transform, "Visible on Map", true, OnRoomVisToggled, height: 34f);

		ScreenBuilder.CreateSectionHeader(_root.transform, "Room Colour");
		_swatches = ScreenInputBuilder.CreateColorSwatchStrip(_root.transform, TransitPalette.GetSelectableColors(), -1, OnRoomColorSelected);
		UiPrimitives.AddFlexSpacer(_root.transform);
	}

	/// <summary>Clears the currently selected room index.</summary>
	public void ClearEditingIndex() => _editingRoomIndex = -1;

	/// <summary>Sets the room index to display in the editor sub-page.</summary>
	public void SetEditingIndex(int index) => _editingRoomIndex = index;

	/// <summary>Shows or hides the room editor sub-page, refreshing its controls when shown.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
		if (active) RefreshWidgets();
	}

	/// <summary>Refreshes room editor controls when the sub-page is currently visible.</summary>
	public void RefreshIfActive() {
		if (_root != null && _root.activeSelf) RefreshWidgets();
	}

	private LocalMapSnapshot.RoomEntry GetEditingRoom() {
		LocalMapSnapshot snap = _board.Snapshot;
		if (snap == null || _editingRoomIndex < 0 || _editingRoomIndex >= snap.Rooms.Count) return null;
		return snap.Rooms[_editingRoomIndex];
	}

	private void RefreshWidgets() {
		LocalMapSnapshot.RoomEntry room = GetEditingRoom();
		if (room == null) {
			_onBack();
			return;
		}
		if (_headerLabel != null) _headerLabel.text = $"ROOM ({room.Cells.Count} CELLS)";
		ScreenInputBuilder.SetPromptValue(_nameButton, room.Name);
		if (_visToggle != null) ScreenButtonBuilder.SetToggleState(_visToggle, !room.Hidden);
		if (_swatches != null) ScreenInputBuilder.SetColorSwatchSelected(_swatches, room.ColorIndex);
	}

	private void OnRoomNameSubmitted(string submitted) {
		LocalMapSnapshot.RoomEntry room = GetEditingRoom();
		if (room == null) return;
		if (string.IsNullOrWhiteSpace(submitted)) {
			RefreshWidgets();
			return;
		}
		room.Name = submitted.Trim();
		RefreshWidgets();
		_board.NotifyMapMutated();
		_onRoomsChanged();
	}

	private void OnRoomVisToggled(bool isOn) {
		LocalMapSnapshot.RoomEntry room = GetEditingRoom();
		if (room == null || room.Hidden == !isOn) return;
		room.Hidden = !isOn;
		_board.NotifyMapMutated();
		_onRoomsChanged();
	}

	private void OnRoomColorSelected(int idx) {
		LocalMapSnapshot.RoomEntry room = GetEditingRoom();
		if (room == null) return;
		room.ColorIndex = room.ColorIndex == idx ? -1 : idx;
		RefreshWidgets();
		_board.NotifyMapMutated();
		_onRoomsChanged();
	}
}
