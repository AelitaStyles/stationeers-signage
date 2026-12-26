// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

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
	/// <inheritdoc />
	protected override void OnEscapePressed() => Close();

	private static SignPickerUI _instance;

	private SignController _target;
	private bool _editingBack;
	private SignFaceState _draftFront;
	private SignFaceState _draftBack;

	private GameObject _modalRoot;
	private RectTransform _panelRt;
	private TextMeshProUGUI _titleLabel;
	private SignPickerFlagBar _flagBar;
	private SignPickerTextArrowSection _textArrowSection;
	private SignPickerIconSection _iconSection;
	private SignPickerBadgeSection _badgeSection;
	private SignPickerScaleBar _scaleBar;
	private Button _confirmBtn;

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
		_instance._iconSection.EnsureUpToDate();
		_instance._iconSection.ResetSearch();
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
		SignArrowDropdownCache.Shutdown();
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
		GameObject go = new("Signage_SignPickerUI");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<SignPickerUI>();
		_instance.BuildUi();
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_SignPickerModal", 560f, 520f, autoFitHeight: true);
		_modalRoot = root;
		_panelRt = panel;

		_titleLabel = ModalBuilder.CreateHeader(panel, "SIGN");
		_flagBar = new SignPickerFlagBar(SwitchFace, OnEnableCheckboxChanged, CopyOtherFace);
		_flagBar.Build(panel);

		_textArrowSection = new SignPickerTextArrowSection(GetCurrentDraft, OnDraftChanged);
		_textArrowSection.Build(panel);

		_iconSection = new SignPickerIconSection(OnIconSelected);
		_iconSection.Build(panel);

		_badgeSection = new SignPickerBadgeSection(
			GetCurrentDraft,
			OnDraftChanged,
			() => _target != null && _target.IsStationSign,
			SyncSelectionHighlights,
			() => LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt)
		);
		_badgeSection.Build(panel);

		_scaleBar = new SignPickerScaleBar();
		_scaleBar.Build(panel);

		_confirmBtn = ModalBuilder.CreateCancelConfirmFooter(panel, Close, ApplyAndClose);
		_modalRoot.SetActive(false);
	}

	private void OnIconSelected(string iconKey) {
		SignFaceState f = GetCurrentDraft();
		f.IconKey = iconKey;
		if (iconKey == IconRegistry.CircleKey) {
			if (!TransitPalette.IsValid(f.BadgeColorIndex)) f.BadgeColorIndex = TransitPalette.DefaultIndex;
		} else {
			f.BadgeColorIndex = -1;
		}
		SetCurrentDraft(f);
		SyncSelectionHighlights();
		UpdateConfirmInteractable();
		LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
	}

	private void OnDraftChanged(SignFaceState state) {
		SetCurrentDraft(state);
		UpdateConfirmInteractable();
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
			SignBorderStyle existingBorder = _draftBack.BorderStyle;
			_draftBack = _draftFront.Mirrored();
			_draftBack.BorderStyle = existingBorder;
		} else {
			SignBorderStyle existingBorder = _draftFront.BorderStyle;
			_draftFront = _draftBack.Mirrored();
			_draftFront.BorderStyle = existingBorder;
		}
		SyncUiFromDraft();
	}

	private void OnEnableCheckboxChanged(bool enabled) {
		SignFaceState f = GetCurrentDraft();
		f.Enabled = enabled;
		SetCurrentDraft(f);
		SyncUiFromDraft();
	}

	private void ApplyAndClose() {
		if (_target != null && _target.OwnerStructure.IsAlive()) {
			// Preserve live border styles in case tape was applied or removed while the picker was open.
			_draftFront.BorderStyle = _target.FrontFace.BorderStyle;
			_draftBack.BorderStyle = _target.BackFace.BorderStyle;
			_scaleBar.ApplyToTarget(_target);
			_target.ApplyConfig(_draftFront, _draftBack, broadcast: true);
		}
		Close();
	}

	private void SyncUiFromDraft() {
		if (_target == null) return;

		string ownerName = _target.OwnerStructure != null ? _target.OwnerStructure.DisplayName : null;
		_titleLabel.text = !string.IsNullOrEmpty(ownerName) ? ownerName.ToUpperInvariant() : "SIGN";

		SignFaceState face = SyncFlagControls();
		SyncSectionVisibility(face);
		SyncFieldValues(face);
		_scaleBar.SyncForTarget(_target);
		SyncSelectionHighlights();
		UpdateConfirmInteractable();
		LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
	}

	private void UpdateConfirmInteractable() {
		if (_confirmBtn == null || _target == null) return;
		_confirmBtn.interactable = SignPickerScaleBar.CanConfirm(_target, _draftFront);
	}

	private SignFaceState SyncFlagControls() {
		bool isFlag = _target.IsFlagSign;
		SignFaceState face = GetCurrentDraft();
		if (!isFlag) {
			face.Enabled = true;
			SetCurrentDraft(face);
		}
		_flagBar.Sync(isFlag, _editingBack, face.Enabled);
		return face;
	}

	private void SyncSectionVisibility(SignFaceState face) {
		bool showIconGrid = face.Enabled && (_target.IsIconSign || _target.IsStripLabel || _target.IsIconArrowDecal || _target.IsIconDecal);
		bool showArrow = face.Enabled && (_target.LayoutMode == SignLayoutMode.IconArrow2x1 || _target.IsStripLabel || _target.IsIconArrowDecal);
		bool showText = face.Enabled && _target.LayoutMode != SignLayoutMode.Icon1x1 && !_target.IsIconDecal;

		_textArrowSection.SetVisibility(showText, showArrow);
		_iconSection.SetVisible(showIconGrid);
	}

	private void SyncFieldValues(SignFaceState face) {
		bool isStation = _target.IsStationSign;
		_badgeSection.SyncInputsFromDraft(face, isStation);
		_textArrowSection.SyncValues(face, isStation);
	}

	private void SyncSelectionHighlights() {
		SignFaceState face = GetCurrentDraft();
		bool isStation = _target != null && _target.IsStationSign;
		_badgeSection.SyncHighlights(face, isStation);
		_iconSection.SyncHighlight(face);
	}
}

/// <summary>Manages the Front/Back flag tab bar, enable checkbox, copy button, and hidden-face notice.</summary>
internal sealed class SignPickerFlagBar {
	private readonly System.Action<bool> _onSwitchFace;
	private readonly System.Action<bool> _onEnableChanged;
	private readonly System.Action _onCopyOtherFace;

	private GameObject _flagTabBar;
	private Button _frontTabBtn;
	private Button _backTabBtn;
	private GameObject _flagControlsRow;
	private Toggle _enableCheckbox;
	private TextMeshProUGUI _copyOtherFaceLabel;
	private GameObject _disabledNotice;

	public SignPickerFlagBar(System.Action<bool> onSwitchFace, System.Action<bool> onEnableChanged, System.Action onCopyOtherFace) {
		_onSwitchFace = onSwitchFace;
		_onEnableChanged = onEnableChanged;
		_onCopyOtherFace = onCopyOtherFace;
	}

	/// <summary>Builds the Front/Back flag tab bar, face toggle, copy button, and hidden-face notice.</summary>
	public void Build(Transform panel) {
		_flagTabBar = ButtonBuilder.CreateTabBar(panel, "FlagTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(_flagTabBar.transform, "Front", () => _onSwitchFace(false));
		_backTabBtn = ButtonBuilder.CreateTab(_flagTabBar.transform, "Back", () => _onSwitchFace(true));

		_flagControlsRow = ModalBuilder.CreateRow(panel, "FlagControls", 30f, 8f);
		_enableCheckbox = ButtonBuilder.CreateCheckbox(_flagControlsRow.transform, "Show Face", _onEnableChanged);
		UiPrimitives.AddFlexSpacer(_flagControlsRow.transform);
		Button copyBtn = ButtonBuilder.Create(_flagControlsRow.transform, "Copy Back", _onCopyOtherFace, height: 28f, width: 124f);
		_copyOtherFaceLabel = copyBtn.GetComponentInChildren<TextMeshProUGUI>();

		_disabledNotice = ModalBuilder.CreateRecessedBox(panel, "DisabledNotice", 52f, flexibleHeight: false);
		ModalBuilder.CreateOverlayLabel(_disabledNotice.transform, "Face hidden.", paddingX: 12f, paddingY: 4f);
	}

	/// <summary>Synchronises flag tab selection, enable toggle, and copy label to the active draft face.</summary>
	public void Sync(bool isFlag, bool editingBack, bool faceEnabled) {
		_flagTabBar.SetActive(isFlag);
		_flagControlsRow.SetActive(isFlag);
		_disabledNotice.SetActive(!faceEnabled);
		if (!isFlag) return;

		ButtonBuilder.SetTabActive(_frontTabBtn, !editingBack);
		ButtonBuilder.SetTabActive(_backTabBtn, editingBack);
		_enableCheckbox.SetIsOnWithoutNotify(faceEnabled);
		if (_copyOtherFaceLabel != null) {
			_copyOtherFaceLabel.text = editingBack ? "Copy Front" : "Copy Back";
		}
	}
}

/// <summary>Manages the sign text input and direction arrow dropdown sections in <see cref="SignPickerUI"/>.</summary>
internal sealed class SignPickerTextArrowSection {
	private readonly System.Func<SignFaceState> _getDraft;
	private readonly System.Action<SignFaceState> _setDraft;

	private GameObject _textSection;
	private TMP_InputField _textInput;
	private GameObject _arrowSection;
	private TMP_Dropdown _arrowDropdown;

	public SignPickerTextArrowSection(System.Func<SignFaceState> getDraft, System.Action<SignFaceState> setDraft) {
		_getDraft = getDraft;
		_setDraft = setDraft;
	}

	/// <summary>Builds the multi-line sign text input and direction arrow dropdown inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_textSection = ModalBuilder.CreateSection(panel, "TextSection");
		_textInput = InputFieldBuilder.Create(_textSection.transform, "Sign text", 128, height: 88f, multiLine: true);
		_textInput.onValueChanged.AddListener(val => {
			SignFaceState f = _getDraft();
			f.Text = val ?? string.Empty;
			_setDraft(f);
		});

		_arrowSection = ModalBuilder.CreateSection(panel, "ArrowSection");
		_arrowDropdown = DropdownBuilder.Create(_arrowSection.transform, SignArrowDropdownCache.GetOptions(), idx => {
			SignFaceState f = _getDraft();
			f.Arrow = (ArrowDirection)idx;
			_setDraft(f);
		}, 34f);
	}

	/// <summary>Shows or hides the text input and arrow dropdown sections.</summary>
	public void SetVisibility(bool showText, bool showArrow) {
		_textSection.SetActive(showText);
		_arrowSection.SetActive(showArrow);
	}

	/// <summary>Populates the text field and arrow dropdown from <paramref name="face"/>.</summary>
	public void SyncValues(SignFaceState face, bool isStation) {
		InputFieldBuilder.SetPlaceholder(_textInput, isStation ? "Station name" : "Sign text");
		_textInput.SetTextWithoutNotify(face.Text ?? string.Empty);
		_textInput.ForceLabelUpdate();
		_arrowDropdown.SetValueWithoutNotify((int)face.Arrow);
		_arrowDropdown.RefreshShownValue();
		DropdownBuilder.SyncCaptionIcon(_arrowDropdown);
	}
}

/// <summary>Manages the decal aspect-ratio dropdown and scale slider rows inside <see cref="SignPickerUI"/>.</summary>
internal sealed class SignPickerScaleBar {
	private static readonly (string label, Sprite icon)[] AspectOptions = {
		("1x1", null),
		("1x2", null),
		("1x3", null)
	};

	private GameObject _ratioRow;
	private TMP_Dropdown _ratioDropdown;
	private GameObject _row;
	private Slider _slider;
	private TextMeshProUGUI _valueLabel;

	public float SelectedScale { get; private set; } = 1f;
	public SignDecalAspect SelectedAspect { get; private set; } = SignDecalAspect.Ratio1x2;

	/// <summary>Builds the decal aspect-ratio dropdown and scale slider rows inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		BuildRatioRow(panel);
		BuildScaleRow(panel);
	}

	private void BuildRatioRow(Transform panel) {
		_ratioRow = ModalBuilder.CreateRow(panel, "DecalRatioRow", 32f, 12f);
		TextMeshProUGUI ratioLbl = ModalBuilder.CreateSectionHeader(_ratioRow.transform, "Ratio");
		LayoutElement labelLe = ratioLbl.gameObject.GetComponent<LayoutElement>();
		labelLe.preferredWidth = 64f;
		labelLe.flexibleWidth = 0f;

		_ratioDropdown = DropdownBuilder.Create(_ratioRow.transform, AspectOptions, idx => {
			SelectedAspect = idx switch {
				0 => SignDecalAspect.Ratio1x1,
				2 => SignDecalAspect.Ratio1x3,
				_ => SignDecalAspect.Ratio1x2
			};
		}, height: 30f);
		LayoutElement ddLe = _ratioDropdown.gameObject.GetComponent<LayoutElement>() ?? _ratioDropdown.gameObject.AddComponent<LayoutElement>();
		ddLe.flexibleWidth = 1f;
		_ratioRow.SetActive(false);
	}

	private void BuildScaleRow(Transform panel) {
		_row = ModalBuilder.CreateRow(panel, "DecalScaleRow", 30f, 12f);
		TextMeshProUGUI scaleLbl = ModalBuilder.CreateSectionHeader(_row.transform, "Scale");
		LayoutElement le = scaleLbl.gameObject.GetComponent<LayoutElement>();
		le.preferredWidth = 64f;
		le.flexibleWidth = 0f;

		var (slider, valLabel) = SliderBuilder.Create(
			_row.transform,
			SignSerialization.MinDecalScale,
			SignSerialization.MaxDecalScale,
			1.0f,
			val => {
				SelectedScale = Mathf.Round(val * 20f) / 20f;
				if (_valueLabel != null) _valueLabel.text = FormatScale(SelectedScale);
			},
			FormatScale,
			height: 28f,
			valuePillWidth: 62f
		);
		_slider = slider;
		_valueLabel = valLabel;
		_row.SetActive(false);
	}

	/// <summary>Synchronises ratio dropdown and scale slider visibility and values from <paramref name="sign"/>.</summary>
	public void SyncForTarget(SignController sign) {
		bool isDecal = sign != null && sign.IsDecal;
		bool showRatio = isDecal && !sign.IsIconDecal;
		SelectedScale = isDecal ? SignSerialization.ClampDecalScale(sign.DecalScale) : 1f;
		SelectedAspect = isDecal ? SignSerialization.SanitizeDecalAspect(sign, (int)sign.DecalAspect) : SignDecalAspect.Ratio1x2;

		_ratioRow.SetActive(showRatio);
		if (showRatio && _ratioDropdown != null) {
			_ratioDropdown.SetValueWithoutNotify((int)SelectedAspect);
			_ratioDropdown.RefreshShownValue();
		}

		_row.SetActive(isDecal);
		if (isDecal && _slider != null) {
			_slider.SetValueWithoutNotify(SelectedScale);
			if (_valueLabel != null) _valueLabel.text = FormatScale(SelectedScale);
		}
	}

	/// <summary>Applies the selected scale and aspect ratio to <paramref name="sign"/> when it is a decal.</summary>
	public void ApplyToTarget(SignController sign) {
		if (sign == null || !sign.IsDecal) return;
		sign.DecalScale = SelectedScale;
		sign.DecalAspect = sign.IsIconDecal ? SignDecalAspect.Ratio1x1 : SelectedAspect;
	}

	/// <summary>Returns <c>true</c> when <paramref name="sign"/> can be confirmed with <paramref name="frontFace"/>.</summary>
	public static bool CanConfirm(SignController sign, SignFaceState frontFace) =>
		!sign.IsDecal || SignSerialization.HasVisibleFaceContent(frontFace);

	private static string FormatScale(float scale) => $"{Mathf.Round(scale * 20f) / 20f:0.00}x";
}
