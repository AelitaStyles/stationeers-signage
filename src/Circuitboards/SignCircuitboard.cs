// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects.Motherboards;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that displays a configurable icon and text message with pulsing normal mode,
/// in-console colour/icon/text settings, and direct IC10 logic control (Mode, Setting, Color).
/// </summary>
public sealed partial class SignCircuitboard : CircuitboardBase {
	private static readonly string[] ModeLabels = { "Pulse", "Icon", "Text", "Banner", "Navigation" };
	private static readonly string[] ArrowLabels = { "None", "Left", "Right", "Up", "Down", "Up-Left", "Up-Right", "Down-Left", "Down-Right" };
	private static Texture2D _hazardStripeTexture;

	public string ConfiguredIconKey = IconRegistry.IsoW001Key;
	public string ConfiguredText = "CAUTION";
	public int ConfiguredMode;   // 0 = Pulse, 1 = Icon, 2 = Text, 3 = Banner, 4 = Navigation
	public ArrowDirection ConfiguredArrow = ArrowDirection.Right;
	public int BgColorIndex = 7; // ColorType.Black
	public int FgColorIndex = 6; // ColorType.White
	public bool HazardStripes;

	// Live IC10 overrides (-1 / 0 = use configured value; volatile for background-thread IC10 reads/writes)
	private volatile int _logicModeOverride = -1;
	private volatile int _logicIconOverride;
	private volatile int _logicColorOverride = -1;
	private volatile bool _visualDirty;
	private volatile bool _broadcastDirty;

	// Live screen widgets
	private Image _mainBg;
	private UnityEngine.UI.Mask _stageMask;
	private RawImage _hazardBorder;
	private Image _hazardInnerCard;
	private RectTransform _iconSlotRect;
	private RawImage _iconImage;
	private RectTransform _iconRect;
	private RectTransform _arrowSlotRect;
	private RawImage _arrowImage;
	private TextMeshProUGUI _messageLabel;

	private Vector2 _hazardUvScale = new(5f, 5f);
	private ScreenAspectLayout _viewportLayout = ScreenAspectLayout.Square;

	private static Sprite _innerCardSprite;

	// Config screen pages & widgets
	private GameObject _mainConfigPage;
	private GameObject _settingsConfigPage;
	private TMP_Dropdown _modeDropdown;
	private GameObject _arrowHeader;
	private TMP_Dropdown _arrowDropdown;
	private Toggle _hazardToggle;
	private Button _textPromptButton;
	private List<Image> _bgSwatches;
	private List<Image> _fgSwatches;
	private RectTransform _iconListContent;
	private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
	private int _selectedCategoryIndex;

	// Animation state
	private float _cycleTime;
	private float _hazardOffset;
	private const float PulseCount = 3f;
	private const float PulseDuration = 0.85f;
	private const float IconPhaseDuration = PulseCount * PulseDuration; // 2.55 s
	private const float TextPhaseDuration = 3.5f;
	private const float HazardBorderThickness = 18f;
	private const float HazardScrollSpeed = 0.55f;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected override float MainReferenceSize => 400f;

	private int EffectiveMode => _logicModeOverride >= 0 ? _logicModeOverride : ConfiguredMode;

	private string EffectiveIconKey {
		get {
			if (_logicIconOverride > 0 && Enum.IsDefined(typeof(SignIconId), _logicIconOverride)) {
				return IconRegistry.ToKey((SignIconId)_logicIconOverride);
			}
			return ConfiguredIconKey ?? string.Empty;
		}
	}

	private Color EffectiveBgColor => TransitPalette.GetColor(BgColorIndex);

	private Color EffectiveFgColor {
		get {
			if (_logicColorOverride >= 0 && TransitPalette.IsValid(_logicColorOverride)) {
				return TransitPalette.GetColor(_logicColorOverride);
			}
			return TransitPalette.GetColor(FgColorIndex);
		}
	}

	/// <summary>
	/// Destroys cached static GPU textures and sprites on plugin teardown.
	/// </summary>
	internal static void ClearStaticResources() {
		if (_hazardStripeTexture != null) {
			Destroy(_hazardStripeTexture);
			_hazardStripeTexture = null;
		}
		if (_innerCardSprite != null) {
			Texture2D tex = _innerCardSprite.texture;
			Destroy(_innerCardSprite);
			if (tex != null) Destroy(tex);
			_innerCardSprite = null;
		}
	}

	private static Sprite GetInnerCardSprite() {
		if (_innerCardSprite == null) {
			_innerCardSprite = ProceduralSprites.CreateRounded(64, 64, radius: 22, borderWidth: 0, Color.white, Color.clear);
		}
		return _innerCardSprite;
	}

	protected override void BuildMainScreen(RectTransform viewport) {
		var (stage, stageBg) = ScreenBuilder.CreateRoundedSurface(viewport, EffectiveBgColor, "Stage");
		_mainBg = stageBg;

		_stageMask = stage.gameObject.AddComponent<UnityEngine.UI.Mask>();
		_stageMask.showMaskGraphic = true;
		_stageMask.enabled = HazardStripes;

		// Animated diagonal hazard stripe perimeter clipped by the rounded outer stage
		GameObject hazardGo = UiPrimitives.CreateChild(stage, "HazardStripes", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(hazardGo.GetComponent<RectTransform>());
		_hazardBorder = hazardGo.GetComponent<RawImage>();
		_hazardBorder.texture = GetHazardStripeTexture();
		_hazardBorder.uvRect = new Rect(0f, 0f, 5f, 5f);
		_hazardBorder.color = EffectiveFgColor;
		_hazardBorder.raycastTarget = false;

		_hazardInnerCard = UiPrimitives.CreateStretchedImage(
			stage, "HazardInner", GetInnerCardSprite(), EffectiveBgColor,
			raycastTarget: false, sliced: true,
			offsetMin: new Vector2(HazardBorderThickness, HazardBorderThickness),
			offsetMax: new Vector2(-HazardBorderThickness, -HazardBorderThickness));

		(_iconSlotRect, _iconRect, _iconImage) = UiPrimitives.CreateAspectRawImageSlot(stage, "Icon");
		(_arrowSlotRect, _, _arrowImage) = UiPrimitives.CreateAspectRawImageSlot(stage, "Arrow");
		_arrowImage.gameObject.SetActive(false);

		_messageLabel = UiPrimitives.CreateLabel(stage, ConfiguredText, 48f, EffectiveFgColor, FontStyles.Bold);
		_messageLabel.alignment = TextAlignmentOptions.Center;
		_messageLabel.enableWordWrapping = true;
		_messageLabel.enableAutoSizing = true;
		_messageLabel.fontSizeMin = 18f;
		_messageLabel.fontSizeMax = 64f;
		_messageLabel.raycastTarget = false;

		ApplyStaticAppearance();
	}

	protected override void BuildConfigScreen(RectTransform viewport) {
		// --- Page 1: Main Config (Message + Icon Picker) ---
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Sign");

		GameObject topRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "MessageRow", height: 34f, spacing: 6f);
		var (promptBtn, _) = ScreenInputBuilder.CreatePrompt(
			topRow.transform, "Sign Message", "Enter message...", ConfiguredText, submitted => {
				ConfiguredText = (submitted ?? string.Empty).Replace("\\n", "\n");
				ApplyStaticAppearance();
				BroadcastConfig();
			}, height: 34f);
		_textPromptButton = promptBtn;

		ScreenButtonBuilder.CreateIconButton(
			topRow.transform, "Settings", ScreenAssets.SettingsGear, () => ShowSettingsPage(true),
			size: 34f, ScreenVariant.Neutral);

		GameObject catRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "IconCatRow", height: 28f, spacing: 6f);
		ScreenBuilder.CreateSectionHeader(catRow.transform, "Icon");
		TMP_Dropdown catDropdown = ScreenInputBuilder.CreateDropdown(catRow.transform, IconCategoryLabels, idx => {
			if (_selectedCategoryIndex == idx) return;
			_selectedCategoryIndex = idx;
			RebuildIconList();
		}, height: 28f);
		catDropdown.SetValueWithoutNotify(_selectedCategoryIndex);
		UiPrimitives.SetFixedSize(catDropdown.GetComponent<LayoutElement>(), width: 170f, height: 28f);

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_iconListContent = content;
		RebuildIconList();

		// --- Page 2: Style & Display Settings ---
		_settingsConfigPage = ScreenBuilder.CreatePage(viewport, "SettingsConfigPage");
		var (settingsHdr, _) = ScreenBuilder.CreateHeader(_settingsConfigPage.transform, "Sign Settings");
		ScreenButtonBuilder.Create(settingsHdr.transform, "BACK", () => ShowSettingsPage(false), height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Display Mode");
		_modeDropdown = ScreenInputBuilder.CreateDropdown(_settingsConfigPage.transform, ModeLabels, idx => {
			int next = Mathf.Clamp(idx, 0, ModeLabels.Length - 1);
			if (ConfiguredMode == next) return;
			ConfiguredMode = next;
			SyncArrowSectionVisibility();
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 34f);
		_modeDropdown.SetValueWithoutNotify(Mathf.Clamp(ConfiguredMode, 0, ModeLabels.Length - 1));

		_arrowHeader = ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Arrow Direction").gameObject;
		_arrowDropdown = ScreenInputBuilder.CreateDropdown(_settingsConfigPage.transform, ArrowLabels, idx => {
			ArrowDirection next = Enum.IsDefined(typeof(ArrowDirection), idx) ? (ArrowDirection)idx : ArrowDirection.None;
			if (ConfiguredArrow == next) return;
			ConfiguredArrow = next;
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 34f);
		_arrowDropdown.SetValueWithoutNotify(Mathf.Clamp((int)ConfiguredArrow, 0, ArrowLabels.Length - 1));
		SyncArrowSectionVisibility();

		Color[] palette = TransitPalette.GetSelectableColors();
		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Background Colour");
		_bgSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_settingsConfigPage.transform, palette, BgColorIndex, idx => {
			BgColorIndex = idx;
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 26f);

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Foreground Colour");
		_fgSwatches = ScreenInputBuilder.CreateColorSwatchStrip(_settingsConfigPage.transform, palette, FgColorIndex, idx => {
			FgColorIndex = idx;
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 26f);

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Border");
		_hazardToggle = ScreenButtonBuilder.CreateToggle(_settingsConfigPage.transform, "Hazard Border", HazardStripes, isOn => {
			if (HazardStripes == isOn) return;
			HazardStripes = isOn;
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 34f);

		ShowSettingsPage(false);
	}

	private void ShowSettingsPage(bool showSettings) {
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!showSettings);
		if (_settingsConfigPage != null) _settingsConfigPage.SetActive(showSettings);
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowSettingsPage(false);
		}
	}

	private static readonly string[] IconCategoryLabels = { "All Icons", "Safety & ISO", "Facilities", "Chemicals", "Custom" };

	private static bool MatchesIconCategory(string key, int categoryIndex) {
		if (string.IsNullOrEmpty(key)) return false;
		if (!IconRegistry.TryGetBuiltinId(key, out SignIconId id)) {
			if (key.StartsWith(IconRegistry.BuiltinPrefix, StringComparison.OrdinalIgnoreCase)) {
				return categoryIndex == 0 || categoryIndex == 2;
			}
			return categoryIndex == 0 || categoryIndex == 4;
		}
		int v = (int)id;
		return categoryIndex switch {
			1 => v >= 100 && v < 300,
			2 => v < 100 || (v >= 300 && v < 400),
			3 => v >= 400,
			4 => false,
			_ => true
		};
	}

	private void RebuildIconList() {
		if (_iconListContent == null) return;
		UiPrimitives.ClearChildren(_iconListContent);
		_iconButtons.Clear();

		List<string> keys = new() { string.Empty };
		foreach (string iconKey in IconRegistry.GetAllIconKeys()) {
			if (MatchesIconCategory(iconKey, _selectedCategoryIndex)) {
				keys.Add(iconKey);
			}
		}

		void AddIconButton(Transform parent, string iconKey) {
			string captured = iconKey;
			if (string.IsNullOrEmpty(captured)) {
				_iconButtons[string.Empty] = ScreenListBuilder.CreateItem(parent, "(None)", (Texture)null, () => {
					SelectIcon(string.Empty);
				}, selected: string.IsNullOrEmpty(ConfiguredIconKey), height: 32f);
				return;
			}
			string name = IconRegistry.GetDisplayLabel(captured);
			Texture2D thumb = IconRegistry.GetPickerThumbnail(captured);
			_iconButtons[captured] = ScreenListBuilder.CreateItem(parent, name, thumb, () => {
				SelectIcon(captured);
			}, selected: string.Equals(ConfiguredIconKey, captured, StringComparison.Ordinal), height: 32f);
		}

		if (IsConfigWide) {
			ScreenListBuilder.PopulateTwoColumn(_iconListContent, keys, AddIconButton, rowHeight: 32f, spacing: 6f, rowPrefix: "IconPair");
		} else {
			for (int i = 0; i < keys.Count; i++) {
				AddIconButton(_iconListContent, keys[i]);
			}
		}
	}

	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		RebuildIconList();
	}

	private void SelectIcon(string iconKey) {
		ConfiguredIconKey = iconKey ?? string.Empty;
		ApplyStaticAppearance();
		SyncIconSelection();
		BroadcastConfig();
	}

	private void SyncIconSelection() {
		string current = ConfiguredIconKey ?? string.Empty;
		foreach (var kv in _iconButtons) {
			ScreenListBuilder.SetItemSelected(kv.Value, string.Equals(kv.Key, current, StringComparison.Ordinal));
		}
	}

	private void SyncModeDropdown() {
		if (_modeDropdown != null) {
			_modeDropdown.SetValueWithoutNotify(Mathf.Clamp(ConfiguredMode, 0, ModeLabels.Length - 1));
		}
	}

	private void SyncArrowDropdown() {
		if (_arrowDropdown != null) {
			_arrowDropdown.SetValueWithoutNotify(Mathf.Clamp((int)ConfiguredArrow, 0, ArrowLabels.Length - 1));
		}
	}

	private void SyncArrowSectionVisibility() {
		bool show = ConfiguredMode == 4;
		if (_arrowHeader != null) _arrowHeader.SetActive(show);
		if (_arrowDropdown != null) _arrowDropdown.gameObject.SetActive(show);
	}

	// --- IC10 direct Console logic ---

	public override bool CanLogicRead(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	public override bool CanLogicWrite(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	public override double GetLogicValue(LogicType logicType) => logicType switch {
		LogicType.Mode => EffectiveMode,
		LogicType.Setting => IconRegistry.TryGetBuiltinId(EffectiveIconKey, out SignIconId bid) ? (int)bid : 0,
		LogicType.Color => _logicColorOverride >= 0 ? _logicColorOverride : FgColorIndex,
		_ => 0.0
	};

	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = ClampLogicToInt(value);
		bool changed = false;

		switch (logicType) {
			case LogicType.Mode:
				int nextMode = iv < 0 ? -1 : Mathf.Clamp(iv, 0, ModeLabels.Length - 1);
				if (_logicModeOverride != nextMode) {
					_logicModeOverride = nextMode;
					changed = true;
				}
				break;
			case LogicType.Setting:
				int nextIcon = iv <= 0 ? 0 : (Enum.IsDefined(typeof(SignIconId), iv) ? iv : 0);
				if (_logicIconOverride != nextIcon) {
					_logicIconOverride = nextIcon;
					changed = true;
				}
				break;
			case LogicType.Color:
				int nextColor = iv < 0 ? -1 : (GameManager.IsLogicSelectableColor(iv) ? iv : Mathf.Clamp(iv, 0, TransitPalette.Count - 1));
				if (_logicColorOverride != nextColor) {
					_logicColorOverride = nextColor;
					changed = true;
				}
				break;
			default:
				return false;
		}

		if (changed) {
			_visualDirty = true;
			_broadcastDirty = true;
		}
		return true;
	}

	public override void RefreshAfterExternalUpdate() {
		SyncModeDropdown();
		SyncArrowDropdown();
		SyncArrowSectionVisibility();
		ScreenInputBuilder.SetPromptValue(_textPromptButton, ConfiguredText);
		ScreenInputBuilder.SetColorSwatchSelected(_bgSwatches, BgColorIndex);
		ScreenInputBuilder.SetColorSwatchSelected(_fgSwatches, FgColorIndex);
		ScreenButtonBuilder.SetToggleState(_hazardToggle, HazardStripes);
		ApplyStaticAppearance();
		SyncIconSelection();
	}

	public override string SerializePayload() =>
		$"SIGN2|{ConfiguredIconKey ?? string.Empty}|{ConfiguredMode}|{BgColorIndex}|{FgColorIndex}|{_logicModeOverride}|{_logicIconOverride}|{_logicColorOverride}|{PayloadEncoding.Encode(ConfiguredText)}|{(HazardStripes ? 1 : 0)}|{(int)ConfiguredArrow}";

	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		int savedMode = _logicModeOverride;
		int savedIcon = _logicIconOverride;
		int savedColor = _logicColorOverride;
		DeserializePayload(payload);
		_logicModeOverride = savedMode;
		_logicIconOverride = savedIcon;
		_logicColorOverride = savedColor;
	}

	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 10 || (parts[0] != "SIGN1" && parts[0] != "SIGN2")) return;

		if (parts[0] == "SIGN1") {
			if (int.TryParse(parts[1], out int iconRaw)) {
				ConfiguredIconKey = IconRegistry.FromLegacyId(iconRaw);
			}
		} else {
			ConfiguredIconKey = IconRegistry.SanitizeKey(parts[1]);
		}
		if (int.TryParse(parts[2], out int mode)) ConfiguredMode = Mathf.Clamp(mode, 0, ModeLabels.Length - 1);
		if (int.TryParse(parts[3], out int bg)) BgColorIndex = Mathf.Clamp(bg, 0, TransitPalette.Count - 1);
		if (int.TryParse(parts[4], out int fg)) FgColorIndex = Mathf.Clamp(fg, 0, TransitPalette.Count - 1);
		if (int.TryParse(parts[5], out int lm)) _logicModeOverride = lm < 0 ? -1 : Mathf.Clamp(lm, 0, ModeLabels.Length - 1);
		if (int.TryParse(parts[6], out int li)) _logicIconOverride = li > 0 && Enum.IsDefined(typeof(SignIconId), li) ? li : 0;
		if (int.TryParse(parts[7], out int lc)) _logicColorOverride = lc < 0 ? -1 : Mathf.Clamp(lc, 0, TransitPalette.Count - 1);

		ConfiguredText = PayloadEncoding.Decode(parts[8]);
		HazardStripes = parts[9] == "1";
		if (parts.Length >= 11 && int.TryParse(parts[10], out int arrowRaw) && Enum.IsDefined(typeof(ArrowDirection), arrowRaw)) {
			ConfiguredArrow = (ArrowDirection)arrowRaw;
		}
	}
}
