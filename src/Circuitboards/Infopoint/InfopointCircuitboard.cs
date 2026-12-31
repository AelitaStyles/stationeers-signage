// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard kiosk that displays an accent-badged Info screen until touched,
/// triggered by a linked OccupancySensor, or opened via IC10 logic. Supports single-page
/// notices, multi-page topic menus, lightweight markdown formatting, and an auto-return bar.
/// </summary>
public sealed class InfopointCircuitboard : CircuitboardBase {
	/// <summary>
	/// Single topic page displayed by an Infopoint kiosk.
	/// </summary>
	public sealed class InfoPage {
		public string Title { get; set; } = "Information";
		public string Body { get; set; } = string.Empty;
	}

	/// <summary>Active kiosk display state for <see cref="InfopointCircuitboard"/>.</summary>
	internal enum LiveViewState {
		Idle,
		Menu,
		Page
	}

	internal const int MaxPages = 8;
	private const float ManualIdleReturnSeconds = 30f;
	private const float SensorClearGraceSeconds = 4f;
	private const float SensorPollInterval = 0.25f;

	private readonly List<InfoPage> _pages = new() {
		new InfoPage {
			Title = "Welcome",
			Body = "# Station Information\n- Edit this page in config mode.\n- Add more pages to create a topic menu."
		}
	};
	private readonly HashSet<long> _linkedSensorIds = new();

	public string Title { get; set; } = "INFORMATION";
	public int AccentColorIndex { get; set; } = TransitPalette.DefaultIndex;
	public IReadOnlyList<InfoPage> Pages => _pages;
	internal List<InfoPage> PageList => _pages;

	// Live view state (volatile so off-thread IC10 GetLogicValue reads stay coherent)
	private volatile LiveViewState _liveState = LiveViewState.Idle;
	private volatile int _activePageIndex;
	private float _lastInteractionTime;
	private float _sensorClearedAt = -1f;
	private float _nextSensorPollTime;
	private readonly HashSet<long> _currentlyTriggeredSensors = new();
	private bool _isWide;

	// Live IC10 overrides & off-thread sensor event queue (safe for background-thread IC10/sensor callbacks)
	private volatile bool _logicForceOpen;
	private volatile int _logicPageOverride; // 0 = none, 1..N = 1-based page index
	private volatile bool _logicStateDirty;
	private volatile bool _visualDirty;
	private volatile bool _broadcastDirty;
	private readonly ConcurrentQueue<(long SensorId, bool IsTriggered)> _pendingSensorEvents = new();

	private InfopointLiveScreen _liveScreen;
	private InfopointConfigScreen _configScreen;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected override float MainReferenceSize => 400f;

	private Color AccentColor => TransitPalette.GetColor(AccentColorIndex);
	private bool IsHeldOpenExternally => _currentlyTriggeredSensors.Count > 0 || _logicForceOpen || _logicPageOverride > 0;

	/// <summary>Guarantees the kiosk always retains at least one topic page.</summary>
	internal void EnsureAtLeastOnePage() {
		if (_pages.Count == 0) {
			_pages.Add(new InfoPage { Title = "Information", Body = string.Empty });
		}
	}

	/// <summary>Refreshes live kiosk visuals and broadcasts updated configuration to peers.</summary>
	internal void NotifyConfigMutated() {
		ApplyVisualState();
		BroadcastConfig();
	}

	/// <summary>Removes the topic page at <paramref name="index"/>, clamping the active page index.</summary>
	internal void DeletePageAt(int index) {
		_pages.RemoveAt(index);
		_activePageIndex = Mathf.Clamp(_activePageIndex, 0, _pages.Count - 1);
		NotifyConfigMutated();
	}

	/// <summary>Returns <c>true</c> when the occupancy sensor with <paramref name="sensorId"/> is linked to this kiosk.</summary>
	internal bool IsSensorLinked(long sensorId) => _linkedSensorIds.Contains(sensorId);

	/// <summary>Links or unlinks an occupancy sensor and immediately updates kiosk visibility if triggered.</summary>
	internal void SetSensorLinked(OccupancySensor sensor, bool isOn) {
		if (sensor == null) return;
		long id = sensor.ReferenceId;
		if (isOn) {
			_linkedSensorIds.Add(id);
			if (sensor.IsTriggered) {
				_currentlyTriggeredSensors.Add(id);
				_sensorClearedAt = -1f;
				OpenDefaultView();
			}
		} else {
			_linkedSensorIds.Remove(id);
			_currentlyTriggeredSensors.Remove(id);
		}
		BroadcastConfig();
	}

	/// <summary>Finds all <see cref="OccupancySensor"/> devices connected to this console's data network.</summary>
	internal List<OccupancySensor> FindNetworkSensors() =>
		InfopointSensorLookup.Find(HostConsole);

	// --- Screens ---

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		bool wide = ScreenViewportScaler.ClassifyAspect(virtualSize) == ScreenAspectLayout.Wide;
		if (wide != _isWide) {
			_isWide = wide;
			ApplyVisualState();
		}
	}

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		_liveScreen = new InfopointLiveScreen(HandleManualOpen, HandleManualClose, HandlePageBack, HandleSelectTopic);
		_liveScreen.Build(viewport, Title, AccentColor);
		ApplyVisualState();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new InfopointConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		_configScreen?.RebuildPageList();
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			_configScreen?.ShowMainPage();
		}
	}

	// --- Interaction, Presence & Animation ---

	/// <inheritdoc />
	public override void OnLinkedSensorTriggered(OccupancySensor sensor, bool isTriggered) {
		if (ReferenceEquals(sensor, null)) return;
		_pendingSensorEvents.Enqueue((sensor.ReferenceId, isTriggered));
	}

	private void Update() {
		float now = Time.unscaledTime;
		ProcessPendingMainThreadWork(now);

		if (_linkedSensorIds.Count > 0 && now >= _nextSensorPollTime) {
			_nextSensorPollTime = now + SensorPollInterval;
			PollLinkedSensors(now);
		}

		bool visible = IsScreenVisibleToPlayer();
		if (_liveState == LiveViewState.Idle) {
			if (visible) _liveScreen?.AnimateIdle(now, AccentColor);
			return;
		}

		UpdateOpenTimeout(now, visible);
	}

	private void ProcessPendingMainThreadWork(float now) {
		DrainPendingSensorEvents(now);
		if (_logicStateDirty) {
			_logicStateDirty = false;
			ApplyLogicStateToLiveView();
			_visualDirty = true;
		}
		if (_broadcastDirty) {
			_broadcastDirty = false;
			BroadcastConfig();
		}
		if (_visualDirty) {
			_visualDirty = false;
			ApplyVisualState();
		}
	}

	private void DrainPendingSensorEvents(float now) {
		while (_pendingSensorEvents.TryDequeue(out var ev)) {
			if (!_linkedSensorIds.Contains(ev.SensorId)) continue;
			HandleSensorEvent(ev.SensorId, ev.IsTriggered, now);
		}
	}

	private void HandleSensorEvent(long sensorId, bool isTriggered, float now) {
		if (isTriggered) {
			_currentlyTriggeredSensors.Add(sensorId);
			_sensorClearedAt = -1f;
			if (_liveState == LiveViewState.Idle) {
				EnsureAtLeastOnePage();
				_liveState = _pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
				_activePageIndex = 0;
				_visualDirty = true;
			}
			return;
		}

		_currentlyTriggeredSensors.Remove(sensorId);
		if (_currentlyTriggeredSensors.Count == 0 && _liveState != LiveViewState.Idle) {
			_sensorClearedAt = now;
		}
	}

	private void UpdateOpenTimeout(float now, bool visible) {
		if (IsHeldOpenExternally) {
			if (visible) _liveScreen?.SetTimeoutProgress(1f);
			return;
		}

		float remaining = _sensorClearedAt > 0f
			? 1f - (now - _sensorClearedAt) / SensorClearGraceSeconds
			: 1f - (now - _lastInteractionTime) / ManualIdleReturnSeconds;

		if (remaining <= 0f) {
			_liveState = LiveViewState.Idle;
			_sensorClearedAt = -1f;
			ApplyVisualState();
			return;
		}
		if (visible) _liveScreen?.SetTimeoutProgress(remaining);
	}

	// OccupancySensor.SetMotherboards only runs on the host/server, so clients poll synced
	// IsTriggered state directly to stay in lockstep in multiplayer.
	private void PollLinkedSensors(float now) {
		bool hadTriggered = _currentlyTriggeredSensors.Count > 0;
		_currentlyTriggeredSensors.Clear();

		List<OccupancySensor> sensors = FindNetworkSensors();
		for (int i = 0; i < sensors.Count; i++) {
			OccupancySensor sensor = sensors[i];
			if (_linkedSensorIds.Contains(sensor.ReferenceId) && sensor.IsTriggered) {
				_currentlyTriggeredSensors.Add(sensor.ReferenceId);
			}
		}

		if (_currentlyTriggeredSensors.Count > 0) {
			_sensorClearedAt = -1f;
			if (_liveState == LiveViewState.Idle) {
				OpenDefaultView();
			}
		} else if (hadTriggered && _liveState != LiveViewState.Idle) {
			_sensorClearedAt = now;
		}
	}

	private void OpenDefaultView() {
		EnsureAtLeastOnePage();
		_liveState = _pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
		_activePageIndex = 0;
		ApplyVisualState();
	}

	private void HandleManualOpen() {
		_lastInteractionTime = Time.unscaledTime;
		_sensorClearedAt = -1f;
		OpenDefaultView();
	}

	private void HandleSelectTopic(int pageIndex) {
		EnsureAtLeastOnePage();
		_activePageIndex = Mathf.Clamp(pageIndex, 0, _pages.Count - 1);
		_liveState = LiveViewState.Page;
		_lastInteractionTime = Time.unscaledTime;
		_sensorClearedAt = -1f;
		ApplyVisualState();
	}

	private void HandlePageBack() {
		_lastInteractionTime = Time.unscaledTime;
		_sensorClearedAt = -1f;
		_liveState = _pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Idle;
		ApplyVisualState();
	}

	private void HandleManualClose() {
		_liveState = LiveViewState.Idle;
		_sensorClearedAt = -1f;
		ApplyVisualState();
	}

	private void ApplyVisualState() {
		if (!ScreensBuilt || _liveScreen == null) return;
		EnsureAtLeastOnePage();
		if (_liveState == LiveViewState.Menu && _pages.Count <= 1) {
			_liveState = LiveViewState.Page;
		}
		_activePageIndex = Mathf.Clamp(_activePageIndex, 0, _pages.Count - 1);
		_liveScreen.ApplyVisualState(_liveState, _isWide, Title, AccentColor, _pages, _activePageIndex);
	}

	// --- IC10 direct Console logic ---

	/// <inheritdoc />
	public override bool CanReadLogic(LogicType logicType) =>
		logicType is LogicType.Setting or LogicType.Open or LogicType.Mode;

	/// <inheritdoc />
	public override bool CanWriteLogic(LogicType logicType) =>
		logicType is LogicType.Open or LogicType.Activate or LogicType.Mode;

	/// <inheritdoc />
	public override double GetLogicValue(LogicType logicType) {
		if (logicType is LogicType.Setting or LogicType.Open) {
			if (_logicForceOpen || _logicPageOverride > 0) return 1.0;
			return _liveState != LiveViewState.Idle ? 1.0 : 0.0;
		}
		if (logicType == LogicType.Mode) {
			int pageOverride = _logicPageOverride;
			if (pageOverride > 0) return pageOverride;
			return _liveState == LiveViewState.Page ? _activePageIndex + 1 : 0.0;
		}
		return 0.0;
	}

	/// <inheritdoc />
	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = ClampLogicToInt(value);

		switch (logicType) {
			case LogicType.Open:
			case LogicType.Activate: {
				bool wantOpen = iv > 0;
				if (_logicForceOpen != wantOpen) {
					_logicForceOpen = wantOpen;
					_logicStateDirty = true;
					_broadcastDirty = true;
				}
				return true;
			}
			case LogicType.Mode: {
				int nextPage = iv <= 0 ? 0 : Mathf.Clamp(iv, 1, MaxPages);
				if (_logicPageOverride != nextPage) {
					_logicPageOverride = nextPage;
					_logicStateDirty = true;
					_broadcastDirty = true;
				}
				return true;
			}
			default:
				return false;
		}
	}

	private void ApplyLogicStateToLiveView() {
		EnsureAtLeastOnePage();
		int pageOverride = _logicPageOverride;
		if (pageOverride > 0) {
			int clamped = Mathf.Clamp(pageOverride, 1, _pages.Count);
			_logicPageOverride = clamped;
			_activePageIndex = clamped - 1;
			_liveState = LiveViewState.Page;
		} else if (_logicForceOpen) {
			if (_liveState == LiveViewState.Idle) {
				_liveState = _pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
				_activePageIndex = 0;
			}
		} else if (!IsHeldOpenExternally && _liveState != LiveViewState.Idle) {
			_liveState = LiveViewState.Idle;
		}
	}

	// --- Save / Sync ---

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		ApplyVisualState();
		_configScreen?.RefreshAfterExternalUpdate(IsNormalMode);
	}

	/// <inheritdoc />
	public override string SerializePayload() {
		EnsureAtLeastOnePage();
		return InfopointPayloadCodec.Serialize(this, _linkedSensorIds, _logicForceOpen, _logicPageOverride);
	}

	/// <inheritdoc />
	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		bool savedForceOpen = _logicForceOpen;
		int savedPageOverride = _logicPageOverride;
		DeserializePayload(payload);
		_logicForceOpen = savedForceOpen;
		_logicPageOverride = savedPageOverride;
		ApplyLogicStateToLiveView();
	}

	/// <inheritdoc />
	public override void DeserializePayload(string payload) {
		if (!InfopointPayloadCodec.TryDeserialize(payload, this, _linkedSensorIds, out bool forceOpen, out int pageOverride)) {
			return;
		}
		_logicForceOpen = forceOpen;
		_logicPageOverride = pageOverride;
		ApplyLogicStateToLiveView();
	}
}

/// <summary>Serialises and deserialises <see cref="InfopointCircuitboard"/> payloads.</summary>
internal static class InfopointPayloadCodec {
	private const int MaxLinkedSensors = 64;
	private const int MaxTitleLength = 128;
	private const int MaxBodyLength = 4096;

	/// <summary>Encodes an Infopoint board's pages, linked sensors, and logic overrides into an <c>INFO1</c> payload string.</summary>
	internal static string Serialize(InfopointCircuitboard board, HashSet<long> sensorIds, bool forceOpen, int pageOverride) {
		string sensors = string.Join(",", sensorIds);
		StringBuilder pagesSb = new();
		for (int i = 0; i < board.PageList.Count; i++) {
			if (i > 0) pagesSb.Append(';');
			pagesSb.Append(PayloadEncoding.Encode(board.PageList[i].Title ?? string.Empty))
				.Append(':')
				.Append(PayloadEncoding.Encode(board.PageList[i].Body ?? string.Empty));
		}
		return $"INFO1|{board.AccentColorIndex}|{PayloadEncoding.Encode(board.Title)}|{sensors}|{pagesSb}|{(forceOpen ? 1 : 0)}|{pageOverride}";
	}

	/// <summary>Decodes an <c>INFO1</c> payload string into <paramref name="board"/> and its linked sensor set.</summary>
	internal static bool TryDeserialize(
		string payload,
		InfopointCircuitboard board,
		HashSet<long> sensorIds,
		out bool forceOpen,
		out int pageOverride
	) {
		forceOpen = false;
		pageOverride = 0;
		if (string.IsNullOrEmpty(payload)) return false;
		string[] parts = payload.Split('|');
		if (parts.Length < 7 || parts[0] != "INFO1") return false;

		if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int accent)) {
			board.AccentColorIndex = TransitPalette.IsValid(accent) ? accent : TransitPalette.DefaultIndex;
		}
		board.Title = Clamp(PayloadEncoding.Decode(parts[2], "INFORMATION"), MaxTitleLength);
		ParseSensors(parts[3], sensorIds);
		ParsePages(parts[4], board);

		forceOpen = parts[5] == "1";
		if (int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lo)) {
			pageOverride = lo <= 0 ? 0 : Mathf.Clamp(lo, 1, board.PageList.Count);
		}
		return true;
	}

	private static void ParsePages(string raw, InfopointCircuitboard board) {
		board.PageList.Clear();
		if (!string.IsNullOrEmpty(raw)) {
			foreach (string tok in raw.Split(';')) {
				if (board.PageList.Count >= InfopointCircuitboard.MaxPages) break;
				int sep = tok.IndexOf(':');
				if (sep < 0) continue;
				board.PageList.Add(new InfopointCircuitboard.InfoPage {
					Title = Clamp(PayloadEncoding.Decode(tok.Substring(0, sep), "Information"), MaxTitleLength),
					Body = Clamp(PayloadEncoding.Decode(tok.Substring(sep + 1)), MaxBodyLength)
				});
			}
		}
		board.EnsureAtLeastOnePage();
	}

	private static string Clamp(string value, int maxLen) =>
		!string.IsNullOrEmpty(value) && value.Length > maxLen ? value.Substring(0, maxLen) : (value ?? string.Empty);

	private static void ParseSensors(string raw, HashSet<long> sensorIds) {
		sensorIds.Clear();
		if (string.IsNullOrEmpty(raw)) return;
		foreach (string tok in raw.Split(',')) {
			if (sensorIds.Count >= MaxLinkedSensors) break;
			if (long.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)) sensorIds.Add(id);
		}
	}
}
