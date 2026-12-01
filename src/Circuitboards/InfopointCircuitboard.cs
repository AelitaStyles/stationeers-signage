// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Signage.Icons;
using Signage.Signs;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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
		public string Title = "Information";
		public string Body = string.Empty;
	}

	private enum LiveViewState {
		Idle,
		Menu,
		Page
	}

	private enum ConfigPageState {
		Main,
		EditPage,
		Settings
	}

	private const int MaxPages = 8;
	private const float ManualIdleReturnSeconds = 30f;
	private const float SensorClearGraceSeconds = 4f;
	private const float SensorPollInterval = 0.25f;

	private static readonly Color KioskSurfaceColor = ScreenTheme.LcdBlack;

	public string Title = "INFORMATION";
	public int AccentColorIndex = TransitPalette.DefaultIndex;
	public readonly List<InfoPage> Pages = new() {
		new InfoPage {
			Title = "Welcome",
			Body = "# Station Information\n- Edit this page in config mode.\n- Add more pages to create a topic menu."
		}
	};
	public readonly HashSet<long> LinkedSensorIds = new();

	// Live view state
	private LiveViewState _liveState = LiveViewState.Idle;
	private int _activePageIndex;
	private float _lastInteractionTime;
	private float _sensorClearedAt = -1f;
	private float _nextSensorPollTime;
	private readonly HashSet<long> _currentlyTriggeredSensors = new();

	// Live IC10 overrides & off-thread sensor event queue (safe for background-thread IC10/sensor callbacks)
	private volatile bool _logicForceOpen;
	private volatile int _logicPageOverride; // 0 = none, 1..N = 1-based page index
	private volatile bool _logicStateDirty;
	private volatile bool _visualDirty;
	private volatile bool _broadcastDirty;
	private readonly ConcurrentQueue<(long SensorId, bool IsTriggered)> _pendingSensorEvents = new();

	// Live screen widgets
	private GameObject _idleView;
	private Image _pingRingA;
	private Image _pingRingB;
	private Image _badgeCircle;
	private RawImage _infoIcon;
	private TextMeshProUGUI _idleTitle;
	private TextMeshProUGUI _touchHint;

	private GameObject _menuView;
	private TextMeshProUGUI _menuHeaderTitle;
	private Image _menuAccentDivider;
	private RectTransform _menuListContent;
	private RectTransform _menuTimeoutFill;
	private Image _menuTimeoutFillImage;

	private GameObject _pageView;
	private TextMeshProUGUI _pageHeaderTitle;
	private Image _pageAccentDivider;
	private ScrollRect _pageScroll;
	private TextMeshProUGUI _bodyLabel;
	private RectTransform _pageTimeoutFill;
	private Image _pageTimeoutFillImage;

	// Config screen pages & widgets
	private GameObject _configMainPage;
	private GameObject _configEditPage;
	private GameObject _configSettingsPage;
	private int _editingPageIndex;

	private Button _titlePromptButton;
	private RectTransform _pageListContent;
	private Button _addPageButton;

	private GameObject _editFormContainer;
	private Button _deletePageButton;

	private List<Image> _accentSwatches;
	private RectTransform _sensorListContent;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected override float MainReferenceSize => 400f;

	private Color AccentColor => TransitPalette.GetColor(AccentColorIndex);

	private void EnsureAtLeastOnePage() {
		if (Pages.Count == 0) {
			Pages.Add(new InfoPage { Title = "Information", Body = string.Empty });
		}
	}

	// --- Live Screen ---

	protected override void BuildMainScreen(RectTransform viewport) {
		var (stage, _) = ScreenBuilder.CreateRoundedSurface(viewport, KioskSurfaceColor, "InfoStage");

		BuildIdleView(stage);
		BuildMenuView(stage);
		BuildPageView(stage);

		ApplyVisualState();
	}

	private void BuildIdleView(RectTransform stage) {
		_idleView = UiPrimitives.CreateChild(stage, "IdleView", typeof(RectTransform), typeof(Image), typeof(Button));
		UiPrimitives.StretchFull(_idleView.GetComponent<RectTransform>());
		Image clickOverlay = _idleView.GetComponent<Image>();
		clickOverlay.color = Color.clear;

		Button tapBtn = _idleView.GetComponent<Button>();
		tapBtn.navigation = UiPrimitives.NoNavigation;
		tapBtn.targetGraphic = clickOverlay;
		tapBtn.transition = Selectable.Transition.None;
		tapBtn.onClick.AddListener(HandleManualOpen);
		ScreenAudio.Attach(_idleView, playClick: true, playHover: false);

		VerticalLayoutGroup layout = _idleView.AddComponent<VerticalLayoutGroup>();
		layout.padding = new RectOffset(28, 28, 30, 22);
		layout.spacing = 12f;
		layout.childAlignment = TextAnchor.MiddleCenter;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = true;
		layout.childForceExpandHeight = false;

		// Separate layout slot from AspectRatioFitter so FitInParent never fights VerticalLayoutGroup.
		GameObject badgeSlot = UiPrimitives.CreateChild(_idleView.transform, "BadgeSlot", typeof(RectTransform), typeof(LayoutElement));
		LayoutElement slotLe = badgeSlot.GetComponent<LayoutElement>();
		slotLe.flexibleWidth = 1f;
		slotLe.flexibleHeight = 1f;
		slotLe.minHeight = 104f;

		GameObject badgeStage = UiPrimitives.CreateChild(badgeSlot.transform, "BadgeStage", typeof(RectTransform));
		UiPrimitives.StretchFull(badgeStage.GetComponent<RectTransform>());
		AspectRatioFitter stageArf = badgeStage.AddComponent<AspectRatioFitter>();
		stageArf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
		stageArf.aspectRatio = 1f;

		_pingRingA = CreatePingRing(badgeStage.transform, "PingRingA");
		_pingRingB = CreatePingRing(badgeStage.transform, "PingRingB");

		GameObject circleGo = UiPrimitives.CreateChild(badgeStage.transform, "AccentCircle", typeof(RectTransform), typeof(Image));
		RectTransform circleRt = circleGo.GetComponent<RectTransform>();
		circleRt.anchorMin = new Vector2(0.14f, 0.14f);
		circleRt.anchorMax = new Vector2(0.86f, 0.86f);
		circleRt.offsetMin = Vector2.zero;
		circleRt.offsetMax = Vector2.zero;
		_badgeCircle = circleGo.GetComponent<Image>();
		_badgeCircle.sprite = ScreenAssets.CircleFill;
		_badgeCircle.color = AccentColor;
		_badgeCircle.preserveAspect = true;
		_badgeCircle.raycastTarget = false;

		GameObject iconGo = UiPrimitives.CreateChild(circleGo.transform, "InfoIcon", typeof(RectTransform), typeof(RawImage));
		RectTransform iconRt = iconGo.GetComponent<RectTransform>();
		iconRt.anchorMin = new Vector2(0.18f, 0.18f);
		iconRt.anchorMax = new Vector2(0.82f, 0.82f);
		iconRt.offsetMin = Vector2.zero;
		iconRt.offsetMax = Vector2.zero;
		_infoIcon = iconGo.GetComponent<RawImage>();
		_infoIcon.texture = IconRegistry.GetIconTexture(SignIconId.Info);
		_infoIcon.color = ScreenTheme.GetContrastTextColor(AccentColor);
		_infoIcon.raycastTarget = false;

		_idleTitle = UiPrimitives.CreateLabel(_idleView.transform, Title.ToUpperInvariant(), 24f, ScreenTheme.TextPrimary, FontStyles.Bold);
		_idleTitle.alignment = TextAlignmentOptions.Center;
		_idleTitle.enableWordWrapping = false;
		_idleTitle.overflowMode = TextOverflowModes.Ellipsis;
		_idleTitle.raycastTarget = false;
		UiPrimitives.SetFixedHeight(_idleTitle.gameObject.AddComponent<LayoutElement>(), 30f, flexibleWidth: 1f);

		_touchHint = UiPrimitives.CreateLabel(_idleView.transform, "TOUCH TO ACCESS", 13f, ScreenTheme.TextMuted, FontStyles.Bold);
		_touchHint.alignment = TextAlignmentOptions.Center;
		_touchHint.characterSpacing = 1.8f;
		_touchHint.raycastTarget = false;
		UiPrimitives.SetFixedHeight(_touchHint.gameObject.AddComponent<LayoutElement>(), 22f, flexibleWidth: 1f);
	}

	private Image CreatePingRing(Transform parent, string name) {
		GameObject ringGo = UiPrimitives.CreateChild(parent, name, typeof(RectTransform), typeof(Image));
		RectTransform rt = ringGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(0.14f, 0.14f);
		rt.anchorMax = new Vector2(0.86f, 0.86f);
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
		Image img = ringGo.GetComponent<Image>();
		img.sprite = ScreenAssets.CircleRing;
		img.preserveAspect = true;
		img.color = Color.clear;
		img.raycastTarget = false;
		return img;
	}

	private void BuildMenuView(RectTransform stage) {
		_menuView = CircuitboardUi.CreateVerticalView(stage, "MenuView", new RectOffset(18, 18, 16, 12), spacing: 8f);

		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(_menuView.transform, Title);
		_menuHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "CLOSE", HandleManualClose, height: 28f, width: 78f, ScreenVariant.Neutral);

		_menuAccentDivider = CreateAccentDivider(_menuView.transform);

		var (_, listContent, _, _) = ScreenListBuilder.Create(
			_menuView.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		_menuListContent = listContent;

		(_menuTimeoutFill, _menuTimeoutFillImage) = CreateTimeoutBar(_menuView.transform);
	}

	private void BuildPageView(RectTransform stage) {
		_pageView = CircuitboardUi.CreateVerticalView(stage, "PageView", new RectOffset(18, 18, 16, 12), spacing: 8f);

		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(_pageView.transform, Title);
		_pageHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "BACK", HandlePageBack, height: 28f, width: 78f, ScreenVariant.Neutral);

		_pageAccentDivider = CreateAccentDivider(_pageView.transform);

		var (scroll, bodyScrollContent, _, _) = ScreenListBuilder.Create(
			_pageView.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		_pageScroll = scroll;
		_bodyLabel = UiPrimitives.CreateLabel(bodyScrollContent, string.Empty, 17f, ScreenTheme.TextPrimary, FontStyles.Normal);
		_bodyLabel.alignment = TextAlignmentOptions.TopLeft;
		_bodyLabel.enableWordWrapping = true;
		_bodyLabel.richText = true;
		_bodyLabel.raycastTarget = false;

		(_pageTimeoutFill, _pageTimeoutFillImage) = CreateTimeoutBar(_pageView.transform);
	}

	private Image CreateAccentDivider(Transform parent) {
		GameObject divider = UiPrimitives.CreateChild(parent, "AccentDivider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image img = divider.GetComponent<Image>();
		img.color = AccentColor;
		img.raycastTarget = false;
		UiPrimitives.SetFixedHeight(divider.GetComponent<LayoutElement>(), 3f, flexibleWidth: 1f);
		return img;
	}

	private (RectTransform fillRect, Image fillImage) CreateTimeoutBar(Transform parent) {
		GameObject track = UiPrimitives.CreateChild(parent, "TimeoutTrack", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image trackImg = track.GetComponent<Image>();
		trackImg.color = new Color(1f, 1f, 1f, 0.10f);
		trackImg.raycastTarget = false;
		UiPrimitives.SetFixedHeight(track.GetComponent<LayoutElement>(), 3f, flexibleWidth: 1f);

		GameObject fill = UiPrimitives.CreateChild(track.transform, "Fill", typeof(RectTransform), typeof(Image));
		RectTransform fillRt = fill.GetComponent<RectTransform>();
		fillRt.anchorMin = Vector2.zero;
		fillRt.anchorMax = Vector2.one;
		fillRt.offsetMin = Vector2.zero;
		fillRt.offsetMax = Vector2.zero;
		Image fillImg = fill.GetComponent<Image>();
		fillImg.color = AccentColor;
		fillImg.raycastTarget = false;
		return (fillRt, fillImg);
	}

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

		for (int i = 0; i < Pages.Count; i++) {
			int idx = i;
			string label = string.IsNullOrWhiteSpace(Pages[i].Title) ? $"Page {i + 1}" : Pages[i].Title;
			ScreenListBuilder.CreateItem(_pageListContent, $"{i + 1}. {label}", () => {
				_editingPageIndex = idx;
				ShowConfigPage(ConfigPageState.EditPage);
			}, selected: false, height: 32f);
		}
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
			if (dev is OccupancySensor sensor && sensor != null && !sensor.BeingDestroyed) {
				result.Add(sensor);
			}
		}
		return result;
	}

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
			Color accent = AccentColor;
			UpdatePingRing(_pingRingA, (now / 2.8f) % 1f, accent);
			UpdatePingRing(_pingRingB, ((now / 2.8f) + 0.5f) % 1f, accent);

			if (_badgeCircle != null) {
				float breathe = 1f + 0.025f * Mathf.Sin(now * 2.2f);
				_badgeCircle.rectTransform.localScale = new Vector3(breathe, breathe, 1f);
			}
			if (_touchHint != null) {
				float pulse = 0.5f + 0.5f * Mathf.Sin(now * 2.4f);
				Color c = ScreenTheme.TextMuted;
				c.a = Mathf.Lerp(0.45f, 0.92f, pulse);
				_touchHint.color = c;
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

	private static void UpdatePingRing(Image ring, float phase, Color accent) {
		if (ring == null) return;
		float eased = 1f - (1f - phase) * (1f - phase);
		float scale = Mathf.Lerp(0.95f, 1.42f, eased);
		ring.rectTransform.localScale = new Vector3(scale, scale, 1f);

		float fadeIn = Mathf.Clamp01(phase / 0.12f);
		float fadeOut = 1f - eased;
		Color c = accent;
		c.a = fadeIn * fadeOut * 0.65f;
		ring.color = c;
	}

	private void SetTimeoutProgress(float fraction) {
		float clamped = Mathf.Clamp01(fraction);
		if (_menuTimeoutFill != null) {
			_menuTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		}
		if (_pageTimeoutFill != null) {
			_pageTimeoutFill.anchorMax = new Vector2(clamped, 1f);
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

		if (_idleView != null) _idleView.SetActive(_liveState == LiveViewState.Idle);
		if (_menuView != null) _menuView.SetActive(_liveState == LiveViewState.Menu);
		if (_pageView != null) _pageView.SetActive(_liveState == LiveViewState.Page);

		if (_badgeCircle != null) _badgeCircle.color = accent;
		if (_infoIcon != null) _infoIcon.color = ScreenTheme.GetContrastTextColor(accent);
		if (_idleTitle != null) _idleTitle.text = kioskTitle;

		if (_menuHeaderTitle != null) _menuHeaderTitle.text = kioskTitle;
		if (_menuAccentDivider != null) _menuAccentDivider.color = accent;
		if (_menuTimeoutFillImage != null) _menuTimeoutFillImage.color = accent;

		if (_pageAccentDivider != null) _pageAccentDivider.color = accent;
		if (_pageTimeoutFillImage != null) _pageTimeoutFillImage.color = accent;

		if (_liveState == LiveViewState.Menu) {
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
		int iv = (int)Math.Round(value);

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

	public override void DeserializeClientPayload(string payload) {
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
