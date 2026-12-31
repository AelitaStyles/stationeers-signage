// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Icons;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Builds and updates the live kiosk views (idle, topic menu, single page, and wide split view)
/// for <see cref="InfopointCircuitboard"/>.
/// </summary>
internal sealed class InfopointLiveScreen {
	private static readonly Color KioskSurfaceColor = ScreenTheme.LcdBlack;

	private readonly Action _onManualOpen;
	private readonly Action _onManualClose;
	private readonly Action _onPageBack;
	private readonly Action<int> _onSelectTopic;

	private InfopointIdlePane _idlePane;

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

	private InfopointSplitView _splitView;

	public InfopointLiveScreen(
		Action onManualOpen,
		Action onManualClose,
		Action onPageBack,
		Action<int> onSelectTopic
	) {
		_onManualOpen = onManualOpen;
		_onManualClose = onManualClose;
		_onPageBack = onPageBack;
		_onSelectTopic = onSelectTopic;
	}

	/// <summary>Builds all live kiosk views inside <paramref name="viewport"/>.</summary>
	public void Build(RectTransform viewport, string title, Color accent) {
		RectTransform stage = InfopointSingleViewChrome.CreateStage(viewport, KioskSurfaceColor);
		_idlePane = new InfopointIdlePane(_onManualOpen);
		_idlePane.Build(stage, title, accent);
		InfopointSingleViewChrome.BuildMenuView(
			stage, title, accent, _onManualClose,
			out _menuView, out _menuHeaderTitle, out _menuAccentDivider, out _menuListContent, out _menuTimeoutFill, out _menuTimeoutFillImage);
		InfopointSingleViewChrome.BuildPageView(
			stage, title, accent, _onPageBack,
			out _pageView, out _pageHeaderTitle, out _pageAccentDivider, out _pageScroll, out _bodyLabel, out _pageTimeoutFill, out _pageTimeoutFillImage);
		_splitView = new InfopointSplitView(_onManualClose, _onSelectTopic);
		_splitView.Build(stage, title, accent);
	}

	/// <summary>Refreshes view visibility, accent colours, and active page/menu content.</summary>
	public void ApplyVisualState(
		InfopointCircuitboard.LiveViewState liveState,
		bool isWide,
		string title,
		Color accent,
		IReadOnlyList<InfopointCircuitboard.InfoPage> pages,
		int activePageIndex
	) {
		string kioskTitle = (title ?? "INFORMATION").ToUpperInvariant();
		bool showSplit = isWide && liveState != InfopointCircuitboard.LiveViewState.Idle && pages.Count > 1;

		SetViewVisibility(liveState, showSplit);
		ApplyAccentAndTitles(kioskTitle, accent, isWide);

		if (showSplit) {
			_splitView?.ApplyContent(pages, activePageIndex);
		} else if (liveState == InfopointCircuitboard.LiveViewState.Menu) {
			RebuildMenuList(_menuListContent, pages, -1, 36f);
		} else if (liveState == InfopointCircuitboard.LiveViewState.Page) {
			ApplyPageContent(pages, activePageIndex, kioskTitle);
		}
	}

	/// <summary>Animates the idle screen's ping rings, breathing badge, and pulsing hint text.</summary>
	public void AnimateIdle(float now, Color accent) => _idlePane?.Animate(now, accent);

	/// <summary>Updates the horizontal fill fraction on all active timeout bars.</summary>
	public void SetTimeoutProgress(float fraction) {
		float clamped = Mathf.Clamp01(fraction);
		if (_menuTimeoutFill != null) _menuTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		if (_pageTimeoutFill != null) _pageTimeoutFill.anchorMax = new Vector2(clamped, 1f);
		_splitView?.SetTimeoutProgress(clamped);
	}

	private void SetViewVisibility(InfopointCircuitboard.LiveViewState liveState, bool showSplit) {
		_idlePane?.SetActive(liveState == InfopointCircuitboard.LiveViewState.Idle);
		if (_menuView != null) _menuView.SetActive(!showSplit && liveState == InfopointCircuitboard.LiveViewState.Menu);
		if (_pageView != null) _pageView.SetActive(!showSplit && liveState == InfopointCircuitboard.LiveViewState.Page);
		_splitView?.SetActive(showSplit);
	}

	private void ApplyAccentAndTitles(string kioskTitle, Color accent, bool isWide) {
		_idlePane?.ApplyAccentAndTitle(kioskTitle, accent, isWide);

		SetText(_menuHeaderTitle, kioskTitle);
		SetColor(_menuAccentDivider, accent);
		SetColor(_menuTimeoutFillImage, accent);

		SetColor(_pageAccentDivider, accent);
		SetColor(_pageTimeoutFillImage, accent);

		_splitView?.ApplyAccentAndTitle(kioskTitle, accent);
	}

	private static void SetColor(Graphic graphic, Color color) {
		if (graphic != null) graphic.color = color;
	}

	private static void SetText(TextMeshProUGUI label, string text) {
		if (label != null) label.text = text;
	}

	private void ApplyPageContent(IReadOnlyList<InfopointCircuitboard.InfoPage> pages, int activePageIndex, string kioskTitle) {
		InfopointCircuitboard.InfoPage activePage = pages[activePageIndex];
		string pageHdr = pages.Count > 1 && !string.IsNullOrWhiteSpace(activePage.Title)
			? activePage.Title.ToUpperInvariant()
			: kioskTitle;
		if (_pageHeaderTitle != null) _pageHeaderTitle.text = pageHdr;
		if (_bodyLabel != null) _bodyLabel.text = UiTextFormatter.FormatMarkdownForDisplay(activePage.Body, TextAlignmentOptions.TopLeft);
		if (_pageScroll != null) _pageScroll.verticalNormalizedPosition = 1f;
	}

	private void RebuildMenuList(RectTransform listContent, IReadOnlyList<InfopointCircuitboard.InfoPage> pages, int selectedIdx, float height) {
		if (listContent == null) return;
		UiPrimitives.ClearChildren(listContent);
		for (int i = 0; i < pages.Count; i++) {
			int idx = i;
			string label = string.IsNullOrWhiteSpace(pages[i].Title) ? $"Page {i + 1}" : pages[i].Title;
			ScreenListBuilder.CreateItem(listContent, label, () => _onSelectTopic(idx), selected: i == selectedIdx, height: height);
		}
	}

	/// <summary>Creates a rich-text wrapped body label for markdown kiosk content.</summary>
	internal static TextMeshProUGUI CreateMarkdownBodyLabel(Transform parent) =>
		InfopointSingleViewChrome.CreateMarkdownBodyLabel(parent);

	/// <summary>Creates a horizontal accent rule below a kiosk header.</summary>
	internal static Image CreateAccentDivider(Transform parent, Color accent) =>
		InfopointSingleViewChrome.CreateAccentDivider(parent, accent);
}

/// <summary>Static UI builders for the Infopoint stage, single-column menu view, and single-column page view.</summary>
internal static class InfopointSingleViewChrome {
	/// <summary>Creates the rounded dark stage surface inside <paramref name="viewport"/>.</summary>
	internal static RectTransform CreateStage(RectTransform viewport, Color surfaceColor) {
		var (stage, _) = ScreenBuilder.CreateRoundedSurface(viewport, surfaceColor, "InfoStage");
		return stage;
	}

	/// <summary>Builds the single-column topic menu view.</summary>
	internal static void BuildMenuView(
		RectTransform stage,
		string title,
		Color accent,
		Action onManualClose,
		out GameObject menuView,
		out TextMeshProUGUI menuHeaderTitle,
		out Image menuAccentDivider,
		out RectTransform menuListContent,
		out RectTransform menuTimeoutFill,
		out Image menuTimeoutFillImage
	) {
		menuView = ScreenLayoutBuilder.CreateVerticalView(stage, "MenuView", new RectOffset(18, 18, 16, 12), spacing: 8f);
		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(menuView.transform, title);
		menuHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "CLOSE", onManualClose, height: 28f, width: 78f, ScreenVariant.Neutral);

		menuAccentDivider = CreateAccentDivider(menuView.transform, accent);
		var (_, listContent, _, _) = ScreenListBuilder.Create(menuView.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		menuListContent = listContent;
		(menuTimeoutFill, menuTimeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(menuView.transform, accent);
	}

	/// <summary>Builds the single-column scrollable markdown page view.</summary>
	internal static void BuildPageView(
		RectTransform stage,
		string title,
		Color accent,
		Action onPageBack,
		out GameObject pageView,
		out TextMeshProUGUI pageHeaderTitle,
		out Image pageAccentDivider,
		out ScrollRect pageScroll,
		out TextMeshProUGUI bodyLabel,
		out RectTransform pageTimeoutFill,
		out Image pageTimeoutFillImage
	) {
		pageView = ScreenLayoutBuilder.CreateVerticalView(stage, "PageView", new RectOffset(18, 18, 16, 12), spacing: 8f);
		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(pageView.transform, title);
		pageHeaderTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "BACK", onPageBack, height: 28f, width: 78f, ScreenVariant.Neutral);

		pageAccentDivider = CreateAccentDivider(pageView.transform, accent);
		var (scroll, bodyScrollContent, _, _) = ScreenListBuilder.Create(pageView.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		pageScroll = scroll;
		bodyLabel = CreateMarkdownBodyLabel(bodyScrollContent);
		(pageTimeoutFill, pageTimeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(pageView.transform, accent);
	}

	/// <summary>Creates a rich-text wrapped body label for markdown kiosk content.</summary>
	internal static TextMeshProUGUI CreateMarkdownBodyLabel(Transform parent) {
		TextMeshProUGUI label = UiPrimitives.CreateLabel(parent, string.Empty, 17f, ScreenTheme.TextPrimary, FontStyles.Normal);
		label.alignment = TextAlignmentOptions.TopLeft;
		label.enableWordWrapping = true;
		label.richText = true;
		label.raycastTarget = false;
		return label;
	}

	/// <summary>Creates a thin horizontal accent rule beneath a kiosk header.</summary>
	internal static Image CreateAccentDivider(Transform parent, Color accent) {
		GameObject divider = UiPrimitives.CreateChild(parent, "AccentDivider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image img = divider.GetComponent<Image>();
		img.color = accent;
		img.raycastTarget = false;
		UiPrimitives.SetFixedHeight(divider.GetComponent<LayoutElement>(), 3f, flexibleWidth: 1f);
		return img;
	}
}

/// <summary>Wide-screen sidebar + markdown content split view for <see cref="InfopointLiveScreen"/>.</summary>
internal sealed class InfopointSplitView {
	private readonly Action _onClose;
	private readonly Action<int> _onSelectTopic;

	private GameObject _root;
	private TextMeshProUGUI _headerTitle;
	private Image _accentDivider;
	private RectTransform _menuListContent;
	private TextMeshProUGUI _pageTitle;
	private ScrollRect _pageScroll;
	private TextMeshProUGUI _bodyLabel;
	private RectTransform _timeoutFill;
	private Image _timeoutFillImage;

	public InfopointSplitView(Action onClose, Action<int> onSelectTopic) {
		_onClose = onClose;
		_onSelectTopic = onSelectTopic;
	}

	/// <summary>Builds the wide split-screen layout with topic sidebar and markdown reading pane.</summary>
	public void Build(RectTransform stage, string title, Color accent) {
		_root = ScreenLayoutBuilder.CreateVerticalView(stage, "SplitView", new RectOffset(18, 18, 14, 12), spacing: 8f);
		var (headerRow, headerLbl) = ScreenBuilder.CreateHeader(_root.transform, title);
		_headerTitle = headerLbl;
		ScreenButtonBuilder.Create(headerRow.transform, "CLOSE", _onClose, height: 28f, width: 78f, ScreenVariant.Neutral);

		_accentDivider = InfopointLiveScreen.CreateAccentDivider(_root.transform, accent);
		GameObject bodyRow = InfopointSplitLayout.CreateBodyRow(_root.transform);
		_menuListContent = InfopointSplitLayout.BuildSidebar(bodyRow.transform);
		InfopointSplitLayout.CreateSeparator(bodyRow.transform);
		InfopointSplitLayout.BuildContentPane(bodyRow.transform, out _pageTitle, out _pageScroll, out _bodyLabel);
		(_timeoutFill, _timeoutFillImage) = ScreenKioskIdleView.CreateTimeoutBar(_root.transform, accent);
	}

	/// <summary>Shows or hides the wide split view.</summary>
	public void SetActive(bool active) {
		if (_root != null) _root.SetActive(active);
	}

	/// <summary>Updates the timeout bar fill fraction on the wide split view.</summary>
	public void SetTimeoutProgress(float clamped) {
		if (_timeoutFill != null) _timeoutFill.anchorMax = new Vector2(clamped, 1f);
	}

	/// <summary>Applies updated kiosk title and accent colour to the split view header and chrome.</summary>
	public void ApplyAccentAndTitle(string kioskTitle, Color accent) {
		if (_headerTitle != null) _headerTitle.text = kioskTitle;
		if (_accentDivider != null) _accentDivider.color = accent;
		if (_timeoutFillImage != null) _timeoutFillImage.color = accent;
	}

	/// <summary>Populates the sidebar topic list and displays the selected page's formatted markdown.</summary>
	public void ApplyContent(IReadOnlyList<InfopointCircuitboard.InfoPage> pages, int activePageIndex) {
		InfopointCircuitboard.InfoPage activePage = pages[activePageIndex];
		string pageHdr = !string.IsNullOrWhiteSpace(activePage.Title)
			? activePage.Title.ToUpperInvariant()
			: $"PAGE {activePageIndex + 1}";
		if (_pageTitle != null) _pageTitle.text = pageHdr;
		if (_bodyLabel != null) _bodyLabel.text = UiTextFormatter.FormatMarkdownForDisplay(activePage.Body, TextAlignmentOptions.TopLeft);
		if (_pageScroll != null) _pageScroll.verticalNormalizedPosition = 1f;

		if (_menuListContent == null) return;
		UiPrimitives.ClearChildren(_menuListContent);
		for (int i = 0; i < pages.Count; i++) {
			int idx = i;
			string label = string.IsNullOrWhiteSpace(pages[i].Title) ? $"Page {i + 1}" : pages[i].Title;
			ScreenListBuilder.CreateItem(_menuListContent, label, () => _onSelectTopic(idx), selected: i == activePageIndex, height: 34f);
		}
	}
}

/// <summary>Idle kiosk screen with breathing badge circle, info icon, and ping rings.</summary>
internal sealed class InfopointIdlePane {
	private readonly Action _onManualOpen;
	private ScreenKioskIdleView _idleView;
	private Image _badgeCircle;
	private RawImage _infoIcon;

	public InfopointIdlePane(Action onManualOpen) {
		_onManualOpen = onManualOpen;
	}

	/// <summary>Builds the idle kiosk screen with its accent badge circle and info icon.</summary>
	public void Build(RectTransform stage, string title, Color accent) {
		_idleView = ScreenKioskIdleView.Create(stage, title, _onManualOpen, accentColor: accent, badgeSprite: null);

		GameObject circleGo = UiPrimitives.CreateChild(_idleView.BadgeStage, "AccentCircle", typeof(RectTransform), typeof(Image));
		RectTransform circleRt = circleGo.GetComponent<RectTransform>();
		circleRt.anchorMin = new Vector2(0.14f, 0.14f);
		circleRt.anchorMax = new Vector2(0.86f, 0.86f);
		circleRt.offsetMin = Vector2.zero;
		circleRt.offsetMax = Vector2.zero;
		_badgeCircle = circleGo.GetComponent<Image>();
		_badgeCircle.sprite = ScreenAssets.CircleFill;
		_badgeCircle.color = accent;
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
		_infoIcon.color = ScreenTheme.GetContrastTextColor(accent);
		_infoIcon.raycastTarget = false;
	}

	/// <summary>Shows or hides the idle kiosk pane.</summary>
	public void SetActive(bool active) {
		if (_idleView?.Root != null) _idleView.Root.SetActive(active);
	}

	/// <summary>Updates the idle screen title, layout orientation, and accent badge colours.</summary>
	public void ApplyAccentAndTitle(string kioskTitle, Color accent, bool isWide) {
		_idleView?.ApplyLayout(isWide);
		_idleView?.SetAccentColor(accent);
		_idleView?.SetTitle(kioskTitle);
		if (_badgeCircle != null) _badgeCircle.color = accent;
		if (_infoIcon != null) _infoIcon.color = ScreenTheme.GetContrastTextColor(accent);
	}

	/// <summary>Steps the idle ping rings, breathing badge scale, and pulsing hint opacity.</summary>
	public void Animate(float now, Color accent) {
		_idleView?.SetAccentColor(accent);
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
	}
}

/// <summary>Static layout helpers for <see cref="InfopointSplitView"/>.</summary>
internal static class InfopointSplitLayout {
	/// <summary>Creates the horizontal flex row hosting the sidebar and reading pane.</summary>
	internal static GameObject CreateBodyRow(Transform parent) {
		GameObject bodyRow = UiPrimitives.CreateChild(parent, "SplitBodyRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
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
		return bodyRow;
	}

	/// <summary>Builds the fixed-width scrollable topic sidebar inside <paramref name="bodyRow"/>.</summary>
	internal static RectTransform BuildSidebar(Transform bodyRow) {
		GameObject sidebar = UiPrimitives.CreateChild(bodyRow, "Sidebar", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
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

		var (_, sideListContent, _, _) = ScreenListBuilder.Create(sidebar.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		return sideListContent;
	}

	/// <summary>Adds a subtle vertical divider line between the sidebar and reading pane.</summary>
	internal static void CreateSeparator(Transform bodyRow) {
		GameObject sep = UiPrimitives.CreateChild(bodyRow, "SplitSeparator", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		Image sepImg = sep.GetComponent<Image>();
		sepImg.color = new Color(1f, 1f, 1f, 0.12f);
		sepImg.raycastTarget = false;
		LayoutElement sepLe = sep.GetComponent<LayoutElement>();
		sepLe.preferredWidth = 2f;
		sepLe.minWidth = 2f;
		sepLe.flexibleHeight = 1f;
	}

	/// <summary>Builds the right-hand scrollable page title and markdown content pane.</summary>
	internal static void BuildContentPane(
		Transform bodyRow,
		out TextMeshProUGUI pageTitle,
		out ScrollRect pageScroll,
		out TextMeshProUGUI bodyLabel
	) {
		GameObject contentPane = UiPrimitives.CreateChild(bodyRow, "ContentPane", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
		VerticalLayoutGroup paneVlg = contentPane.GetComponent<VerticalLayoutGroup>();
		paneVlg.spacing = 6f;
		paneVlg.childControlWidth = true;
		paneVlg.childControlHeight = true;
		paneVlg.childForceExpandWidth = true;
		paneVlg.childForceExpandHeight = false;
		LayoutElement paneLe = contentPane.GetComponent<LayoutElement>();
		paneLe.flexibleWidth = 1f;
		paneLe.flexibleHeight = 1f;

		pageTitle = UiPrimitives.CreateLabel(contentPane.transform, string.Empty, 20f, ScreenTheme.TextPrimary, FontStyles.Bold);
		pageTitle.alignment = TextAlignmentOptions.Left;
		pageTitle.enableWordWrapping = false;
		pageTitle.overflowMode = TextOverflowModes.Ellipsis;
		pageTitle.raycastTarget = false;
		UiPrimitives.SetFixedHeight(pageTitle.gameObject.AddComponent<LayoutElement>(), 26f, flexibleWidth: 1f);

		var (splitScroll, splitScrollContent, _, _) = ScreenListBuilder.Create(contentPane.transform, height: -1f, showFrame: false, autoHideStepButtons: true);
		pageScroll = splitScroll;
		bodyLabel = InfopointLiveScreen.CreateMarkdownBodyLabel(splitScrollContent);
	}
}
