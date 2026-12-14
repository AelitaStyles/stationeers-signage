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
using Stationeers.ModKit;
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
public sealed partial class InfopointCircuitboard : CircuitboardBase {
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
	private bool _isWide;
	private ScreenKioskIdleView _idleView;
	private Image _badgeCircle;
	private RawImage _infoIcon;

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

	private GameObject _splitView;
	private TextMeshProUGUI _splitHeaderTitle;
	private Image _splitAccentDivider;
	private RectTransform _splitMenuListContent;
	private TextMeshProUGUI _splitPageTitle;
	private ScrollRect _splitPageScroll;
	private TextMeshProUGUI _splitBodyLabel;
	private RectTransform _splitTimeoutFill;
	private Image _splitTimeoutFillImage;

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

	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		bool wide = ScreenViewportScaler.ClassifyAspect(virtualSize) == ScreenAspectLayout.Wide;
		if (wide != _isWide) {
			_isWide = wide;
			ApplyVisualState();
		}
	}

	protected override void BuildMainScreen(RectTransform viewport) {
		var (stage, _) = ScreenBuilder.CreateRoundedSurface(viewport, KioskSurfaceColor, "InfoStage");

		BuildIdleView(stage);
		BuildMenuView(stage);
		BuildPageView(stage);
		BuildSplitView(stage);

		ApplyVisualState();
	}

	private void BuildIdleView(RectTransform stage) {
		_idleView = ScreenKioskIdleView.Create(
			stage,
			Title,
			HandleManualOpen,
			accentColor: AccentColor,
			badgeSprite: null
		);

		GameObject circleGo = UiPrimitives.CreateChild(_idleView.BadgeStage, "AccentCircle", typeof(RectTransform), typeof(Image));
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
		_infoIcon.texture = IconRegistry.GetIconTexture(IconRegistry.InfoKey);
		_infoIcon.color = ScreenTheme.GetContrastTextColor(AccentColor);
		_infoIcon.raycastTarget = false;
	}

	private void BuildMenuView(RectTransform stage) {
		_menuView = ScreenLayoutBuilder.CreateVerticalView(stage, "MenuView", new RectOffset(18, 18, 16, 12), spacing: 8f);

		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(_menuView.transform, Title);
		_menuHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "CLOSE", HandleManualClose, height: 28f, width: 78f, ScreenVariant.Neutral);

		_menuAccentDivider = CreateAccentDivider(_menuView.transform);

		var (_, listContent, _, _) = ScreenListBuilder.Create(
			_menuView.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		_menuListContent = listContent;

		(_menuTimeoutFill, _menuTimeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(_menuView.transform, AccentColor);
	}

	private void BuildPageView(RectTransform stage) {
		_pageView = ScreenLayoutBuilder.CreateVerticalView(stage, "PageView", new RectOffset(18, 18, 16, 12), spacing: 8f);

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

		(_pageTimeoutFill, _pageTimeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(_pageView.transform, AccentColor);
	}

	private void BuildSplitView(RectTransform stage) {
		_splitView = ScreenLayoutBuilder.CreateVerticalView(stage, "SplitView", new RectOffset(18, 18, 14, 12), spacing: 8f);

		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(_splitView.transform, Title);
		_splitHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "CLOSE", HandleManualClose, height: 28f, width: 78f, ScreenVariant.Neutral);

		_splitAccentDivider = CreateAccentDivider(_splitView.transform);

		GameObject bodyRow = UiPrimitives.CreateChild(_splitView.transform, "SplitBodyRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
		HorizontalLayoutGroup hlg = bodyRow.GetComponent<HorizontalLayoutGroup>();
		hlg.spacing = 14f;
		hlg.childAlignment = TextAnchor.UpperLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = true;
		LayoutElement bodyLe = bodyRow.GetComponent<LayoutElement>();
		bodyLe.flexibleWidth = 1f;
		bodyLe.flexibleHeight = 1f;

		// Left topic sidebar
		GameObject sidebar = UiPrimitives.CreateChild(bodyRow.transform, "Sidebar", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
		VerticalLayoutGroup sideVlg = sidebar.GetComponent<VerticalLayoutGroup>();
		sideVlg.spacing = 4f;
		sideVlg.childControlWidth = true;
		sideVlg.childControlHeight = true;
		sideVlg.childForceExpandWidth = true;
		sideVlg.childForceExpandHeight = false;
		LayoutElement sideLe = sidebar.GetComponent<LayoutElement>();
		sideLe.preferredWidth = 230f;
		sideLe.minWidth = 180f;
		sideLe.flexibleHeight = 1f;

		var (_, sideListContent, _, _) = ScreenListBuilder.Create(
			sidebar.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		_splitMenuListContent = sideListContent;

		// Subtle vertical separator
		GameObject sep = UiPrimitives.CreateChild(bodyRow.transform, "SplitSeparator", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image sepImg = sep.GetComponent<Image>();
		sepImg.color = new Color(1f, 1f, 1f, 0.12f);
		sepImg.raycastTarget = false;
		LayoutElement sepLe = sep.GetComponent<LayoutElement>();
		sepLe.preferredWidth = 2f;
		sepLe.minWidth = 2f;
		sepLe.flexibleHeight = 1f;

		// Right Markdown content pane
		GameObject contentPane = UiPrimitives.CreateChild(bodyRow.transform, "ContentPane", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
		VerticalLayoutGroup paneVlg = contentPane.GetComponent<VerticalLayoutGroup>();
		paneVlg.spacing = 6f;
		paneVlg.childControlWidth = true;
		paneVlg.childControlHeight = true;
		paneVlg.childForceExpandWidth = true;
		paneVlg.childForceExpandHeight = false;
		LayoutElement paneLe = contentPane.GetComponent<LayoutElement>();
		paneLe.flexibleWidth = 1f;
		paneLe.flexibleHeight = 1f;

		_splitPageTitle = UiPrimitives.CreateLabel(contentPane.transform, string.Empty, 20f, ScreenTheme.TextPrimary, FontStyles.Bold);
		_splitPageTitle.alignment = TextAlignmentOptions.Left;
		_splitPageTitle.enableWordWrapping = false;
		_splitPageTitle.overflowMode = TextOverflowModes.Ellipsis;
		_splitPageTitle.raycastTarget = false;
		UiPrimitives.SetFixedHeight(_splitPageTitle.gameObject.AddComponent<LayoutElement>(), 26f, flexibleWidth: 1f);

		var (splitScroll, splitScrollContent, _, _) = ScreenListBuilder.Create(
			contentPane.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		_splitPageScroll = splitScroll;
		_splitBodyLabel = UiPrimitives.CreateLabel(splitScrollContent, string.Empty, 17f, ScreenTheme.TextPrimary, FontStyles.Normal);
		_splitBodyLabel.alignment = TextAlignmentOptions.TopLeft;
		_splitBodyLabel.enableWordWrapping = true;
		_splitBodyLabel.richText = true;
		_splitBodyLabel.raycastTarget = false;

		(_splitTimeoutFill, _splitTimeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(_splitView.transform, AccentColor);
	}

	private Image CreateAccentDivider(Transform parent) {
		GameObject divider = UiPrimitives.CreateChild(parent, "AccentDivider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image img = divider.GetComponent<Image>();
		img.color = AccentColor;
		img.raycastTarget = false;
		UiPrimitives.SetFixedHeight(divider.GetComponent<LayoutElement>(), 3f, flexibleWidth: 1f);
		return img;
	}
}
