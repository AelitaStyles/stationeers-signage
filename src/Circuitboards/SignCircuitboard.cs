// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects.Motherboards;
using Signage.Icons;
using Signage.Signs;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that displays a configurable icon and text message with pulsing normal mode,
/// in-console colour/icon/text settings, and direct IC10 logic control (Mode, Setting, Color).
/// </summary>
public sealed class SignCircuitboard : CircuitboardBase {
	private static readonly string[] ModeLabels = { "Normal (Pulse)", "Icon Only", "Text Only" };
	private static Texture2D _hazardStripeTexture;

	public SignIconId ConfiguredIcon = SignIconId.IsoW001;
	public string ConfiguredText = "CAUTION";
	public int ConfiguredMode;   // 0 = Normal, 1 = Icon Only, 2 = Text Only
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
	private RawImage _iconImage;
	private RectTransform _iconRect;
	private TextMeshProUGUI _messageLabel;

	private static Sprite _innerCardSprite;

	// Config screen pages & widgets
	private GameObject _mainConfigPage;
	private GameObject _settingsConfigPage;
	private TMP_Dropdown _modeDropdown;
	private Toggle _hazardToggle;
	private Button _textPromptButton;
	private List<Image> _bgSwatches;
	private List<Image> _fgSwatches;
	private RectTransform _iconListContent;
	private readonly Dictionary<SignIconId, Button> _iconButtons = new();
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

	private SignIconId EffectiveIcon {
		get {
			if (_logicIconOverride > 0 && Enum.IsDefined(typeof(SignIconId), _logicIconOverride)) {
				return (SignIconId)_logicIconOverride;
			}
			return ConfiguredIcon;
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

		GameObject iconGo = UiPrimitives.CreateChild(stage, "Icon", typeof(RectTransform), typeof(RawImage));
		_iconRect = iconGo.GetComponent<RectTransform>();
		_iconRect.offsetMin = Vector2.zero;
		_iconRect.offsetMax = Vector2.zero;
		_iconImage = iconGo.GetComponent<RawImage>();
		_iconImage.raycastTarget = false;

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
			ApplyStaticAppearance();
			BroadcastConfig();
		}, height: 34f);
		_modeDropdown.SetValueWithoutNotify(Mathf.Clamp(ConfiguredMode, 0, ModeLabels.Length - 1));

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

	private static readonly string[] IconCategoryLabels = { "All Icons", "Safety & ISO", "Facilities", "Chemicals" };

	private static bool MatchesIconCategory(SignIconId id, int categoryIndex) {
		if (id == SignIconId.None) return false;
		int v = (int)id;
		return categoryIndex switch {
			1 => v >= 100 && v < 300,
			2 => v < 100 || (v >= 300 && v < 400),
			3 => v >= 400,
			_ => true
		};
	}

	private void RebuildIconList() {
		if (_iconListContent == null) return;
		UiPrimitives.ClearChildren(_iconListContent);
		_iconButtons.Clear();

		_iconButtons[SignIconId.None] = ScreenListBuilder.CreateItem(_iconListContent, "(None)", (Texture)null, () => {
			SelectIcon(SignIconId.None);
		}, selected: ConfiguredIcon == SignIconId.None, height: 32f);

		foreach (SignIconId iconId in IconRegistry.AllIcons) {
			if (!MatchesIconCategory(iconId, _selectedCategoryIndex)) continue;
			SignIconId captured = iconId;
			string name = IconRegistry.GetDisplayLabel(captured);
			Texture2D thumb = IconRegistry.GetPickerThumbnail(captured);
			_iconButtons[captured] = ScreenListBuilder.CreateItem(_iconListContent, name, thumb, () => {
				SelectIcon(captured);
			}, selected: ConfiguredIcon == captured, height: 32f);
		}
	}

	private void SelectIcon(SignIconId icon) {
		ConfiguredIcon = icon;
		ApplyStaticAppearance();
		SyncIconSelection();
		BroadcastConfig();
	}

	private void SyncIconSelection() {
		foreach (var kv in _iconButtons) {
			ScreenListBuilder.SetItemSelected(kv.Value, kv.Key == ConfiguredIcon);
		}
	}

	private void SyncModeDropdown() {
		if (_modeDropdown != null) {
			_modeDropdown.SetValueWithoutNotify(Mathf.Clamp(ConfiguredMode, 0, ModeLabels.Length - 1));
		}
	}

	private void ApplyStaticAppearance() {
		if (!ScreensBuilt) return;
		Color bg = EffectiveBgColor;
		Color fg = EffectiveFgColor;

		if (_mainBg != null) {
			_mainBg.color = bg;
		}
		if (_stageMask != null) {
			_stageMask.enabled = HazardStripes;
		}
		if (_hazardBorder != null) {
			_hazardBorder.gameObject.SetActive(HazardStripes);
			_hazardBorder.color = fg;
		}
		if (_hazardInnerCard != null) {
			_hazardInnerCard.gameObject.SetActive(HazardStripes);
			_hazardInnerCard.color = bg;
		}
		if (_iconRect != null) {
			float inset = HazardStripes ? 0.19f : 0.15f;
			_iconRect.anchorMin = new Vector2(inset, inset);
			_iconRect.anchorMax = new Vector2(1f - inset, 1f - inset);
		}
		if (_messageLabel != null) {
			_messageLabel.text = ConfiguredText ?? string.Empty;
			_messageLabel.color = fg;
			float padX = HazardStripes ? 32f : 18f;
			float padY = HazardStripes ? 30f : 16f;
			UiPrimitives.StretchFull(_messageLabel.rectTransform, paddingX: padX, paddingY: padY);
		}
		if (_iconImage != null) {
			SignIconId id = EffectiveIcon;
			Texture2D tex = id != SignIconId.None ? IconRegistry.GetIconTexture(id) : null;
			_iconImage.texture = tex;
			_iconImage.color = fg;
		}
		_cycleTime = 0f;
	}

	private void Update() {
		if (_broadcastDirty) {
			_broadcastDirty = false;
			BroadcastConfig();
		}
		if (_visualDirty) {
			_visualDirty = false;
			ApplyStaticAppearance();
		}

		if (!IsScreenVisibleToPlayer()) return;

		if (HazardStripes && _hazardBorder != null) {
			_hazardOffset = (_hazardOffset + Time.deltaTime * HazardScrollSpeed) % 1f;
			_hazardBorder.uvRect = new Rect(_hazardOffset, 0f, 5f, 5f);
		}

		int mode = EffectiveMode;
		bool hasIcon = EffectiveIcon != SignIconId.None && _iconImage != null && _iconImage.texture != null;
		bool hasText = !string.IsNullOrWhiteSpace(ConfiguredText);
		Color fg = EffectiveFgColor;

		if (mode == 1 || (mode == 0 && hasIcon && !hasText)) {
			SetIconVisible(hasIcon, fg, 1f);
			SetTextVisible(false, fg);
			return;
		}
		if (mode == 2 || (mode == 0 && !hasIcon)) {
			SetIconVisible(false, fg, 1f);
			SetTextVisible(hasText, fg);
			return;
		}

		// Normal mode (0) with both icon and text: pulse icon 3 times, then show text
		float totalCycle = IconPhaseDuration + TextPhaseDuration;
		_cycleTime = (_cycleTime + Time.deltaTime) % totalCycle;

		if (_cycleTime < IconPhaseDuration) {
			float pulsePhase = (_cycleTime % PulseDuration) / PulseDuration;
			float wave = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);
			float alpha = Mathf.Lerp(0.35f, 1f, wave);
			float scale = Mathf.Lerp(0.92f, 1.04f, wave);
			Color pulsed = fg;
			pulsed.a = alpha;
			SetIconVisible(true, pulsed, scale);
			SetTextVisible(false, fg);
		} else {
			SetIconVisible(false, fg, 1f);
			SetTextVisible(true, fg);
		}
	}

	private void SetIconVisible(bool visible, Color color, float scale) {
		if (_iconImage == null) return;
		if (_iconImage.gameObject.activeSelf != visible) {
			_iconImage.gameObject.SetActive(visible);
		}
		if (visible) {
			_iconImage.color = color;
			if (_iconRect != null) {
				_iconRect.localScale = new Vector3(scale, scale, 1f);
			}
		}
	}

	private void SetTextVisible(bool visible, Color color) {
		if (_messageLabel == null) return;
		if (_messageLabel.gameObject.activeSelf != visible) {
			_messageLabel.gameObject.SetActive(visible);
		}
		if (visible) {
			_messageLabel.color = color;
		}
	}

	// --- IC10 direct Console logic ---

	public override bool CanLogicRead(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	public override bool CanLogicWrite(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	public override double GetLogicValue(LogicType logicType) => logicType switch {
		LogicType.Mode => EffectiveMode,
		LogicType.Setting => (int)EffectiveIcon,
		LogicType.Color => _logicColorOverride >= 0 ? _logicColorOverride : FgColorIndex,
		_ => 0.0
	};

	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = (int)Math.Round(value);
		bool changed = false;

		switch (logicType) {
			case LogicType.Mode:
				int nextMode = iv < 0 ? -1 : Mathf.Clamp(iv, 0, 2);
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
		ScreenInputBuilder.SetPromptValue(_textPromptButton, ConfiguredText);
		ScreenInputBuilder.SetColorSwatchSelected(_bgSwatches, BgColorIndex);
		ScreenInputBuilder.SetColorSwatchSelected(_fgSwatches, FgColorIndex);
		ScreenButtonBuilder.SetToggleState(_hazardToggle, HazardStripes);
		ApplyStaticAppearance();
		SyncIconSelection();
	}

	public override string SerializePayload() =>
		$"SIGN1|{(int)ConfiguredIcon}|{ConfiguredMode}|{BgColorIndex}|{FgColorIndex}|{_logicModeOverride}|{_logicIconOverride}|{_logicColorOverride}|{PayloadEncoding.Encode(ConfiguredText)}|{(HazardStripes ? 1 : 0)}";

	public override void DeserializeClientPayload(string payload) {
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
		if (parts.Length < 10 || parts[0] != "SIGN1") return;

		if (int.TryParse(parts[1], out int iconRaw) && Enum.IsDefined(typeof(SignIconId), iconRaw)) {
			ConfiguredIcon = (SignIconId)iconRaw;
		}
		if (int.TryParse(parts[2], out int mode)) ConfiguredMode = Mathf.Clamp(mode, 0, 2);
		if (int.TryParse(parts[3], out int bg)) BgColorIndex = Mathf.Clamp(bg, 0, TransitPalette.Count - 1);
		if (int.TryParse(parts[4], out int fg)) FgColorIndex = Mathf.Clamp(fg, 0, TransitPalette.Count - 1);
		if (int.TryParse(parts[5], out int lm)) _logicModeOverride = lm < 0 ? -1 : Mathf.Clamp(lm, 0, 2);
		if (int.TryParse(parts[6], out int li)) _logicIconOverride = li > 0 && Enum.IsDefined(typeof(SignIconId), li) ? li : 0;
		if (int.TryParse(parts[7], out int lc)) _logicColorOverride = lc < 0 ? -1 : Mathf.Clamp(lc, 0, TransitPalette.Count - 1);

		ConfiguredText = PayloadEncoding.Decode(parts[8]);
		HazardStripes = parts[9] == "1";
	}

	private static Texture2D GetHazardStripeTexture() {
		if (_hazardStripeTexture != null) return _hazardStripeTexture;

		const int size = 64;
		const int stripeCount = 2;
		Color[] pixels = new Color[size * size];
		float period = (float)size / stripeCount;
		float halfPeriod = period * 0.5f;

		for (int y = 0; y < size; y++) {
			for (int x = 0; x < size; x++) {
				float phase = (x + y + 1f) % period;
				float rise = Mathf.Clamp01(phase / 1.2f);
				float fall = Mathf.Clamp01((halfPeriod - phase) / 1.2f);
				pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Min(rise, fall));
			}
		}

		Texture2D tex = new(size, size, TextureFormat.RGBA32, mipChain: false) {
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Repeat,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels(pixels);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		_hazardStripeTexture = tex;
		return tex;
	}
}
