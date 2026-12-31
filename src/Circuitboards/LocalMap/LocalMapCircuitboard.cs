// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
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
	public string MapTitle { get; set; } = "FLOOR PLAN";
	public int RotationQuarterTurns { get; set; } // 0, 1, 2, 3 (90-deg steps)
	public LocalMapSnapshot Snapshot { get; set; } = new();

	private Texture2D _mapTexture;
	private Vector2 _lastViewportSize = new(400f, 400f);
	private LocalMapMainView _mainView;
	private LocalMapConfigScreen _configScreen;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	/// <inheritdoc />
	protected override void OnDestroy() {
		if (_mapTexture != null) {
			Destroy(_mapTexture);
			_mapTexture = null;
		}
		base.OnDestroy();
	}

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		_mainView = new LocalMapMainView();
		_mainView.Build(viewport, MapTitle);
		RedrawMap();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new LocalMapConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) _configScreen?.ResetToMain();
	}

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x > 32f && virtualSize.y > 32f) {
			_lastViewportSize = virtualSize;
			RedrawMap();
		}
	}

	/// <summary>Rescans rooms on the console's current floor, redraws the blueprint, and syncs to peers.</summary>
	internal void HandleScanClicked() {
		Vector3 pos = HostConsole != null ? HostConsole.transform.position : transform.position;
		Snapshot = LocalMapScanner.ScanFloor(pos, Snapshot);
		RedrawMap();
		_configScreen?.RebuildRoomList();
		BroadcastConfig();
	}

	/// <summary>Rotates the rendered floor plan 90 degrees clockwise and broadcasts the change.</summary>
	internal void RotateClockwise() {
		RotationQuarterTurns = (RotationQuarterTurns + 1) & 3;
		NotifyMapMutated();
	}

	/// <summary>Updates the floor plan title header and broadcasts the change.</summary>
	internal void SetMapTitle(string submitted) {
		MapTitle = string.IsNullOrWhiteSpace(submitted) ? "FLOOR PLAN" : submitted.Trim();
		_mainView?.SetTitle(MapTitle);
		BroadcastConfig();
	}

	/// <summary>Redraws the floor plan texture and broadcasts the updated snapshot to peers.</summary>
	internal void NotifyMapMutated() {
		RedrawMap();
		BroadcastConfig();
	}

	private void RedrawMap() {
		if (!ScreensBuilt || _mainView == null || GameManager.IsBatchMode) return;
		Texture2D tex = EnsureCanvasTexture(ref _mapTexture, _lastViewportSize, minAspect: 0.5f);
		_mainView.Redraw(MapTitle, Snapshot, RotationQuarterTurns, tex);
	}

	private void Update() {
		if (_mainView != null && IsScreenVisibleToPlayer()) {
			_mainView.AnimatePing();
		}
	}

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		_mainView?.SetTitle(MapTitle);
		RedrawMap();
		_configScreen?.RefreshAfterExternalUpdate(IsNormalMode);
	}

	/// <inheritdoc />
	public override string SerializePayload() {
		string snap = Snapshot != null ? Snapshot.Serialize() : string.Empty;
		return $"LMAP1|{RotationQuarterTurns}|{PayloadEncoding.Encode(MapTitle ?? "FLOOR PLAN")}|{snap}";
	}

	/// <inheritdoc />
	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		int p1 = payload.IndexOf('|');
		if (p1 < 0 || payload.Substring(0, p1) != "LMAP1") return;
		int p2 = payload.IndexOf('|', p1 + 1);
		int p3 = p2 >= 0 ? payload.IndexOf('|', p2 + 1) : -1;
		if (p2 < 0 || p3 < 0) return;

		if (int.TryParse(payload.Substring(p1 + 1, p2 - p1 - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rot)) {
			RotationQuarterTurns = rot & 3;
		}
		string title = PayloadEncoding.Decode(payload.Substring(p2 + 1, p3 - p2 - 1), "FLOOR PLAN");
		MapTitle = title.Length > 64 ? title.Substring(0, 64) : title;
		Snapshot = LocalMapSnapshot.Deserialize(payload.Substring(p3 + 1));
	}
}

/// <summary>Live blueprint stage, room labels, and "You Are Here" overlay for <see cref="LocalMapCircuitboard"/>.</summary>
internal sealed class LocalMapMainView {
	private TextMeshProUGUI _headerLabel;
	private RawImage _mapImage;
	private RectTransform _overlayContainer;
	private Image _youAreHerePing;
	private TextMeshProUGUI _emptyHint;

	/// <summary>Builds the blueprint stage, header, overlay container, and empty-state prompt.</summary>
	public void Build(RectTransform viewport, string mapTitle) {
		RectTransform surface = ScreenLayoutBuilder.CreateMaskedSurface(
			viewport, LocalMapRenderer.BlueprintBg, "BlueprintSurface", new RectOffset(24, 24, 18, 16), spacing: 8f);

		var (_, hdrLbl) = ScreenBuilder.CreateHeader(surface, mapTitle, muted: false);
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

		_emptyHint = UiPrimitives.CreateLabel(mapStage.transform, "NO FLOOR PLAN SCANNED", 16f, ScreenTheme.TextMuted, FontStyles.Bold);
		_emptyHint.alignment = TextAlignmentOptions.Center;
		_emptyHint.enableWordWrapping = true;
		_emptyHint.raycastTarget = false;
		UiPrimitives.StretchFull(_emptyHint.rectTransform, paddingX: 20f, paddingY: 20f);
	}

	/// <summary>Updates the uppercase floor plan header text.</summary>
	public void SetTitle(string mapTitle) {
		if (_headerLabel != null) _headerLabel.text = (mapTitle ?? "FLOOR PLAN").ToUpperInvariant();
	}

	/// <summary>Re-renders the blueprint texture, room labels, and "You Are Here" marker.</summary>
	public void Redraw(string mapTitle, LocalMapSnapshot snapshot, int rotationQuarterTurns, Texture2D tex) {
		if (_mapImage == null) return;
		SetTitle(mapTitle);
		UiPrimitives.ClearChildren(_overlayContainer);
		_youAreHerePing = null;

		List<LocalMapSnapshot.RoomEntry> visibleRooms = CollectVisibleRooms(snapshot);
		if (visibleRooms.Count == 0) {
			if (_emptyHint != null) _emptyHint.gameObject.SetActive(true);
			_mapImage.texture = null;
			_mapImage.color = Color.clear;
			return;
		}

		if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
		_mapImage.color = Color.white;
		LocalMapRenderer.RenderResult result = LocalMapRenderer.Render(tex, snapshot, visibleRooms, rotationQuarterTurns);
		_mapImage.texture = tex;

		foreach (var (name, normX, normY, labelColor) in result.RoomLabels) {
			LocalMapOverlay.CreateRoomLabel(_overlayContainer, name, normX, normY, labelColor);
		}
		_youAreHerePing = LocalMapOverlay.CreateYouAreHereMarker(_overlayContainer, result.ConsoleNormPos.x, result.ConsoleNormPos.y);
	}

	/// <summary>Animates the pulsing "You Are Here" ring marker.</summary>
	public void AnimatePing() => LocalMapOverlay.AnimatePing(_youAreHerePing);

	private static List<LocalMapSnapshot.RoomEntry> CollectVisibleRooms(LocalMapSnapshot snapshot) {
		List<LocalMapSnapshot.RoomEntry> visibleRooms = new();
		if (snapshot == null) return visibleRooms;
		foreach (LocalMapSnapshot.RoomEntry r in snapshot.Rooms) {
			if (!r.Hidden && r.Cells.Count > 0) visibleRooms.Add(r);
		}
		return visibleRooms;
	}
}
