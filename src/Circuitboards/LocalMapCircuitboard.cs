// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that renders a blueprint floor plan of connected rooms on the console's
/// current level, with manual refresh, room renaming, rotation, and a "You Are Here" marker.
/// </summary>
public sealed class LocalMapCircuitboard : CircuitboardBase {
	public string MapTitle = "FLOOR PLAN";
	public int RotationQuarterTurns; // 0, 1, 2, 3 (90-deg steps)
	public LocalMapSnapshot Snapshot = new();

	// Live screen widgets
	private TextMeshProUGUI _headerLabel;
	private RawImage _mapImage;
	private RectTransform _overlayContainer;
	private Texture2D _mapTexture;
	private Image _youAreHerePing;
	private TextMeshProUGUI _emptyHint;

	// Config screen widgets
	private GameObject _mainConfigPage;
	private GameObject _editRoomPage;
	private Button _titlePromptButton;
	private Button _rotateButton;
	private RectTransform _roomListContent;
	private TextMeshProUGUI _editRoomHeaderLabel;
	private Button _editRoomNameButton;
	private Toggle _editRoomVisToggle;
	private List<Image> _editRoomSwatches;
	private int _editingRoomIndex = -1;
	private Vector2 _lastViewportSize = new(400f, 400f);

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	protected override void OnDestroy() {
		if (_mapTexture != null) {
			Destroy(_mapTexture);
			_mapTexture = null;
		}
		base.OnDestroy();
	}

	protected override void BuildMainScreen(RectTransform viewport) {
		RectTransform surface = ScreenLayoutBuilder.CreateMaskedSurface(
			viewport, LocalMapRenderer.BlueprintBg, "BlueprintSurface", new RectOffset(24, 24, 18, 16), spacing: 8f);

		var (_, hdrLbl) = ScreenBuilder.CreateHeader(surface, MapTitle, muted: false);
		_headerLabel = hdrLbl;
		ScreenBuilder.CreateDivider(surface);

		GameObject mapStage = UiPrimitives.CreateChild(surface, "MapStage", typeof(RectTransform), typeof(RawImage), typeof(LayoutElement));
		LayoutElement le = mapStage.GetComponent<LayoutElement>();
		le.flexibleWidth = 1f;
		le.flexibleHeight = 1f;
		_mapImage = mapStage.GetComponent<RawImage>();
		_mapImage.color = Color.white;
		_mapImage.raycastTarget = false;

		GameObject overlayGo = UiPrimitives.CreateChild(mapStage.transform, "LabelsOverlay", typeof(RectTransform));
		_overlayContainer = overlayGo.GetComponent<RectTransform>();
		UiPrimitives.StretchFull(_overlayContainer);

		_emptyHint = UiPrimitives.CreateLabel(
			mapStage.transform,
			"NO FLOOR PLAN SCANNED",
			16f, ScreenTheme.TextMuted, FontStyles.Bold);
		_emptyHint.alignment = TextAlignmentOptions.Center;
		_emptyHint.enableWordWrapping = true;
		_emptyHint.raycastTarget = false;
		UiPrimitives.StretchFull(_emptyHint.rectTransform, paddingX: 20f, paddingY: 20f);

		RedrawMap();
	}

	protected override void BuildConfigScreen(RectTransform viewport) {
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Local Map");

		GameObject actionRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "Actions", height: 34f, spacing: 6f);
		ScreenButtonBuilder.Create(actionRow.transform, "Scan Floor Plan", HandleScanClicked, height: 34f, width: -1f, ScreenVariant.Neutral);
		_rotateButton = ScreenButtonBuilder.Create(actionRow.transform, $"Rot {RotationQuarterTurns * 90}°", () => {
			RotationQuarterTurns = (RotationQuarterTurns + 1) & 3;
			UpdateRotateLabel();
			RedrawMap();
			BroadcastConfig();
		}, height: 34f, width: 96f, ScreenVariant.Neutral);

		var (titleBtn, _) = ScreenInputBuilder.CreatePrompt(
			_mainConfigPage.transform, "Map Title", "FLOOR PLAN", MapTitle, submitted => {
				MapTitle = string.IsNullOrWhiteSpace(submitted) ? "FLOOR PLAN" : submitted.Trim();
				ScreenInputBuilder.SetPromptValue(_titlePromptButton, MapTitle);
				if (_headerLabel != null) _headerLabel.text = MapTitle.ToUpperInvariant();
				BroadcastConfig();
			}, height: 32f);
		_titlePromptButton = titleBtn;

		ScreenBuilder.CreateSectionHeader(_mainConfigPage.transform, "Rooms");
		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_roomListContent = content;

		// Sub-page for editing a single room (name, visibility, vanilla palette colour)
		_editRoomPage = ScreenBuilder.CreatePage(viewport, "EditRoomPage");
		_editRoomHeaderLabel = ScreenLayoutBuilder.CreateSubPageHeader(
			_editRoomPage.transform, "EDIT ROOM", () => ShowConfigPage(editRoom: false), "EditHeader", ellipsis: true);

		var (editNameBtn, _) = ScreenInputBuilder.CreatePrompt(
			_editRoomPage.transform, "Room Name", "Enter room name...", string.Empty, submitted => {
				LocalMapSnapshot.RoomEntry room = GetEditingRoom();
				if (room == null) return;
				if (string.IsNullOrWhiteSpace(submitted)) {
					RefreshEditRoomWidgets();
					return;
				}
				room.Name = submitted.Trim();
				RefreshEditRoomWidgets();
				RedrawMap();
				RebuildRoomList();
				BroadcastConfig();
			}, height: 32f);
		_editRoomNameButton = editNameBtn;

		_editRoomVisToggle = ScreenButtonBuilder.CreateToggle(_editRoomPage.transform, "Visible on Map", true, isOn => {
			LocalMapSnapshot.RoomEntry room = GetEditingRoom();
			if (room == null || room.Hidden == !isOn) return;
			room.Hidden = !isOn;
			RedrawMap();
			RebuildRoomList();
			BroadcastConfig();
		}, height: 34f);

		ScreenBuilder.CreateSectionHeader(_editRoomPage.transform, "Room Colour");
		_editRoomSwatches = ScreenInputBuilder.CreateColorSwatchStrip(
			_editRoomPage.transform, TransitPalette.GetSelectableColors(), -1, idx => {
				LocalMapSnapshot.RoomEntry room = GetEditingRoom();
				if (room == null) return;
				room.ColorIndex = (room.ColorIndex == idx) ? -1 : idx;
				RefreshEditRoomWidgets();
				RedrawMap();
				RebuildRoomList();
				BroadcastConfig();
			});

		UiPrimitives.AddFlexSpacer(_editRoomPage.transform);

		ShowConfigPage(editRoom: false);
		RebuildRoomList();
	}

	private LocalMapSnapshot.RoomEntry GetEditingRoom() {
		if (Snapshot == null || _editingRoomIndex < 0 || _editingRoomIndex >= Snapshot.Rooms.Count) {
			return null;
		}
		return Snapshot.Rooms[_editingRoomIndex];
	}

	private void ShowConfigPage(bool editRoom) {
		if (!editRoom) _editingRoomIndex = -1;
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!editRoom);
		if (_editRoomPage != null) _editRoomPage.SetActive(editRoom);
		if (editRoom) RefreshEditRoomWidgets();
	}

	private void OpenRoomEditor(int roomIndex) {
		if (Snapshot == null || roomIndex < 0 || roomIndex >= Snapshot.Rooms.Count) return;
		_editingRoomIndex = roomIndex;
		ShowConfigPage(editRoom: true);
	}

	private void RefreshEditRoomWidgets() {
		LocalMapSnapshot.RoomEntry room = GetEditingRoom();
		if (room == null) {
			ShowConfigPage(editRoom: false);
			return;
		}

		if (_editRoomHeaderLabel != null) {
			_editRoomHeaderLabel.text = $"ROOM ({room.Cells.Count} CELLS)";
		}
		ScreenInputBuilder.SetPromptValue(_editRoomNameButton, room.Name);
		if (_editRoomVisToggle != null) {
			ScreenButtonBuilder.SetToggleState(_editRoomVisToggle, !room.Hidden);
		}
		if (_editRoomSwatches != null) {
			ScreenInputBuilder.SetColorSwatchSelected(_editRoomSwatches, room.ColorIndex);
		}
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowConfigPage(editRoom: false);
			RebuildRoomList();
		}
	}

	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x > 32f && virtualSize.y > 32f) {
			_lastViewportSize = virtualSize;
			RedrawMap();
		}
	}

	private void HandleScanClicked() {
		Vector3 pos = HostConsole != null ? HostConsole.transform.position : transform.position;
		Snapshot = LocalMapScanner.ScanFloor(pos, Snapshot);
		RedrawMap();
		RebuildRoomList();
		BroadcastConfig();
	}

	private void UpdateRotateLabel() =>
		ScreenButtonBuilder.SetLabel(_rotateButton, $"Rot {RotationQuarterTurns * 90}°");

	private void RebuildRoomList() {
		if (_roomListContent == null) return;
		UiPrimitives.ClearChildren(_roomListContent);

		if (Snapshot == null || Snapshot.Rooms.Count == 0) {
			TextMeshProUGUI empty = UiPrimitives.CreateLabel(
				_roomListContent, "No rooms scanned yet.", 13f, ScreenTheme.TextMuted, FontStyles.Italic);
			empty.enableWordWrapping = true;
			return;
		}

		for (int i = 0; i < Snapshot.Rooms.Count; i++) {
			int roomIdx = i;
			LocalMapSnapshot.RoomEntry room = Snapshot.Rooms[i];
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
					RedrawMap();
					RebuildRoomList();
					BroadcastConfig();
				},
				onSelect: () => OpenRoomEditor(roomIdx));
		}
	}

	private void RedrawMap() {
		if (!ScreensBuilt || _mapImage == null || GameManager.IsBatchMode) return;
		if (_headerLabel != null) _headerLabel.text = (MapTitle ?? "FLOOR PLAN").ToUpperInvariant();
		UiPrimitives.ClearChildren(_overlayContainer);
		_youAreHerePing = null;

		List<LocalMapSnapshot.RoomEntry> visibleRooms = new();
		if (Snapshot != null) {
			foreach (var r in Snapshot.Rooms) {
				if (!r.Hidden && r.Cells.Count > 0) visibleRooms.Add(r);
			}
		}

		if (visibleRooms.Count == 0) {
			if (_emptyHint != null) _emptyHint.gameObject.SetActive(true);
			_mapImage.texture = null;
			_mapImage.color = Color.clear;
			return;
		}
		if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
		_mapImage.color = Color.white;

		Texture2D tex = EnsureCanvasTexture(ref _mapTexture, _lastViewportSize, minAspect: 0.5f);
		LocalMapRenderer.RenderResult result = LocalMapRenderer.Render(tex, Snapshot, visibleRooms, RotationQuarterTurns);
		_mapImage.texture = tex;

		foreach (var (name, normX, normY, labelColor) in result.RoomLabels) {
			CreateOverlayLabel(name, normX, normY, labelColor);
		}
		CreateYouAreHereMarker(result.ConsoleNormPos.x, result.ConsoleNormPos.y);
	}

	private void CreateOverlayLabel(string text, float normX, float normY, Color color) {
		if (_overlayContainer == null || string.IsNullOrWhiteSpace(text)) return;
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(_overlayContainer, text, 13f, color, FontStyles.Bold);
		lbl.alignment = TextAlignmentOptions.Center;
		lbl.enableWordWrapping = true;
		lbl.overflowMode = TextOverflowModes.Ellipsis;
		lbl.raycastTarget = false;
		RectTransform rt = lbl.rectTransform;
		rt.anchorMin = new Vector2(normX, normY);
		rt.anchorMax = new Vector2(normX, normY);
		rt.pivot = new Vector2(0.5f, 0.5f);
		rt.anchoredPosition = Vector2.zero;
		rt.sizeDelta = new Vector2(110f, 34f);
	}

	private void CreateYouAreHereMarker(float normX, float normY) {
		if (_overlayContainer == null) return;

		GameObject anchor = UiPrimitives.CreateChild(_overlayContainer, "YouAreHere", typeof(RectTransform));
		RectTransform anchorRt = anchor.GetComponent<RectTransform>();
		anchorRt.anchorMin = new Vector2(normX, normY);
		anchorRt.anchorMax = new Vector2(normX, normY);
		anchorRt.pivot = new Vector2(0.5f, 0.5f);
		anchorRt.anchoredPosition = Vector2.zero;
		anchorRt.sizeDelta = new Vector2(14f, 14f);

		// Calm expanding sonar ring behind the stationary pin
		GameObject pingGo = UiPrimitives.CreateChild(anchor.transform, "Ping", typeof(RectTransform), typeof(Image));
		RectTransform pingRt = pingGo.GetComponent<RectTransform>();
		pingRt.anchorMin = new Vector2(0.5f, 0.5f);
		pingRt.anchorMax = new Vector2(0.5f, 0.5f);
		pingRt.pivot = new Vector2(0.5f, 0.5f);
		pingRt.anchoredPosition = Vector2.zero;
		pingRt.sizeDelta = new Vector2(14f, 14f);
		_youAreHerePing = pingGo.GetComponent<Image>();
		_youAreHerePing.sprite = ScreenAssets.CircleRing;
		_youAreHerePing.color = new Color(1f, 1f, 1f, 0.5f);
		_youAreHerePing.raycastTarget = false;

		// Crisp stationary white pin dot
		GameObject dotGo = UiPrimitives.CreateChild(anchor.transform, "Dot", typeof(RectTransform), typeof(Image));
		RectTransform dotRt = dotGo.GetComponent<RectTransform>();
		dotRt.anchorMin = new Vector2(0.5f, 0.5f);
		dotRt.anchorMax = new Vector2(0.5f, 0.5f);
		dotRt.pivot = new Vector2(0.5f, 0.5f);
		dotRt.anchoredPosition = Vector2.zero;
		dotRt.sizeDelta = new Vector2(10f, 10f);
		Image dotImg = dotGo.GetComponent<Image>();
		dotImg.sprite = ScreenAssets.CircleFill;
		dotImg.color = Color.white;
		dotImg.raycastTarget = false;

		// Architectural inward callout label (extends right on left half of map, left on right half)
		bool placeRight = normX <= 0.55f;
		TextMeshProUGUI tag = UiPrimitives.CreateLabel(anchor.transform, "YOU ARE HERE", 10f, Color.white, FontStyles.Bold);
		tag.alignment = placeRight ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
		tag.characterSpacing = 0.8f;
		tag.enableWordWrapping = false;
		tag.raycastTarget = false;
		RectTransform tagRt = tag.rectTransform;
		tagRt.anchorMin = new Vector2(placeRight ? 1f : 0f, 0.5f);
		tagRt.anchorMax = new Vector2(placeRight ? 1f : 0f, 0.5f);
		tagRt.pivot = new Vector2(placeRight ? 0f : 1f, 0.5f);
		tagRt.anchoredPosition = new Vector2(placeRight ? 7f : -7f, 0f);
		tagRt.sizeDelta = new Vector2(96f, 16f);

		Shadow dropShadow = tag.gameObject.AddComponent<Shadow>();
		dropShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
		dropShadow.effectDistance = new Vector2(1f, -1f);
	}

	private void Update() {
		if (_youAreHerePing == null || !IsScreenVisibleToPlayer()) return;
		const float cycleSeconds = 2.6f;
		float t = (Time.unscaledTime % cycleSeconds) / cycleSeconds;
		float eased = 1f - (1f - t) * (1f - t);
		float scale = Mathf.Lerp(1.0f, 2.3f, eased);
		float alpha = (1f - t) * (1f - t) * 0.55f;
		_youAreHerePing.rectTransform.localScale = new Vector3(scale, scale, 1f);
		_youAreHerePing.color = new Color(1f, 1f, 1f, alpha);
	}

	public override void RefreshAfterExternalUpdate() {
		UpdateRotateLabel();
		if (_headerLabel != null) _headerLabel.text = (MapTitle ?? "FLOOR PLAN").ToUpperInvariant();
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, MapTitle);
		RedrawMap();
		if (!IsNormalMode) {
			RebuildRoomList();
			if (_editRoomPage != null && _editRoomPage.activeSelf) {
				RefreshEditRoomWidgets();
			}
		}
	}

	public override string SerializePayload() {
		string snap = Snapshot != null ? Snapshot.Serialize() : string.Empty;
		return $"LMAP1|{RotationQuarterTurns}|{PayloadEncoding.Encode(MapTitle ?? "FLOOR PLAN")}|{snap}";
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		int p1 = payload.IndexOf('|');
		if (p1 < 0 || payload.Substring(0, p1) != "LMAP1") return;
		int p2 = payload.IndexOf('|', p1 + 1);
		int p3 = p2 >= 0 ? payload.IndexOf('|', p2 + 1) : -1;
		if (p2 < 0 || p3 < 0) return;

		if (int.TryParse(payload.Substring(p1 + 1, p2 - p1 - 1), out int rot)) {
			RotationQuarterTurns = rot & 3;
		}
		MapTitle = PayloadEncoding.Decode(payload.Substring(p2 + 1, p3 - p2 - 1), "FLOOR PLAN");
		Snapshot = LocalMapSnapshot.Deserialize(payload.Substring(p3 + 1));
	}
}
