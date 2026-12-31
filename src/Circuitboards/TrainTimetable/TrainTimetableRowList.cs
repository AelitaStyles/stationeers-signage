// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.Circuitboards;

/// <summary>
/// Manages the animated amber LED arrival rows (slide-in, boarding highlight swipe, and swipe-out)
/// for <see cref="TrainTimetableCircuitboard"/>.
/// </summary>
internal sealed class TrainTimetableRowList {
	/// <summary>Live inbound train arrival row data passed to <see cref="ApplyArrivals"/>.</summary>
	internal struct ArrivalEntry {
		public long TrainId;
		public long StationId;
		public double EtaSeconds;
		public bool IsBoarding;
		public string TrainName;
		public string PlatformLabel;
		public Color LineColor;
	}

	/// <summary>Animated UI widget references and interpolation state for one arrival row.</summary>
	internal sealed class TimetableRowView {
		public (long trainId, long stationId) Key;
		public RectTransform Root;
		public CanvasGroup Group;
		public RectTransform SwipeBar;
		public Image DotHalo;
		public Image DotFill;
		public TextMeshProUGUI OrdinalLabel;
		public TextMeshProUGUI DestLabel;
		public TextMeshProUGUI PlatformLabel;
		public TextMeshProUGUI EtaLabel;

		public bool IsBoarding;
		public bool IsExiting;
		public float BoardingProgress;
		public float EnterProgress;
		public float ExitProgress;
		public float CurrentY;
		public float TargetY;
	}

	private const float RowHeight = 38f;
	private const float RowGap = 6f;
	private const float RowPitch = RowHeight + RowGap;
	private const float TopInset = 6f;
	private const float SwipeInDuration = 0.38f;
	private const float SwipeOutDuration = 0.32f;
	private const float FadeInDuration = 0.22f;

	internal static readonly Color AmberMain = new(1.00f, 0.72f, 0.14f, 1f);
	internal static readonly Color AmberDim = new(0.70f, 0.50f, 0.12f, 1f);

	private RectTransform _rowsContainer;
	private TextMeshProUGUI _emptyLabel;
	private readonly List<TimetableRowView> _rowViews = new();

	public bool IsBuilt => _rowsContainer != null;

	/// <summary>Builds the LED header, divider, masked rows container, and empty-state label inside <paramref name="viewport"/>.</summary>
	public TextMeshProUGUI BuildHeaderAndRows(RectTransform viewport, string boardTitle) {
		TextMeshProUGUI headerTitle = TimetableRowBuilder.CreateHeader(viewport, boardTitle);
		(_rowsContainer, _emptyLabel) = TimetableRowBuilder.CreateRowsContainer(viewport, TopInset);
		return headerTitle;
	}

	/// <summary>Marks all active rows as exiting and sets the empty-state message.</summary>
	public void ShowEmpty(string message) {
		foreach (TimetableRowView row in _rowViews) {
			row.IsExiting = true;
		}
		if (_emptyLabel != null) {
			_emptyLabel.text = message;
			if (_rowViews.Count == 0) _emptyLabel.gameObject.SetActive(true);
		}
	}

	/// <summary>Synchronises live row views against the sorted arrival list.</summary>
	public void ApplyArrivals(List<ArrivalEntry> arrivals, int maxVisibleRows, bool showPlatformCol) {
		int count = Mathf.Min(arrivals.Count, maxVisibleRows);
		if (count == 0) {
			ShowEmpty("No trains due");
			return;
		}
		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);

		HashSet<(long, long)> seenKeys = new();
		for (int i = 0; i < count; i++) {
			UpsertArrivalRow(arrivals[i], i, showPlatformCol, seenKeys);
		}

		foreach (TimetableRowView row in _rowViews.Where(r => !r.IsExiting && !seenKeys.Contains(r.Key))) {
			row.IsExiting = true;
		}
	}

	/// <summary>Advances vertical sliding, boarding sweep, fade-in, and exit animations.</summary>
	public void Animate(float dt) {
		if (_rowViews.Count == 0 || _rowsContainer == null) return;
		float clampedDt = Mathf.Min(dt, 0.05f);
		float containerWidth = Mathf.Max(320f, _rowsContainer.rect.width + 24f);
		float yLerp = 1f - Mathf.Exp(-11f * clampedDt);

		for (int i = _rowViews.Count - 1; i >= 0; i--) {
			if (!TickRow(_rowViews[i], clampedDt, containerWidth, yLerp)) {
				_rowViews.RemoveAt(i);
			}
		}

		if (_emptyLabel != null && _rowViews.Count == 0 && !_emptyLabel.gameObject.activeSelf) {
			_emptyLabel.gameObject.SetActive(true);
		}
	}

	private void UpsertArrivalRow(ArrivalEntry a, int index, bool showPlatformCol, HashSet<(long, long)> seenKeys) {
		var key = (a.TrainId, a.StationId);
		seenKeys.Add(key);
		float targetY = -(TopInset + index * RowPitch);

		TimetableRowView view = _rowViews.FirstOrDefault(r => !r.IsExiting && r.Key == key);
		if (view == null) {
			view = TimetableRowBuilder.CreateRowView(_rowsContainer, key, targetY, RowHeight, a.IsBoarding);
			ApplyBoardingVisuals(view);
			_rowViews.Add(view);
		}

		view.TargetY = targetY;
		view.IsBoarding = a.IsBoarding;
		view.OrdinalLabel.text = FormatOrdinal(index + 1);
		view.DotFill.color = a.LineColor;
		view.DestLabel.text = a.TrainName;
		view.PlatformLabel.gameObject.SetActive(showPlatformCol);
		view.PlatformLabel.text = a.PlatformLabel;
		view.EtaLabel.text = a.IsBoarding ? "Boarding" : FormatEta(a.EtaSeconds);
	}

	private static bool TickRow(TimetableRowView row, float dt, float containerWidth, float yLerp) {
		if (row.Root == null) return false;

		row.CurrentY = Mathf.Abs(row.TargetY - row.CurrentY) < 0.25f
			? row.TargetY
			: Mathf.Lerp(row.CurrentY, row.TargetY, yLerp);

		float targetBoard = row.IsBoarding ? 1f : 0f;
		if (!Mathf.Approximately(row.BoardingProgress, targetBoard)) {
			row.BoardingProgress = Mathf.MoveTowards(row.BoardingProgress, targetBoard, dt / SwipeInDuration);
			ApplyBoardingVisuals(row);
		}

		if (row.IsExiting) {
			return TickExitingRow(row, dt, containerWidth);
		}

		if (row.EnterProgress < 1f) {
			row.EnterProgress = Mathf.MoveTowards(row.EnterProgress, 1f, dt / FadeInDuration);
			if (row.Group != null) row.Group.alpha = row.EnterProgress;
		}
		row.Root.anchoredPosition = new Vector2(0f, row.CurrentY);
		return true;
	}

	private static bool TickExitingRow(TimetableRowView row, float dt, float containerWidth) {
		row.ExitProgress = Mathf.MoveTowards(row.ExitProgress, 1f, dt / SwipeOutDuration);
		float eased = row.ExitProgress * row.ExitProgress * row.ExitProgress;
		row.Root.anchoredPosition = new Vector2(containerWidth * eased, row.CurrentY);
		if (row.Group != null) row.Group.alpha = 1f - row.ExitProgress;

		if (row.ExitProgress >= 1f) {
			Object.Destroy(row.Root.gameObject);
			return false;
		}
		return true;
	}

	private static void ApplyBoardingVisuals(TimetableRowView row) {
		float t = row.BoardingProgress;
		float eased = 1f - (1f - t) * (1f - t) * (1f - t);

		if (row.SwipeBar != null) {
			row.SwipeBar.anchorMax = new Vector2(eased, 1f);
		}

		float inkBlend = Mathf.SmoothStep(0.25f, 0.65f, eased);
		Color mainInk = Color.Lerp(AmberMain, ScreenTheme.TextDark, inkBlend);
		Color dimInk = Color.Lerp(AmberDim, ScreenTheme.TextDark, inkBlend);

		if (row.OrdinalLabel != null) row.OrdinalLabel.color = dimInk;
		if (row.DestLabel != null) row.DestLabel.color = mainInk;
		if (row.PlatformLabel != null) row.PlatformLabel.color = dimInk;
		if (row.EtaLabel != null) row.EtaLabel.color = mainInk;
		if (row.DotHalo != null) {
			row.DotHalo.color = new Color(ScreenTheme.TextDark.r, ScreenTheme.TextDark.g, ScreenTheme.TextDark.b, inkBlend * 0.85f);
		}
	}

	private static string FormatEta(double seconds) {
		if (seconds <= 0.0) return "--";
		int total = (int)Math.Ceiling(seconds);
		int hours = total / 3600;
		int mins = (total % 3600) / 60;
		int secs = total % 60;
		if (hours > 0) return $"{hours}h{mins}m{secs}s";
		if (mins > 0) return $"{mins}m{secs}s";
		return $"{secs}s";
	}

	private static string FormatOrdinal(int n) => n switch {
		1 => "1st",
		2 => "2nd",
		3 => "3rd",
		_ => $"{n}th"
	};
}

/// <summary>Constructs the LED header, masked rows stage, and individual arrival row hierarchies.</summary>
internal static class TimetableRowBuilder {
	/// <summary>Creates the amber LED board title header and divider inside <paramref name="viewport"/>.</summary>
	internal static TextMeshProUGUI CreateHeader(RectTransform viewport, string boardTitle) {
		GameObject hdr = ScreenBuilder.CreateRow(viewport, "LedHeader", height: 34f, spacing: 8f);
		TextMeshProUGUI headerTitle = UiPrimitives.CreateLabel(hdr.transform, (boardTitle ?? "NEXT TRAINS").ToUpperInvariant(), 22f, TrainTimetableRowList.AmberMain, FontStyles.Bold);
		headerTitle.characterSpacing = 2f;
		headerTitle.alignment = TextAlignmentOptions.MidlineLeft;
		headerTitle.raycastTarget = false;
		headerTitle.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		ScreenBuilder.CreateDivider(viewport);
		return headerTitle;
	}

	/// <summary>Creates the masked arrival rows container and empty-state notice label.</summary>
	internal static (RectTransform container, TextMeshProUGUI emptyLabel) CreateRowsContainer(RectTransform viewport, float topInset) {
		GameObject rowsGo = UiPrimitives.CreateChild(viewport, "TimetableRows", typeof(RectTransform), typeof(RectMask2D), typeof(LayoutElement));
		LayoutElement le = rowsGo.GetComponent<LayoutElement>();
		le.flexibleWidth = 1f;
		le.flexibleHeight = 1f;

		TextMeshProUGUI emptyLabel = UiPrimitives.CreateLabel(rowsGo.transform, "No trains due", 20f, TrainTimetableRowList.AmberDim, FontStyles.Bold);
		emptyLabel.alignment = TextAlignmentOptions.Center;
		emptyLabel.raycastTarget = false;
		RectTransform emptyRt = emptyLabel.rectTransform;
		emptyRt.anchorMin = new Vector2(0f, 1f);
		emptyRt.anchorMax = new Vector2(1f, 1f);
		emptyRt.pivot = new Vector2(0.5f, 1f);
		emptyRt.anchoredPosition = new Vector2(0f, -topInset);
		emptyRt.sizeDelta = new Vector2(0f, 40f);
		return (rowsGo.GetComponent<RectTransform>(), emptyLabel);
	}

	/// <summary>Instantiates a single animated arrival row widget inside <paramref name="rowsContainer"/>.</summary>
	internal static TrainTimetableRowList.TimetableRowView CreateRowView(
		RectTransform rowsContainer,
		(long trainId, long stationId) key,
		float initialY,
		float rowHeight,
		bool startBoarding
	) {
		GameObject rowGo = UiPrimitives.CreateChild(rowsContainer, $"Row_{key.trainId}_{key.stationId}", typeof(RectTransform), typeof(CanvasGroup));
		RectTransform rt = ConfigureRowRect(rowGo, initialY, rowHeight);
		CanvasGroup group = ConfigureRowGroup(rowGo);
		RectTransform barRt = CreateBoardingSwipeBar(rowGo.transform, startBoarding);

		GameObject contentGo = UiPrimitives.CreateChild(rowGo.transform, "Content", typeof(RectTransform), typeof(HorizontalLayoutGroup));
		UiPrimitives.StretchFull(contentGo.GetComponent<RectTransform>());
		UiPrimitives.ConfigureHorizontalLayout(
			contentGo.GetComponent<HorizontalLayoutGroup>(),
			spacing: 8f,
			padding: new RectOffset(8, 8, 2, 2),
			alignment: TextAnchor.MiddleLeft);

		TextMeshProUGUI ord = CreateFixedLabel(contentGo.transform, "1st", 16f, TrainTimetableRowList.AmberDim, 36f, TextAlignmentOptions.MidlineLeft);
		var (dotHalo, dotFill) = CreateLineDot(contentGo.transform);

		TextMeshProUGUI dest = UiPrimitives.CreateLabel(contentGo.transform, string.Empty, 19f, TrainTimetableRowList.AmberMain, FontStyles.Bold);
		dest.enableWordWrapping = false;
		dest.overflowMode = TextOverflowModes.Ellipsis;
		dest.raycastTarget = false;
		dest.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		TextMeshProUGUI plat = CreateFixedLabel(contentGo.transform, string.Empty, 15f, TrainTimetableRowList.AmberDim, 68f, TextAlignmentOptions.MidlineRight);
		TextMeshProUGUI eta = CreateFixedLabel(contentGo.transform, string.Empty, 19f, TrainTimetableRowList.AmberMain, 108f, TextAlignmentOptions.MidlineRight);
		eta.enableWordWrapping = false;

		return new TrainTimetableRowList.TimetableRowView {
			Key = key,
			Root = rt,
			Group = group,
			SwipeBar = barRt,
			DotHalo = dotHalo,
			DotFill = dotFill,
			OrdinalLabel = ord,
			DestLabel = dest,
			PlatformLabel = plat,
			EtaLabel = eta,
			IsBoarding = startBoarding,
			CurrentY = initialY,
			TargetY = initialY
		};
	}

	private static RectTransform ConfigureRowRect(GameObject rowGo, float initialY, float rowHeight) {
		RectTransform rt = rowGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(0f, 1f);
		rt.anchorMax = new Vector2(1f, 1f);
		rt.pivot = new Vector2(0.5f, 1f);
		rt.offsetMin = new Vector2(4f, 0f);
		rt.offsetMax = new Vector2(-4f, 0f);
		rt.sizeDelta = new Vector2(-8f, rowHeight);
		rt.anchoredPosition = new Vector2(0f, initialY);
		return rt;
	}

	private static CanvasGroup ConfigureRowGroup(GameObject rowGo) {
		CanvasGroup group = rowGo.GetComponent<CanvasGroup>();
		group.alpha = 0f;
		group.blocksRaycasts = false;
		group.interactable = false;
		return group;
	}

	private static RectTransform CreateBoardingSwipeBar(Transform parent, bool startBoarding) {
		GameObject barGo = UiPrimitives.CreateChild(parent, "BoardingBar", typeof(RectTransform), typeof(Image));
		RectTransform barRt = barGo.GetComponent<RectTransform>();
		barRt.anchorMin = new Vector2(0f, 0f);
		barRt.anchorMax = new Vector2(startBoarding ? 1f : 0f, 1f);
		barRt.offsetMin = Vector2.zero;
		barRt.offsetMax = Vector2.zero;
		Image barImg = UiPrimitives.ConfigureSlicedImage(barGo.GetComponent<Image>(), ScreenAssets.FlatFill, TrainTimetableRowList.AmberMain);
		barImg.raycastTarget = false;
		return barRt;
	}

	private static (Image halo, Image fill) CreateLineDot(Transform parent) {
		GameObject dotHaloGo = UiPrimitives.CreateChild(parent, "LineDotHalo", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		UiPrimitives.SetFixedSize(dotHaloGo.GetComponent<LayoutElement>(), 16f, 16f);
		Image dotHalo = dotHaloGo.GetComponent<Image>();
		dotHalo.sprite = ScreenAssets.CircleFill;
		dotHalo.color = Color.clear;
		dotHalo.raycastTarget = false;

		GameObject dotFillGo = UiPrimitives.CreateChild(dotHaloGo.transform, "Fill", typeof(RectTransform), typeof(Image));
		UiPrimitives.StretchFull(dotFillGo.GetComponent<RectTransform>(), paddingX: 1.5f, paddingY: 1.5f);
		Image dotFill = dotFillGo.GetComponent<Image>();
		dotFill.sprite = ScreenAssets.CircleFill;
		dotFill.raycastTarget = false;
		return (dotHalo, dotFill);
	}

	private static TextMeshProUGUI CreateFixedLabel(
		Transform parent,
		string text,
		float size,
		Color color,
		float width,
		TextAlignmentOptions alignment
	) {
		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(parent, text, size, color, FontStyles.Bold);
		lbl.alignment = alignment;
		lbl.raycastTarget = false;
		UiPrimitives.SetFixedSize(lbl.gameObject.AddComponent<LayoutElement>(), width, 34f);
		return lbl;
	}
}
