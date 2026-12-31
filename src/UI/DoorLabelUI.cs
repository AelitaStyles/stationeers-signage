// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Signage.Doors;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Modal opened with the Labeller on a two-sided door. Edits the front and back labels on separate
/// tabs, with a per-side dropdown choosing between Text, Icon, or Blank.
/// </summary>
public sealed class DoorLabelUI : ModalWindowBase {
	private static readonly string[] ModeLabels = { "Text", "Icon", "Blank" };

	protected override string InputStateKey => "SignageDoorLabel";
	/// <inheritdoc />
	protected override void OnEscapePressed() => Close();

	/// <inheritdoc />
	protected override void OnSubmitPressed() {
		if (_iconPicker != null && _iconPicker.IsSearchFocused) {
			return;
		}
		ApplyAndClose();
	}

	private static readonly SingletonModalHost<DoorLabelUI> Host = new("Signage_DoorLabelUI");

	private readonly OwnedUnityResourceBag _resources = new();
	private Door _target;
	private Labeller _labeller;
	private string _front = string.Empty;
	private string _back = string.Empty;
	private bool _editingBack;
	// True while both sides carry the same text, so editing the front also updates the back.
	private bool _linked;
	private DoorLabelKind _frontKind;
	private DoorLabelKind _backKind;
	private string _frontIconKey = string.Empty;
	private string _backIconKey = string.Empty;

	private GameObject _modalRoot;
	private RectTransform _panelRt;
	private TextMeshProUGUI _titleLabel;
	private Button _frontTabBtn;
	private Button _backTabBtn;
	private TMP_Dropdown _modeDropdown;
	private TMP_InputField _textInput;
	private MarkdownLiveInput _liveMarkdown;
	private DoorLabelIconPicker _iconPicker;

	/// <summary>Opens the editor, starting on the side of the door the player is looking at.</summary>
	public static void Open(Door door, Labeller labeller) {
		if (door == null || UiPrimitives.IsHeadless) return;
		DoorLabelUI inst = EnsureInstance();
		if (inst == null) return;

		DoorLabelState state = DoorSideLabels.Get(door);
		string front = DoorLabelCommitter.ResolveInitialFront(door, state);
		string back = state.Back ?? string.Empty;
		inst._target = door;
		inst._labeller = labeller;
		inst._front = front;
		inst._back = back.Length > 0 ? back : front;
		inst._linked = back.Length == 0 && state.FrontKind == DoorLabelKind.Text && state.BackKind == DoorLabelKind.Text;
		inst._frontKind = state.FrontKind;
		inst._backKind = state.BackKind;
		inst._frontIconKey = state.FrontIconKey ?? string.Empty;
		inst._backIconKey = state.BackIconKey ?? string.Empty;
		inst._editingBack = DoorLabelCommitter.IsViewingBackLabel(door);
		inst._modalRoot.SetActive(true);
		inst._modalRoot.transform.SetAsLastSibling();
		inst._iconPicker.EnsureUpToDate();
		inst._iconPicker.ResetSearch();
		inst.SyncUi();
		inst.AcquireModalInput();
		inst.FocusTextInput();
	}

	/// <summary>Closes the editor without applying changes.</summary>
	public static void Close() => Host.Current?.CloseModal();

	/// <inheritdoc />
	public override void CloseModal() {
		_target = null;
		_labeller = null;
		if (_modalRoot != null) {
			_modalRoot.SetActive(false);
		}
		ReleaseModalInput();
	}

	/// <summary>Closes the editor and destroys it on plugin teardown.</summary>
	internal static void Shutdown() => Host.Reset();

	/// <summary>Closes the editor if the door is removed while it is open.</summary>
	protected override void Update() {
		if (IsModalInputAcquired && !_target.IsAlive()) {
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

	private static DoorLabelUI EnsureInstance() {
		bool created = Host.Current == null;
		DoorLabelUI inst = Host.GetOrCreate();
		if (inst != null && created) {
			inst.BuildUi();
		}
		return inst;
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_DoorLabelModal", 560f, 360f, autoFitHeight: true);
		_modalRoot = _resources.Track(root);
		_panelRt = panel;

		_titleLabel = ModalBuilder.CreateHeader(panel, "DOOR");

		GameObject tabBar = ButtonBuilder.CreateTabBar(panel, "SideTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(tabBar.transform, "Front", () => SwitchSide(false));
		_backTabBtn = ButtonBuilder.CreateTab(tabBar.transform, "Back", () => SwitchSide(true));

		_modeDropdown = DoorLabelModalLayout.CreateModeDropdown(panel, ModeLabels, OnModeChanged);

		(_textInput, _liveMarkdown) = DoorLabelModalLayout.CreateTextInput(panel, OnTextChanged);

		_iconPicker = new DoorLabelIconPicker(OnIconSelected);
		_iconPicker.Build(panel);

		ModalBuilder.CreateCancelConfirmFooter(panel, Close, ApplyAndClose);
		_modalRoot.SetActive(false);
	}

	private void OnIconSelected(string key) {
		if (_editingBack) _backIconKey = key;
		else _frontIconKey = key;
		_iconPicker.SyncSelection(key);
	}

	private void SwitchSide(bool back) {
		_editingBack = back;
		SyncUi();
		FocusTextInput();
	}

	private void OnModeChanged(int index) {
		DoorLabelKind kind = (DoorLabelKind)Mathf.Clamp(index, 0, (int)DoorLabelKind.Blank);
		if (_editingBack) {
			_backKind = kind;
			_linked = false;
			if (kind == DoorLabelKind.Icon && string.IsNullOrEmpty(_backIconKey)) {
				_backIconKey = DoorLabelIconPicker.FirstSelectableIconKey();
			}
		} else {
			_frontKind = kind;
			if (kind != DoorLabelKind.Text) {
				_linked = false;
			}
			if (kind == DoorLabelKind.Icon && string.IsNullOrEmpty(_frontIconKey)) {
				_frontIconKey = DoorLabelIconPicker.FirstSelectableIconKey();
			}
		}
		SyncUi();
		if (kind == DoorLabelKind.Text) {
			FocusTextInput();
		}
	}

	private void OnTextChanged(string value) {
		value ??= string.Empty;
		if (_editingBack) {
			_back = value;
			_linked = false;
		} else {
			_front = value;
			if (_linked) _back = value;
		}
	}

	private void SyncUi() {
		if (_target == null) return;

		string name = _target.SourcePrefab != null ? _target.SourcePrefab.DisplayName : _target.PrefabName;
		_titleLabel.text = (name ?? "Door").ToUpperInvariant();
		ButtonBuilder.SetTabActive(_frontTabBtn, !_editingBack);
		ButtonBuilder.SetTabActive(_backTabBtn, _editingBack);

		DoorLabelKind kind = _editingBack ? _backKind : _frontKind;
		_modeDropdown.SetValueWithoutNotify((int)kind);
		_modeDropdown.RefreshShownValue();

		_textInput.gameObject.SetActive(kind == DoorLabelKind.Text);
		_textInput.SetTextWithoutNotify(_editingBack ? _back : _front);
		_textInput.ForceLabelUpdate();
		_liveMarkdown?.ApplyFormatting();

		_iconPicker.SetVisible(kind == DoorLabelKind.Icon);
		_iconPicker.SyncSelection(_editingBack ? _backIconKey : _frontIconKey);

		DoorLabelModalLayout.Rebuild(_panelRt);
	}

	private void FocusTextInput() {
		if (!_textInput.gameObject.activeInHierarchy) return;
		_textInput.ActivateInputField();
		int end = _textInput.text.Length;
		_textInput.stringPosition = end;
		_textInput.selectionStringAnchorPosition = end;
		_textInput.selectionStringFocusPosition = end;
	}

	private void ApplyAndClose() {
		Door door = _target;
		Labeller labeller = _labeller;
		string front = _front;
		string back = _back;
		DoorLabelKind frontKind = _frontKind;
		DoorLabelKind backKind = _backKind;
		string frontIconKey = _frontIconKey;
		string backIconKey = _backIconKey;
		Close();

		DoorLabelCommitter.Apply(door, labeller, front, back, frontKind, backKind, frontIconKey, backIconKey);
	}
}

/// <summary>Layout rebuild and dropdown helper for <see cref="DoorLabelUI"/>.</summary>
internal static class DoorLabelModalLayout {
	/// <summary>Forces an immediate layout rebuild on the door label modal panel.</summary>
	internal static void Rebuild(RectTransform panelRt) => LayoutRebuilder.ForceRebuildLayoutImmediate(panelRt);

	/// <summary>Creates the Text / Icon / Blank mode selector dropdown for a door face.</summary>
	internal static TMP_Dropdown CreateModeDropdown(Transform panel, string[] labels, System.Action<int> onChanged) {
		var options = new (string label, Sprite icon)[labels.Length];
		for (int i = 0; i < labels.Length; i++) options[i] = (labels[i], null);
		return DropdownBuilder.Create(panel, options, onChanged, height: 34f);
	}

	/// <summary>Creates the multi-line Markdown label input field inside <paramref name="panel"/>.</summary>
	internal static (TMP_InputField input, MarkdownLiveInput liveMarkdown) CreateTextInput(
		Transform panel,
		UnityEngine.Events.UnityAction<string> onChanged
	) {
		TMP_InputField input = InputFieldBuilder.Create(
			panel, "Label", characterLimit: DoorLabelFormatter.MaxLabelLength, height: 110f, multiLine: true);
		MarkdownLiveInput live = input.gameObject.AddComponent<MarkdownLiveInput>();
		live.IsEnabled = true;
		input.onValueChanged.AddListener(onChanged);
		return (input, live);
	}
}
