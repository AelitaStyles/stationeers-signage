// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Transit circle badge code, station line label, and palette colour swatch controls
/// embedded in <see cref="SignPickerUI"/>.
/// </summary>
internal sealed class SignPickerBadgeSection {
	private readonly Func<SignFaceState> _getDraft;
	private readonly Action<SignFaceState> _setDraft;
	private readonly Func<bool> _isStationSign;
	private readonly Action _onHighlightChanged;
	private readonly Action _onLayoutChanged;

	private GameObject _section;
	private TextMeshProUGUI _header;
	private readonly List<(int colorIndex, Image border)> _swatches = new();
	private GameObject _stationCircleRow;
	private Toggle _stationCircleCheckbox;
	private TMP_InputField _stationCircleCodeInput;
	private TMP_InputField _badgeCodeInput;

	public SignPickerBadgeSection(
		Func<SignFaceState> getDraft,
		Action<SignFaceState> setDraft,
		Func<bool> isStationSign,
		Action onHighlightChanged,
		Action onLayoutChanged
	) {
		_getDraft = getDraft;
		_setDraft = setDraft;
		_isStationSign = isStationSign;
		_onHighlightChanged = onHighlightChanged;
		_onLayoutChanged = onLayoutChanged;
	}

	/// <summary>Builds the badge and station circle controls inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_section = ModalBuilder.CreateSection(panel, "LineBadgeSection");
		_header = ModalBuilder.CreateSectionHeader(_section.transform, "Circle Label");

		_stationCircleRow = ModalBuilder.CreateRow(_section.transform, "StationCircleRow", 34f, 10f);
		_stationCircleCheckbox = ButtonBuilder.CreateCheckbox(_stationCircleRow.transform, "Show Circle", enabled => {
			SignFaceState f = _getDraft();
			f.IconKey = enabled ? IconRegistry.CircleKey : string.Empty;
			_setDraft(f);
			_onHighlightChanged();
			_onLayoutChanged();
		});
		_stationCircleCodeInput = InputFieldBuilder.Create(_stationCircleRow.transform, "Code", 3, height: 32f, multiLine: false);
		_stationCircleCodeInput.onValueChanged.AddListener(OnStationCircleCodeChanged);
		_stationCircleRow.SetActive(false);

		_badgeCodeInput = InputFieldBuilder.Create(_section.transform, "Label", 64, height: 34f, multiLine: false);
		_badgeCodeInput.onValueChanged.AddListener(OnBadgeCodeChanged);

		GameObject swatchRow = ModalBuilder.CreateRow(_section.transform, "BadgeSwatchRow", 28f, 5f);
		for (int i = 0; i < TransitPalette.SelectableCount; i++) {
			int capturedIdx = i;
			Image border = ButtonBuilder.CreateColorSwatch(swatchRow.transform, TransitPalette.GetColor(i), () => {
				SignFaceState f = _getDraft();
				f.BadgeColorIndex = capturedIdx;
				_setDraft(f);
				_onHighlightChanged();
			});
			_swatches.Add((capturedIdx, border));
		}
	}

	/// <summary>Syncs badge text inputs and placeholders from <paramref name="face"/>.</summary>
	public void SyncInputsFromDraft(SignFaceState face, bool isStation) {
		if (_badgeCodeInput == null) return;
		_badgeCodeInput.characterLimit = isStation ? 64 : 3;
		InputFieldBuilder.SetPlaceholder(_badgeCodeInput, isStation ? "Line / platform" : "Label");
		if (isStation) {
			SignFaceState.SplitStationBadgeCode(face.BadgeCode, out string circleCode, out string lineLabel);
			_badgeCodeInput.SetTextWithoutNotify(lineLabel);
			_stationCircleCheckbox?.SetIsOnWithoutNotify(face.IsCircleIcon);
			if (_stationCircleCodeInput != null) {
				_stationCircleCodeInput.SetTextWithoutNotify(circleCode);
				_stationCircleCodeInput.ForceLabelUpdate();
			}
		} else {
			_badgeCodeInput.SetTextWithoutNotify(face.BadgeCode ?? string.Empty);
		}
		_badgeCodeInput.ForceLabelUpdate();
	}

	/// <summary>Syncs section visibility and swatch border highlights from <paramref name="face"/>.</summary>
	public void SyncHighlights(SignFaceState face, bool isStation) {
		bool circlePicked = face.IsCircleIcon || face.HasLineBadge;
		bool showBadgeControls = face.Enabled && (isStation || circlePicked);
		_section.SetActive(showBadgeControls);

		UpdateBadgeHeaderAndRows(face, isStation, showBadgeControls);
		UpdateSwatchBorders(ResolveActiveBadgeColor(face, isStation || circlePicked));
	}

	private void UpdateBadgeHeaderAndRows(SignFaceState face, bool isStation, bool showBadgeControls) {
		if (_header != null) {
			_header.gameObject.SetActive(!isStation);
			_header.text = "CIRCLE LABEL";
		}
		if (_stationCircleRow != null) _stationCircleRow.SetActive(isStation && face.Enabled);
		if (_stationCircleCodeInput != null) _stationCircleCodeInput.gameObject.SetActive(isStation && face.IsCircleIcon);
		if (_badgeCodeInput != null) _badgeCodeInput.gameObject.SetActive(showBadgeControls);
	}

	private static int ResolveActiveBadgeColor(SignFaceState face, bool hasBadge) =>
		hasBadge && !TransitPalette.IsValid(face.BadgeColorIndex)
			? TransitPalette.DefaultIndex
			: face.BadgeColorIndex;

	private void UpdateSwatchBorders(int activeBadge) {
		foreach (var (idx, border) in _swatches) {
			border.color = idx == activeBadge ? UiTheme.AccentOrange : UiTheme.SwatchBorder;
		}
	}

	private void OnStationCircleCodeChanged(string val) {
		SignFaceState f = _getDraft();
		SignFaceState.SplitStationBadgeCode(f.BadgeCode, out _, out string lineLabel);
		f.BadgeCode = SignFaceState.PackStationBadgeCode(val, lineLabel);
		_setDraft(f);
	}

	private void OnBadgeCodeChanged(string val) {
		SignFaceState f = _getDraft();
		string clean = val ?? string.Empty;
		if (_isStationSign()) {
			SignFaceState.SplitStationBadgeCode(f.BadgeCode, out string circleCode, out _);
			f.BadgeCode = SignFaceState.PackStationBadgeCode(circleCode, clean);
		} else {
			if (clean.Length > 3) {
				clean = clean.Substring(0, 3);
				_badgeCodeInput.SetTextWithoutNotify(clean);
			}
			f.BadgeCode = clean;
		}
		_setDraft(f);
	}
}
