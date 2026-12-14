// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Structures;
using Signage.Doors;
using Signage.Icons;
using Stationeers.ModKit;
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
	private static readonly (string label, Sprite icon)[] ModeOptions = {
		("Text", null),
		("Icon", null),
		("Blank", null)
	};

	protected override string InputStateKey => "SignageDoorLabel";
	protected override void OnEscapePressed() => Close();

	protected override void OnSubmitPressed() {
		if (_iconSearchInput != null && _iconSearchInput.isFocused) {
			return;
		}
		ApplyAndClose();
	}

	private static DoorLabelUI _instance;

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
	private GameObject _iconSection;
	private TMP_InputField _iconSearchInput;
	private Transform _iconContent;
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	private int _builtIconCount;

	/// <summary>Opens the editor, starting on the side of the door the player is looking at.</summary>
	public static void Open(Door door, Labeller labeller) {
		if (door == null || UiPrimitives.IsHeadless) return;
		EnsureInstance();

		string front = door.DisplayName;
		DoorLabelState state = DoorSideLabels.Get(door);
		string back = state.Back ?? string.Empty;
		_instance._target = door;
		_instance._labeller = labeller;
		_instance._front = front;
		_instance._back = back.Length > 0 ? back : front;
		_instance._linked = back.Length == 0 && state.FrontKind == DoorLabelKind.Text && state.BackKind == DoorLabelKind.Text;
		_instance._frontKind = state.FrontKind;
		_instance._backKind = state.BackKind;
		_instance._frontIconKey = state.FrontIconKey ?? string.Empty;
		_instance._backIconKey = state.BackIconKey ?? string.Empty;
		_instance._editingBack = IsViewingBackLabel(door);
		_instance._modalRoot.SetActive(true);
		_instance._modalRoot.transform.SetAsLastSibling();
		_instance.EnsureIconTilesUpToDate();
		if (_instance._iconSearchInput != null) {
			_instance._iconSearchInput.SetTextWithoutNotify(string.Empty);
			_instance.ApplyIconSearchFilter(string.Empty);
		}
		_instance.SyncUi();
		_instance.AcquireModalInput();
		_instance.FocusTextInput();
	}

	/// <summary>Closes the editor without applying changes.</summary>
	public static void Close() {
		if (_instance == null) return;
		_instance._target = null;
		_instance._labeller = null;
		if (_instance._modalRoot != null) {
			_instance._modalRoot.SetActive(false);
		}
		_instance.ReleaseModalInput();
	}

	/// <summary>Closes the editor and destroys it on plugin teardown.</summary>
	internal static void Shutdown() {
		Close();
		if (_instance == null) return;
		DoorLabelUI inst = _instance;
		_instance = null;
		if (inst._modalRoot != null) Destroy(inst._modalRoot);
		Destroy(inst.gameObject);
	}

	/// <summary>Closes the editor if the door is removed while it is open.</summary>
	protected override void Update() {
		if (IsModalInputAcquired && !_target.IsAlive()) {
			Close();
			return;
		}
		base.Update();
	}

	private static void EnsureInstance() {
		if (_instance != null) return;
		GameObject go = new("Signage_DoorLabelUI");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<DoorLabelUI>();
		_instance.BuildUi();
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_DoorLabelModal", 560f, 360f, autoFitHeight: true);
		_modalRoot = root;
		_panelRt = panel;

		_titleLabel = ModalBuilder.CreateHeader(panel, "DOOR");

		GameObject tabBar = ButtonBuilder.CreateTabBar(panel, "SideTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(tabBar.transform, "Front", () => SwitchSide(false));
		_backTabBtn = ButtonBuilder.CreateTab(tabBar.transform, "Back", () => SwitchSide(true));

		_modeDropdown = DropdownBuilder.Create(panel, ModeOptions, OnModeChanged, height: 34f);

		_textInput = InputFieldBuilder.Create(panel, "Label", DoorLabelText.MaxSideLength, height: 40f);
		_textInput.onValueChanged.AddListener(OnTextChanged);

		BuildIconSection(panel);

		ModalBuilder.CreateCancelConfirmFooter(panel, Close, ApplyAndClose);
		_modalRoot.SetActive(false);
	}

	private void BuildIconSection(Transform panel) {
		_iconSection = ModalBuilder.CreateSection(panel, "IconSection");
		_iconSearchInput = InputFieldBuilder.Create(_iconSection.transform, "Search", 48, height: 32f, multiLine: false);
		InputFieldBuilder.AttachSearchIcon(_iconSearchInput);
		_iconSearchInput.onValueChanged.AddListener(ApplyIconSearchFilter);

		var (_, iconContent, _) = ScrollAreaBuilder.Create(
			_iconSection.transform, 196f, useGrid: true, cellSize: new Vector2(73f, 54f), columns: 6);
		_iconContent = iconContent;
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (string.IsNullOrEmpty(key) || key == IconRegistry.CircleKey) continue;
			AddIconTile(iconContent, key);
		}
		_builtIconCount = IconRegistry.TotalIconCount;
	}

	private void EnsureIconTilesUpToDate() {
		if (_iconContent == null || _builtIconCount == IconRegistry.TotalIconCount) return;
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (!string.IsNullOrEmpty(key) && key != IconRegistry.CircleKey && !_iconButtons.ContainsKey(key)) {
				AddIconTile(_iconContent, key);
			}
		}
		_builtIconCount = IconRegistry.TotalIconCount;
	}

	private void AddIconTile(Transform iconContent, string iconKey) {
		string captured = iconKey;
		Texture2D tex = IconRegistry.GetPickerThumbnail(captured);
		Button tile = TileBuilder.CreateIcon(iconContent, tex, IconRegistry.GetDisplayLabel(captured), () => {
			if (_editingBack) _backIconKey = captured;
			else _frontIconKey = captured;
			SyncIconSelection();
		});
		_iconButtons[captured] = tile;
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
				_backIconKey = FirstSelectableIconKey();
			}
		} else {
			_frontKind = kind;
			if (kind != DoorLabelKind.Text) {
				_linked = false;
			}
			if (kind == DoorLabelKind.Icon && string.IsNullOrEmpty(_frontIconKey)) {
				_frontIconKey = FirstSelectableIconKey();
			}
		}
		SyncUi();
		if (kind == DoorLabelKind.Text) {
			FocusTextInput();
		}
	}

	private static string FirstSelectableIconKey() {
		foreach (string key in IconRegistry.GetAllIconKeys()) {
			if (!string.IsNullOrEmpty(key) && key != IconRegistry.CircleKey) {
				return key;
			}
		}
		return string.Empty;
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

		_iconSection.SetActive(kind == DoorLabelKind.Icon);
		SyncIconSelection();

		LayoutRebuilder.ForceRebuildLayoutImmediate(_panelRt);
	}

	private void SyncIconSelection() {
		string selected = (_editingBack ? _backIconKey : _frontIconKey) ?? string.Empty;
		foreach (var kv in _iconButtons) {
			TileBuilder.SetSelected(kv.Value, string.Equals(kv.Key, selected, StringComparison.Ordinal));
		}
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
		string front = DoorLabelText.Clean(_front);
		string back = DoorLabelText.Clean(_back);
		DoorLabelKind frontKind = _frontKind;
		DoorLabelKind backKind = _backKind;
		string frontIconKey = _frontIconKey;
		string backIconKey = _backIconKey;
		Close();

		if (!door.IsAlive()) return;

		// A back that matches the front is stored as empty, so it keeps following the front.
		string name = front.Length > 0
			? front
			: (door.SourcePrefab != null ? door.SourcePrefab.DisplayName : door.PrefabName);
		string backText = back == front ? string.Empty : back;

		if (GameManager.RunSimulation) {
			Thing.RenameThing(door.ReferenceId, name);
		} else {
			NetworkClient.RenameThing(door.ReferenceId, name);
		}
		DoorSideLabels.Set(door, new DoorLabelState {
			Back = backText,
			FrontKind = frontKind,
			BackKind = backKind,
			FrontIconKey = frontIconKey,
			BackIconKey = backIconKey
		}, broadcast: true);
		labeller?.PlaySound(Labeller.LabelConfirmHash);
	}

	/// <summary>Returns <c>true</c> when the second label mesh is closer to the camera than the first.</summary>
	private static bool IsViewingBackLabel(Door door) {
		Camera cam = Camera.main;
		if (cam == null || door.DoorLabels.Count < 2 || door.DoorLabels[0] == null || door.DoorLabels[1] == null) {
			return false;
		}
		Vector3 eye = cam.transform.position;
		float front = (door.DoorLabels[0].transform.position - eye).sqrMagnitude;
		float back = (door.DoorLabels[1].transform.position - eye).sqrMagnitude;
		return back < front;
	}
}
