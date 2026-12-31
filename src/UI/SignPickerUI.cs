// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Icons;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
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

	private static readonly SingletonModalHost<SignPickerUI> Host = new("Signage_SignPickerUI");

	private readonly OwnedUnityResourceBag _resources = new();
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
		if (sign == null) return;
		SignPickerUI inst = EnsureInstance();
		if (inst == null) return;
		inst._target = sign;
		inst._draftFront = sign.FrontFace;
		inst._draftBack = sign.BackFace;
		inst._editingBack = sign.IsFlagSign && startOnBackFace;
		inst._modalRoot.SetActive(true);
		inst._modalRoot.transform.SetAsLastSibling();
		inst._iconSection.EnsureUpToDate();
		inst._iconSection.ResetSearch();
		inst.SyncUiFromDraft();
		inst.AcquireModalInput();
	}

	/// <summary>
	/// Closes the modal and releases input focus.
	/// </summary>
	public static void Close() => Host.Current?.CloseModal();

	/// <inheritdoc />
	public override void CloseModal() {
		_target = null;
		if (_modalRoot != null) {
			_modalRoot.SetActive(false);
		}
		ReleaseModalInput();
	}

	/// <summary>
	/// Closes the modal, destroys cached arrow dropdown sprites, and destroys the persistent UI instance on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		SignArrowDropdownCache.Shutdown();
		Host.Reset();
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

	protected override void OnDestroy() {
		base.OnDestroy();
		_resources.DestroyAll();
		Host.NotifyDestroyed(this);
	}

	private static SignPickerUI EnsureInstance() {
		bool created = Host.Current == null;
		SignPickerUI inst = Host.GetOrCreate();
		if (inst != null && created) {
			inst.BuildUi();
		}
		return inst;
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_SignPickerModal", 560f, 520f, autoFitHeight: true);
		_modalRoot = _resources.Track(root);
		_panelRt = panel;

		_titleLabel = ModalBuilder.CreateHeader(panel, "SIGN");
		_flagBar = new SignPickerFlagBar(SwitchFace, OnEnableCheckboxChanged, CopyOtherFace, SwitchToPicturePicker);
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

	private void SwitchToPicturePicker() {
		SignController target = _target;
		if (target == null || !target.IsBanner) return;
		Close();
		SignPickerFlagBar.OpenPicturePicker(target);
	}

	private void ApplyAndClose() {
		if (_target != null && _target.OwnerStructure.IsAlive()) {
			// Preserve live border styles in case tape was applied or removed while the picker was open.
			_draftFront.BorderStyle = _target.FrontFace.BorderStyle;
			_draftBack.BorderStyle = _target.BackFace.BorderStyle;
			_scaleBar.ApplyToTarget(_target);
			if (_target.IsBanner) {
				_target.ClearPictureFace(broadcast: false);
			}
			_target.ApplyConfig(_draftFront, _draftBack, broadcast: true);
			if (!_target.IsBanner) {
				SignPickerScaleBar.SyncStrippedOwnerName(_target, _draftFront, _draftBack);
			}
		}
		Close();
	}

	private void SyncUiFromDraft() {
		if (_target == null) return;

		_titleLabel.text = SignPickerScaleBar.ResolvePickerTitle(_target);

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
		_flagBar.Sync(isFlag, _target.IsBanner, _editingBack, face.Enabled);
		return face;
	}

	private void SyncSectionVisibility(SignFaceState face) {
		bool showIconGrid = face.Enabled && !_target.IsStationSign;
		bool showArrow = face.Enabled && _target.AllowsArrows;
		bool showText = face.Enabled;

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

/// <summary>Shared mode-switch tab bar between Sign (Colour / Icon / Text) and Picture pickers for Banner structures.</summary>
internal sealed class BannerModeTabBar {
	private readonly bool _isPictureActive;
	private readonly System.Action _onSwitch;

	private GameObject _root;
	private Button _signTabBtn;
	private Button _pictureTabBtn;

	public BannerModeTabBar(bool isPictureActive, System.Action onSwitch) {
		_isPictureActive = isPictureActive;
		_onSwitch = onSwitch;
	}

	/// <summary>Builds the two-tab mode switcher row inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_root = ButtonBuilder.CreateTabBar(panel, "BannerModeBar");
		_signTabBtn = ButtonBuilder.CreateTab(_root.transform, "Colour / Icon / Text", _isPictureActive ? _onSwitch : () => { });
		_pictureTabBtn = ButtonBuilder.CreateTab(_root.transform, "Picture", _isPictureActive ? () => { } : _onSwitch);
		_root.SetActive(false);
	}

	/// <summary>Shows or hides the banner mode switcher and highlights the active mode tab.</summary>
	public void SetVisible(bool visible) {
		if (_root == null) return;
		_root.SetActive(visible);
		if (!visible) return;
		ButtonBuilder.SetTabActive(_signTabBtn, !_isPictureActive);
		ButtonBuilder.SetTabActive(_pictureTabBtn, _isPictureActive);
	}

	/// <summary>Opens the Sign picker modal for <paramref name="banner"/>.</summary>
	public static void OpenSignPicker(SignController banner) => SignPickerUI.Open(banner);

	/// <summary>Opens the Picture picker modal for <paramref name="banner"/>.</summary>
	public static void OpenPicturePicker(SignController banner) => PicturePickerUI.OpenForSign(banner);
}

/// <summary>Manages the banner mode switcher, Front/Back flag tab bar, enable checkbox, copy button, and hidden-face notice.</summary>
internal sealed class SignPickerFlagBar {
	private readonly System.Action<bool> _onSwitchFace;
	private readonly System.Action<bool> _onEnableChanged;
	private readonly System.Action _onCopyOtherFace;
	private readonly BannerModeTabBar _bannerModeBar;

	private GameObject _flagTabBar;
	private Button _frontTabBtn;
	private Button _backTabBtn;
	private GameObject _flagControlsRow;
	private Toggle _enableCheckbox;
	private TextMeshProUGUI _copyOtherFaceLabel;
	private GameObject _disabledNotice;

	public SignPickerFlagBar(
		System.Action<bool> onSwitchFace,
		System.Action<bool> onEnableChanged,
		System.Action onCopyOtherFace,
		System.Action onSwitchToPicture
	) {
		_onSwitchFace = onSwitchFace;
		_onEnableChanged = onEnableChanged;
		_onCopyOtherFace = onCopyOtherFace;
		_bannerModeBar = new BannerModeTabBar(isPictureActive: false, onSwitch: onSwitchToPicture);
	}

	/// <summary>Opens the Picture picker modal for <paramref name="banner"/>.</summary>
	public static void OpenPicturePicker(SignController banner) => BannerModeTabBar.OpenPicturePicker(banner);

	/// <summary>Builds the banner mode bar, Front/Back flag tab bar, face toggle, copy button, and hidden-face notice.</summary>
	public void Build(Transform panel) {
		_bannerModeBar.Build(panel);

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

	/// <summary>Synchronises banner mode tabs, flag tab selection, enable toggle, and copy label to the active draft face.</summary>
	public void Sync(bool isFlag, bool isBanner, bool editingBack, bool faceEnabled) {
		_bannerModeBar.SetVisible(isBanner);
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
	private MarkdownLiveInput _liveMarkdown;
	private GameObject _arrowSection;
	private TMP_Dropdown _arrowDropdown;

	public SignPickerTextArrowSection(System.Func<SignFaceState> getDraft, System.Action<SignFaceState> setDraft) {
		_getDraft = getDraft;
		_setDraft = setDraft;
	}

	/// <summary>Builds the multi-line Markdown sign text input and direction arrow dropdown inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_textSection = ModalBuilder.CreateSection(panel, "TextSection");
		_textInput = InputFieldBuilder.Create(_textSection.transform, "Sign text", SignSerialization.MaxTextLength, height: 88f, multiLine: true);
		_liveMarkdown = _textInput.gameObject.AddComponent<MarkdownLiveInput>();
		_liveMarkdown.IsEnabled = true;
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
		_liveMarkdown?.ApplyFormatting();
		_arrowDropdown.SetValueWithoutNotify((int)face.Arrow);
		_arrowDropdown.RefreshShownValue();
		DropdownBuilder.SyncCaptionIcon(_arrowDropdown);
	}
}

/// <summary>Manages the decal scale slider row inside <see cref="SignPickerUI"/>.</summary>
internal sealed class SignPickerScaleBar {
	private GameObject _row;
	private Slider _slider;
	private TextMeshProUGUI _valueLabel;

	public float SelectedScale { get; private set; } = 1f;

	/// <summary>Builds the decal scale slider row inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) => BuildScaleRow(panel);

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

	/// <summary>Synchronises scale slider visibility and value from <paramref name="sign"/>.</summary>
	public void SyncForTarget(SignController sign) {
		bool isDecal = sign != null && sign.IsDecal;
		SelectedScale = isDecal ? SignSerialization.ClampDecalScale(sign.DecalScale) : 1f;

		_row.SetActive(isDecal);
		if (isDecal && _slider != null) {
			_slider.SetValueWithoutNotify(SelectedScale);
			if (_valueLabel != null) _valueLabel.text = FormatScale(SelectedScale);
		}
	}

	/// <summary>Applies the selected scale to <paramref name="sign"/> when it is a decal.</summary>
	public void ApplyToTarget(SignController sign) {
		if (sign == null || !sign.IsDecal) return;
		sign.DecalScale = SelectedScale;
	}

	/// <summary>Resolves the modal header title for <paramref name="sign"/>.</summary>
	public static string ResolvePickerTitle(SignController sign) {
		if (sign.IsBanner) return "BANNER";
		string ownerName = sign.OwnerStructure != null ? sign.OwnerStructure.DisplayName : null;
		return !string.IsNullOrEmpty(ownerName) ? ownerName.ToUpperInvariant() : "SIGN";
	}

	/// <summary>Returns <c>true</c> when <paramref name="sign"/> can be confirmed with <paramref name="frontFace"/>.</summary>
	public static bool CanConfirm(SignController sign, SignFaceState frontFace) =>
		!sign.IsDecal || SignSerialization.HasVisibleFaceContent(frontFace);

	/// <summary>Updates the owning structure's <c>CustomName</c> to a stripped plain-text summary of its label.</summary>
	public static void SyncStrippedOwnerName(SignController sign, SignFaceState front, SignFaceState back) {
		string primaryText = front.Text;
		if (string.IsNullOrWhiteSpace(primaryText) && sign.IsFlagSign) {
			primaryText = back.Text;
		}
		if (!string.IsNullOrWhiteSpace(primaryText)) {
			Patches.PlainSignTextPrompt.RenameThingStripped(sign.OwnerStructure, primaryText);
		}
	}

	private static string FormatScale(float scale) => $"{Mathf.Round(scale * 20f) / 20f:0.00}x";
}
