// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Sensor event handling, timeout animation, IC10 logic hooks, and payload persistence for
/// <see cref="InfopointCircuitboard"/>.
/// </summary>
public sealed partial class InfopointCircuitboard {
	// --- Interaction, Presence & Animation ---

	public override void OnLinkedSensorTriggered(OccupancySensor sensor, bool isTriggered) {
		if (ReferenceEquals(sensor, null)) return;
		_pendingSensorEvents.Enqueue((sensor.ReferenceId, isTriggered));
	}

	private void DrainPendingSensorEvents(float now) {
		while (_pendingSensorEvents.TryDequeue(out var ev)) {
			if (!LinkedSensorIds.Contains(ev.SensorId)) continue;
			if (ev.IsTriggered) {
				_currentlyTriggeredSensors.Add(ev.SensorId);
				_sensorClearedAt = -1f;
				if (_liveState == LiveViewState.Idle) {
					EnsureAtLeastOnePage();
					_liveState = Pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
					_activePageIndex = 0;
					_visualDirty = true;
				}
			} else {
				_currentlyTriggeredSensors.Remove(ev.SensorId);
				if (_currentlyTriggeredSensors.Count == 0 && _liveState != LiveViewState.Idle) {
					_sensorClearedAt = now;
				}
			}
		}
	}

	private void OpenDefaultView() {
		EnsureAtLeastOnePage();
		_liveState = Pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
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
		_activePageIndex = Mathf.Clamp(pageIndex, 0, Pages.Count - 1);
		_liveState = LiveViewState.Page;
		_lastInteractionTime = Time.unscaledTime;
		_sensorClearedAt = -1f;
		ApplyVisualState();
	}

	private void HandlePageBack() {
		_lastInteractionTime = Time.unscaledTime;
		_sensorClearedAt = -1f;
		if (Pages.Count > 1) {
			_liveState = LiveViewState.Menu;
		} else {
			_liveState = LiveViewState.Idle;
		}
		ApplyVisualState();
	}

	private void HandleManualClose() {
		_liveState = LiveViewState.Idle;
		_sensorClearedAt = -1f;
		ApplyVisualState();
	}

	private bool IsHeldOpenExternally => _currentlyTriggeredSensors.Count > 0 || _logicForceOpen || _logicPageOverride > 0;

	private void Update() {
		float now = Time.unscaledTime;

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

		if (LinkedSensorIds.Count > 0 && now >= _nextSensorPollTime) {
			_nextSensorPollTime = now + SensorPollInterval;
			PollLinkedSensors(now);
		}

		bool visible = IsScreenVisibleToPlayer();

		if (_liveState == LiveViewState.Idle) {
			if (!visible) return;
			_idleView?.SetAccentColor(AccentColor);
			_idleView?.AnimatePingRings(periodSeconds: 2.8f);

			if (_badgeCircle != null) {
				float breathe = 1f + 0.025f * Mathf.Sin(now * 2.2f);
				_badgeCircle.rectTransform.localScale = new Vector3(breathe, breathe, 1f);
			}
			if (_idleView?.HintLabel != null) {
				float pulse = 0.5f + 0.5f * Mathf.Sin(now * 2.4f);
				Color c = ScreenTheme.TextMuted;
				c.a = Mathf.Lerp(0.45f, 0.92f, pulse);
				_idleView.HintLabel.color = c;
			}
			return;
		}

		if (IsHeldOpenExternally) {
			if (visible) SetTimeoutProgress(1f);
			return;
		}

		if (_sensorClearedAt > 0f) {
			float remaining = 1f - (now - _sensorClearedAt) / SensorClearGraceSeconds;
			if (remaining <= 0f) {
				_liveState = LiveViewState.Idle;
				_sensorClearedAt = -1f;
				ApplyVisualState();
				return;
			}
			if (visible) SetTimeoutProgress(Mathf.Clamp01(remaining));
			return;
		}

		float manualRemaining = 1f - (now - _lastInteractionTime) / ManualIdleReturnSeconds;
		if (manualRemaining <= 0f) {
			_liveState = LiveViewState.Idle;
			ApplyVisualState();
			return;
		}
		if (visible) SetTimeoutProgress(Mathf.Clamp01(manualRemaining));
	}

	private void SetTimeoutProgress(float fraction) {
		float clamped = Mathf.Clamp01(fraction);
		if (_menuTimeoutFill != null) {
			_menuTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		}
		if (_pageTimeoutFill != null) {
			_pageTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		}
		if (_splitTimeoutFill != null) {
			_splitTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		}
	}

	// OccupancySensor.SetMotherboards only runs on the host/server, so clients poll synced
	// IsTriggered state directly to stay in lockstep in multiplayer.
	private void PollLinkedSensors(float now) {
		bool hadTriggered = _currentlyTriggeredSensors.Count > 0;
		_currentlyTriggeredSensors.Clear();

		List<OccupancySensor> sensors = FindNetworkSensors();
		for (int i = 0; i < sensors.Count; i++) {
			OccupancySensor sensor = sensors[i];
			if (LinkedSensorIds.Contains(sensor.ReferenceId) && sensor.IsTriggered) {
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

	private void ApplyVisualState() {
		if (!ScreensBuilt) return;
		EnsureAtLeastOnePage();

		Color accent = AccentColor;
		string kioskTitle = (Title ?? "INFORMATION").ToUpperInvariant();

		if (_liveState == LiveViewState.Menu && Pages.Count <= 1) {
			_liveState = LiveViewState.Page;
		}

		bool showSplit = _isWide && _liveState != LiveViewState.Idle && Pages.Count > 1;
		if (_idleView?.Root != null) _idleView.Root.SetActive(_liveState == LiveViewState.Idle);
		if (_menuView != null) _menuView.SetActive(!showSplit && _liveState == LiveViewState.Menu);
		if (_pageView != null) _pageView.SetActive(!showSplit && _liveState == LiveViewState.Page);
		if (_splitView != null) _splitView.SetActive(showSplit);

		_idleView?.ApplyLayout(_isWide);
		_idleView?.SetAccentColor(accent);
		_idleView?.SetTitle(kioskTitle);

		if (_badgeCircle != null) _badgeCircle.color = accent;
		if (_infoIcon != null) _infoIcon.color = ScreenTheme.GetContrastTextColor(accent);

		if (_menuHeaderTitle != null) _menuHeaderTitle.text = kioskTitle;
		if (_menuAccentDivider != null) _menuAccentDivider.color = accent;
		if (_menuTimeoutFillImage != null) _menuTimeoutFillImage.color = accent;

		if (_pageAccentDivider != null) _pageAccentDivider.color = accent;
		if (_pageTimeoutFillImage != null) _pageTimeoutFillImage.color = accent;

		if (_splitHeaderTitle != null) _splitHeaderTitle.text = kioskTitle;
		if (_splitAccentDivider != null) _splitAccentDivider.color = accent;
		if (_splitTimeoutFillImage != null) _splitTimeoutFillImage.color = accent;

		if (showSplit) {
			_activePageIndex = Mathf.Clamp(_activePageIndex, 0, Pages.Count - 1);
			InfoPage activePage = Pages[_activePageIndex];
			string pageHdr = !string.IsNullOrWhiteSpace(activePage.Title) ? activePage.Title.ToUpperInvariant() : $"PAGE {_activePageIndex + 1}";
			if (_splitPageTitle != null) _splitPageTitle.text = pageHdr;
			if (_splitBodyLabel != null) _splitBodyLabel.text = UiTextFormatter.FormatMarkdown(activePage.Body);
			if (_splitPageScroll != null) _splitPageScroll.verticalNormalizedPosition = 1f;
			RebuildSplitMenuList();
		} else if (_liveState == LiveViewState.Menu) {
			RebuildLiveMenuList();
		} else if (_liveState == LiveViewState.Page) {
			_activePageIndex = Mathf.Clamp(_activePageIndex, 0, Pages.Count - 1);
			InfoPage activePage = Pages[_activePageIndex];
			string pageHdr = Pages.Count > 1 && !string.IsNullOrWhiteSpace(activePage.Title)
				? activePage.Title.ToUpperInvariant()
				: kioskTitle;
			if (_pageHeaderTitle != null) _pageHeaderTitle.text = pageHdr;
			if (_bodyLabel != null) _bodyLabel.text = UiTextFormatter.FormatMarkdown(activePage.Body);
			if (_pageScroll != null) _pageScroll.verticalNormalizedPosition = 1f;
		}
	}

	private void RebuildLiveMenuList() {
		if (_menuListContent == null) return;
		UiPrimitives.ClearChildren(_menuListContent);

		for (int i = 0; i < Pages.Count; i++) {
			int idx = i;
			string label = string.IsNullOrWhiteSpace(Pages[i].Title) ? $"Page {i + 1}" : Pages[i].Title;
			ScreenListBuilder.CreateItem(_menuListContent, label, () => HandleSelectTopic(idx), selected: false, height: 36f);
		}
	}

	private void RebuildSplitMenuList() {
		if (_splitMenuListContent == null) return;
		UiPrimitives.ClearChildren(_splitMenuListContent);

		for (int i = 0; i < Pages.Count; i++) {
			int idx = i;
			string label = string.IsNullOrWhiteSpace(Pages[i].Title) ? $"Page {i + 1}" : Pages[i].Title;
			ScreenListBuilder.CreateItem(_splitMenuListContent, label, () => HandleSelectTopic(idx), selected: i == _activePageIndex, height: 34f);
		}
	}

	// --- IC10 direct Console logic ---

	public override bool CanLogicRead(LogicType logicType) =>
		logicType is LogicType.Setting or LogicType.Open or LogicType.Mode;

	public override bool CanLogicWrite(LogicType logicType) =>
		logicType is LogicType.Open or LogicType.Activate or LogicType.Mode;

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
			int clamped = Mathf.Clamp(pageOverride, 1, Pages.Count);
			_logicPageOverride = clamped;
			_activePageIndex = clamped - 1;
			_liveState = LiveViewState.Page;
		} else if (_logicForceOpen) {
			if (_liveState == LiveViewState.Idle) {
				_liveState = Pages.Count > 1 ? LiveViewState.Menu : LiveViewState.Page;
				_activePageIndex = 0;
			}
		} else if (!IsHeldOpenExternally && _liveState != LiveViewState.Idle) {
			_liveState = LiveViewState.Idle;
		}
	}

	// --- Save / Sync ---

	public override void RefreshAfterExternalUpdate() {
		ScreenInputBuilder.SetPromptValue(_titlePromptButton, Title);
		ScreenInputBuilder.SetColorSwatchSelected(_accentSwatches, AccentColorIndex);
		ApplyVisualState();
		if (!IsNormalMode) {
			RebuildConfigPageList();
			if (_configEditPage != null && _configEditPage.activeSelf) {
				RebuildEditPageForm();
			}
			RebuildSensorList();
		}
	}

	public override string SerializePayload() {
		EnsureAtLeastOnePage();
		string sensors = string.Join(",", LinkedSensorIds);
		StringBuilder pagesSb = new();
		for (int i = 0; i < Pages.Count; i++) {
			if (i > 0) pagesSb.Append(';');
			pagesSb.Append(PayloadEncoding.Encode(Pages[i].Title ?? string.Empty))
				.Append(':')
				.Append(PayloadEncoding.Encode(Pages[i].Body ?? string.Empty));
		}
		return $"INFO1|{AccentColorIndex}|{PayloadEncoding.Encode(Title)}|{sensors}|{pagesSb}|{(_logicForceOpen ? 1 : 0)}|{_logicPageOverride}";
	}

	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		bool savedForceOpen = _logicForceOpen;
		int savedPageOverride = _logicPageOverride;
		DeserializePayload(payload);
		_logicForceOpen = savedForceOpen;
		_logicPageOverride = savedPageOverride;
		ApplyLogicStateToLiveView();
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 7 || parts[0] != "INFO1") return;

		if (int.TryParse(parts[1], out int accent)) AccentColorIndex = TransitPalette.IsValid(accent) ? accent : TransitPalette.DefaultIndex;
		Title = PayloadEncoding.Decode(parts[2], "INFORMATION");
		ParseSensors(parts[3]);

		Pages.Clear();
		if (!string.IsNullOrEmpty(parts[4])) {
			foreach (string tok in parts[4].Split(';')) {
				if (Pages.Count >= MaxPages) break;
				int sep = tok.IndexOf(':');
				if (sep < 0) continue;
				Pages.Add(new InfoPage {
					Title = PayloadEncoding.Decode(tok.Substring(0, sep), "Information"),
					Body = PayloadEncoding.Decode(tok.Substring(sep + 1))
				});
			}
		}
		EnsureAtLeastOnePage();

		_logicForceOpen = parts[5] == "1";
		if (int.TryParse(parts[6], out int lo)) {
			_logicPageOverride = lo <= 0 ? 0 : Mathf.Clamp(lo, 1, Pages.Count);
		}
		ApplyLogicStateToLiveView();
	}

	private void ParseSensors(string raw) {
		LinkedSensorIds.Clear();
		if (string.IsNullOrEmpty(raw)) return;
		foreach (string tok in raw.Split(',')) {
			if (long.TryParse(tok, out long id)) {
				LinkedSensorIds.Add(id);
			}
		}
	}
}
