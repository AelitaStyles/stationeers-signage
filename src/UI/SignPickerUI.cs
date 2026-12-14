// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Native uGUI modal opened with the Labeller on Icon, Navigation, Flag, Station,
/// Pipe Label, Cable Label, and Modular Consoles label plate signs.
/// </summary>
public sealed class SignPickerUI : ModalWindowBase {
	protected override string InputStateKey => "SignageSignPicker";
	protected override void OnEscapePressed() => Close();

	private static readonly string[] ArrowLabels = {
		"None", "Left", "Right", "Up", "Down", "Up-Left", "Up-Right", "Down-Left", "Down-Right"
	};

	private static SignPickerUI _instance;
	private static List<(string label, Sprite icon)> _cachedArrowOptions;
	private static Texture2D _blankArrowTexture;

	private SignController _target;
	private bool _editingBack;
	private SignFaceState _draftFront;
	private SignFaceState _draftBack;

	private GameObject _modalRoot;
	private RectTransform _panelRt;
	private TextMeshProUGUI _titleLabel;
	private GameObject _flagTabBar;
	private Button _frontTabBtn;
	private Button _backTabBtn;
	private GameObject _flagControlsRow;
	private Toggle _enableCheckbox;
	private Button _copyOtherFaceBtn;
	private TextMeshProUGUI _copyOtherFaceLabel;
	private GameObject _disabledNotice;
	private GameObject _textSection;
	private TMP_InputField _textInput;
	private GameObject _arrowSection;
	private TMP_Dropdown _arrowDropdown;
	private GameObject _iconSection;
	private TMP_InputField _iconSearchInput;
	private Transform _iconContent;
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	private int _builtCustomIconCount;
	private GameObject _badgeSection;
	private TextMeshProUGUI _badgeHeader;
	private readonly List<(int colorIndex, Image border)> _badgeSwatches = new();
	private GameObject _stationCircleRow;
	private Toggle _stationCircleCheckbox;
	private TMP_InputField _stationCircleCodeInput;
	private TMP_InputField _badgeCodeInput;

	/// <summary>
	/// Opens the sign picker for the given sign or strip label.
	/// </summary>
	public static void Open(SignController sign, bool startOnBackFace = false) {
		if (sign == null || UiPrimitives.IsHeadless) return;
		EnsureInstance();
		_instance._target = sign;
		_instance._draftFront = sign.FrontFace;
		_instance._draftBack = sign.BackFace;
		_instance._editingBack = sign.IsFlagSign && startOnBackFace;
		_instance._modalRoot.SetActive(true);
		_instance._modalRoot.transform.SetAsLastSibling();
		_instance.EnsureIconTilesUpToDate();
		if (_instance._iconSearchInput != null) {
			_instance._iconSearchInput.SetTextWithoutNotify(string.Empty);
			_instance.ApplyIconSearchFilter(string.Empty);
		}
		_instance.SyncUiFromDraft();
		_instance.AcquireModalInput();
	}

	/// <summary>
	/// Closes the modal and releases input focus.
	/// </summary>
	public static void Close() {
		if (_instance == null) return;
		_instance._target = null;
		if (_instance._modalRoot != null) {
			_instance._modalRoot.SetActive(false);
		}
		_instance.ReleaseModalInput();
	}

	/// <summary>
	/// Closes the modal, destroys cached arrow dropdown sprites, and destroys the persistent UI instance on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		Close();
		if (_cachedArrowOptions != null) {
			HashSet<Sprite> destroyed = new();
			foreach (var (_, sprite) in _cachedArrowOptions) {
				if (sprite != null && destroyed.Add(sprite)) {
					Destroy(sprite);
				}
			}
			_cachedArrowOptions = null;
		}
		if (_blankArrowTexture != null) {
			Destroy(_blankArrowTexture);
			_blankArrowTexture = null;
		}
		if (_instance != null) {
			SignPickerUI inst = _instance;
			_instance = null;
			if (inst._modalRoot != null) Destroy(inst._modalRoot);
			Destroy(inst.gameObject);
		}
	}

	/// <summary>
	/// Closes the modal if the target sign is destroyed while the picker is open.
	/// </summary>
	protected override void Update() {
		if (IsModalInputAcquired && (_target == null || !_target.OwnerStructure.IsAlive())) {
			Close();
			return;
		}
		base.Update();
	}

	private static void EnsureInstance() {
		if (_instance != null) return;
		GameObject go = new GameObject("Signage_SignPickerUI");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<SignPickerUI>();
		_instance.BuildUi();
	}

	private static List<(string label, Sprite icon)> GetArrowDropdownOptions() {
		if (_cachedArrowOptions != null) return _cachedArrowOptions;

		_blankArrowTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
		_blankArrowTexture.SetPixel(0, 0, Color.clear);
		_blankArrowTexture.Apply(false, true);
		Sprite blankSprite = Sprite.Create(_blankArrowTexture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f));

		_cachedArrowOptions = new List<(string, Sprite)>(ArrowLabels.Length);
		for (int i = 0; i < ArrowLabels.Length; i++) {
			ArrowDirection dir = (ArrowDirection)i;
			Texture2D tex = dir != ArrowDirection.None ? IconRegistry.GetArrowTexture(dir) : null;
			Sprite sprite = tex != null
				? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f))
				: blankSprite;
			_cachedArrowOptions.Add((ArrowLabels[i], sprite));
		}
		return _cachedArrowOptions;
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_SignPickerModal", 560f, 520f, autoFitHeight: true);
		_modalRoot = root;
		_panelRt = panel;

		_titleLabel = ModalBuilder.CreateHeader(panel, "SIGN");
		BuildFlagControls(panel);
		BuildTextSection(panel);
		BuildArrowSection(panel);
		BuildIconSection(panel);
		BuildBadgeSection(panel);
		ModalBuilder.CreateCancelConfirmFooter(panel, Close, ApplyAndClose);

		_modalRoot.SetActive(false);
	}

	private void BuildFlagControls(Transform panel) {
		_flagTabBar = ButtonBuilder.CreateTabBar(panel, "FlagTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(_flagTabBar.transform, "Front", () => SwitchFace(false));
		_backTabBtn = ButtonBuilder.CreateTab(_flagTabBar.transform, "Back", () => SwitchFace(true));

		_flagControlsRow = ModalBuilder.CreateRow(panel, "FlagControls", 30f, 8f);
		_enableCheckbox = ButtonBuilder.CreateCheckbox(_flagControlsRow.transform, "Show Face", OnEnableCheckboxChanged);
		UiPrimitives.AddFlexSpacer(_flagControlsRow.transform);
		_copyOtherFaceBtn = ButtonBuilder.Create(_flagControlsRow.transform, "Copy Back", CopyOtherFace, height: 28f, width: 124f);
		_copyOtherFaceLabel = _copyOtherFaceBtn.GetComponentInChildren<TextMeshProUGUI>();

		_disabledNotice = ModalBuilder.CreateRecessedBox(panel, "DisabledNotice", 52f, flexibleHeight: false);
		ModalBuilder.CreateOverlayLabel(_disabledNotice.transform, "Face hidden.", paddingX: 12f, paddingY: 4f);
	}

	private void BuildTextSection(Transform panel) {
		_textSection = ModalBuilder.CreateSection(panel, "TextSection");
		_textInput = InputFieldBuilder.Create(_textSection.transform, "Sign text", 128, height: 88f, multiLine: true);
		_textInput.onValueChanged.AddListener(val => {
			SignFaceState f = GetCurrentDraft();
			f.Text = val ?? string.Empty;
			SetCurrentDraft(f);
		});
	}

	private void BuildArrowSection(Transform panel) {
		_arrowSection = ModalBuilder.CreateSection(panel, "ArrowSection");
		_arrowDropdown = DropdownBuilder.Create(_arrowSection.transform, GetArrowDropdownOptions(), idx => {
			SignFaceState f = GetCurrentDraft();
			f.Arrow = (ArrowDirection)idx;
			SetCurrentDraft(f);
		}, 34f);
	}

	private void BuildIconSection(Transform panel) {
		_iconSection = ModalBuilder.CreateSection(panel, "IconSection");
		_iconSearchInput = InputFieldBuilder.Create(_iconSection.transform, "Search", 48, height: 32f, multiLine: false);
		InputFieldBuilder.AttachSearchIcon(_iconSearchInput);
		_iconSearchInput.onValueChanged.AddListener(ApplyIconSearchFilter);

		var (_, iconContent, _) = ScrollAreaBuilder.Create(_iconSection.transform, 184f, useGrid: true, cellSize: new Vector2(73f, 54f), columns: 6);
		_iconContent = iconContent;
		AddIconTile(iconContent, string.Empty);
		AddIconTile(iconContent, IconRegistry.CircleKey);
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (string.IsNullOrEmpty(key) || key == IconRegistry.CircleKey) continue;
			AddIconTile(iconContent, key);
		}
		_builtCustomIconCount = IconRegistry.TotalIconCount;
	}

	private void EnsureIconTilesUpToDate() {
		if (_iconContent == null || _builtCustomIconCount == IconRegistry.TotalIconCount) return;
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (!string.IsNullOrEmpty(key) && !_iconButtons.ContainsKey(key)) {
				AddIconTile(_iconContent, key);
			}
		}
		_builtCustomIconCount = IconRegistry.TotalIconCount;
	}

	private void AddIconTile(Transform iconContent, string iconKey) {
		string captured = iconKey ?? string.Empty;
		Texture2D tex = IconRegistry.GetPickerThumbnail(captured);
		Button tile = TileBuilder.CreateIcon(iconContent, tex, string.IsNullOrEmpty(captured) ? "None" : IconRegistry.GetDisplayLabel(captured), () => {
			SignFaceState f = GetCurrentDraft();
			f.IconKey = captured;
			if (captured == IconRegistry.CircleKey) {
				if (!TransitPalette.IsValid(f.BadgeColorIndex)) f.BadgeColorIndex = TransitPalette.DefaultIndex;
			} else {
				f.BadgeColorIndex = -1;
			}
			SetCurrentDraft(f);
			SyncSelectionHighlights();
			LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
		});
		_iconButtons[captured] = tile;
	}

	private void BuildBadgeSection(Transform panel) {
		_badgeSection = ModalBuilder.CreateSection(panel, "LineBadgeSection");
		_badgeHeader = ModalBuilder.CreateSectionHeader(_badgeSection.transform, "Circle Label");

		_stationCircleRow = ModalBuilder.CreateRow(_badgeSection.transform, "StationCircleRow", 34f, 10f);
		_stationCircleCheckbox = ButtonBuilder.CreateCheckbox(_stationCircleRow.transform, "Show Circle", enabled => {
			SignFaceState f = GetCurrentDraft();
			f.IconKey = enabled ? IconRegistry.CircleKey : string.Empty;
			SetCurrentDraft(f);
			SyncSelectionHighlights();
			LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
		});
		_stationCircleCodeInput = InputFieldBuilder.Create(_stationCircleRow.transform, "Code", 3, height: 32f, multiLine: false);
		_stationCircleCodeInput.onValueChanged.AddListener(val => {
			SignFaceState f = GetCurrentDraft();
			SignFaceState.SplitStationBadgeCode(f.BadgeCode, out _, out string lineLabel);
			f.BadgeCode = SignFaceState.PackStationBadgeCode(val, lineLabel);
			SetCurrentDraft(f);
		});
		_stationCircleRow.SetActive(false);

		_badgeCodeInput = InputFieldBuilder.Create(_badgeSection.transform, "Label", 64, height: 34f, multiLine: false);
		_badgeCodeInput.onValueChanged.AddListener(val => {
			SignFaceState f = GetCurrentDraft();
			string clean = val ?? string.Empty;
			if (_target != null && _target.IsStationSign) {
				SignFaceState.SplitStationBadgeCode(f.BadgeCode, out string circleCode, out _);
				f.BadgeCode = SignFaceState.PackStationBadgeCode(circleCode, clean);
			} else {
				if (clean.Length > 3) {
					clean = clean.Substring(0, 3);
					_badgeCodeInput.SetTextWithoutNotify(clean);
				}
				f.BadgeCode = clean;
			}
			SetCurrentDraft(f);
		});

		GameObject swatchRow = ModalBuilder.CreateRow(_badgeSection.transform, "BadgeSwatchRow", 28f, 5f);
		for (int i = 0; i < TransitPalette.SelectableCount; i++) {
			int capturedIdx = i;
			Image border = ButtonBuilder.CreateColorSwatch(swatchRow.transform, TransitPalette.GetColor(i), () => {
				SignFaceState f = GetCurrentDraft();
				f.BadgeColorIndex = capturedIdx;
				SetCurrentDraft(f);
				SyncSelectionHighlights();
			});
			_badgeSwatches.Add((capturedIdx, border));
		}
	}

	private SignFaceState GetCurrentDraft() => _editingBack ? _draftBack : _draftFront;

	private void SetCurrentDraft(SignFaceState state) {
		if (_editingBack) _draftBack = state;
		else _draftFront = state;
	}

	private void SwitchFace(bool back) {
		_editingBack = back;
		SyncUiFromDraft();
	}

	private void CopyOtherFace() {
		if (_editingBack) {
			_draftBack = _draftFront.Mirrored();
		} else {
			_draftFront = _draftBack.Mirrored();
		}
		SyncUiFromDraft();
	}

	private void OnEnableCheckboxChanged(bool enabled) {
		SignFaceState f = GetCurrentDraft();
		f.Enabled = enabled;
		SetCurrentDraft(f);
		SyncUiFromDraft();
	}

	private void ApplyIconSearchFilter(string query) {
		string trimmed = (query ?? string.Empty).Trim();
		string[] tokens = string.IsNullOrEmpty(trimmed)
			? Array.Empty<string>()
			: trimmed.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

		foreach (var kv in _iconButtons) {
			if (tokens.Length == 0) {
				kv.Value.gameObject.SetActive(true);
				continue;
			}
			if (string.IsNullOrEmpty(kv.Key)) {
				kv.Value.gameObject.SetActive(false);
				continue;
			}

			string haystack = $"{IconRegistry.GetDisplayLabel(kv.Key).ToLowerInvariant()} {IconRegistry.GetSearchText(kv.Key)}";
			bool allMatch = true;
			for (int i = 0; i < tokens.Length; i++) {
				if (haystack.IndexOf(tokens[i], StringComparison.Ordinal) < 0) {
					allMatch = false;
					break;
				}
			}
			kv.Value.gameObject.SetActive(allMatch);
		}
	}

	private void ApplyAndClose() {
		if (_target != null && _target.OwnerStructure.IsAlive()) {
			_target.ApplyConfig(_draftFront, _draftBack, broadcast: true);
		}
		Close();
	}

	private void SyncUiFromDraft() {
		if (_target == null) return;

		string ownerName = _target.OwnerStructure?.DisplayName;
		_titleLabel.text = !string.IsNullOrEmpty(ownerName)
			? ownerName.ToUpperInvariant()
			: "SIGN";

		bool isFlag = _target.IsFlagSign;
		_flagTabBar.SetActive(isFlag);
		_flagControlsRow.SetActive(isFlag);

		if (isFlag) {
			ButtonBuilder.SetTabActive(_frontTabBtn, !_editingBack);
			ButtonBuilder.SetTabActive(_backTabBtn, _editingBack);
		}

		SignFaceState face = GetCurrentDraft();
		if (!isFlag) {
			face.Enabled = true;
			SetCurrentDraft(face);
		}

		if (isFlag) {
			_enableCheckbox.SetIsOnWithoutNotify(face.Enabled);
			if (_copyOtherFaceLabel != null) {
				_copyOtherFaceLabel.text = _editingBack ? "Copy Front" : "Copy Back";
			}
		}

		bool isStation = _target.IsStationSign;
		bool showIconGrid = face.Enabled && (_target.IsIconSign || _target.IsStripLabel);
		bool showArrow = face.Enabled && (_target.LayoutMode == SignLayoutMode.IconArrow2x1 || _target.IsStripLabel);
		bool showText = face.Enabled && _target.LayoutMode != SignLayoutMode.Icon1x1;

		_disabledNotice.SetActive(!face.Enabled);
		_textSection.SetActive(showText);
		_arrowSection.SetActive(showArrow);
		_iconSection.SetActive(showIconGrid);

		InputFieldBuilder.SetPlaceholder(_textInput, isStation ? "Station name" : "Sign text");
		if (_badgeCodeInput != null) {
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

		_textInput.SetTextWithoutNotify(face.Text ?? string.Empty);
		_textInput.ForceLabelUpdate();
		_arrowDropdown.SetValueWithoutNotify((int)face.Arrow);
		_arrowDropdown.RefreshShownValue();
		DropdownBuilder.SyncCaptionIcon(_arrowDropdown);

		SyncSelectionHighlights();
		LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
	}

	private void SyncSelectionHighlights() {
		SignFaceState face = GetCurrentDraft();
		bool isStation = _target != null && _target.IsStationSign;
		bool circlePicked = face.IsCircleIcon || face.HasLineBadge;
		bool showBadgeControls = face.Enabled && (isStation || circlePicked);
		_badgeSection.SetActive(showBadgeControls);

		int activeBadge = (isStation || circlePicked) && !TransitPalette.IsValid(face.BadgeColorIndex)
			? TransitPalette.DefaultIndex
			: face.BadgeColorIndex;

		if (_badgeHeader != null) {
			_badgeHeader.gameObject.SetActive(!isStation);
			_badgeHeader.text = "CIRCLE LABEL";
		}
		if (_stationCircleRow != null) {
			_stationCircleRow.SetActive(isStation && face.Enabled);
		}
		if (_stationCircleCodeInput != null) {
			_stationCircleCodeInput.gameObject.SetActive(isStation && face.IsCircleIcon);
		}
		if (_badgeCodeInput != null) {
			_badgeCodeInput.gameObject.SetActive(showBadgeControls);
		}
		foreach (var (idx, border) in _badgeSwatches) {
			border.color = idx == activeBadge ? UiTheme.AccentOrange : UiTheme.SwatchBorder;
		}

		string highlightedIcon = circlePicked ? IconRegistry.CircleKey : (face.IconKey ?? string.Empty);
		foreach (var kv in _iconButtons) {
			TileBuilder.SetSelected(kv.Value, string.Equals(kv.Key, highlightedIcon, StringComparison.Ordinal));
		}
	}
}
