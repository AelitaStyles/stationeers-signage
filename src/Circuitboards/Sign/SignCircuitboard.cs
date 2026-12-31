// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using Assets.Scripts;
using Assets.Scripts.Objects.Motherboards;
using Signage.Icons;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that displays a configurable icon and text message with pulsing normal mode,
/// in-console colour/icon/text settings, and direct IC10 logic control (Mode, Setting, Color).
/// </summary>
public sealed class SignCircuitboard : CircuitboardBase {
	private const int MaxConfiguredTextLength = 512;
	internal static readonly string[] ModeLabels = { "Pulse", "Icon", "Text", "Banner", "Navigation" };

	public string ConfiguredIconKey { get; set; } = IconRegistry.IsoW001Key;
	public string ConfiguredText { get; set; } = "CAUTION";
	public int ConfiguredMode { get; set; } // 0 = Pulse, 1 = Icon, 2 = Text, 3 = Banner, 4 = Navigation
	public ArrowDirection ConfiguredArrow { get; set; } = ArrowDirection.Right;
	public int BgColorIndex { get; set; } = 7; // ColorType.Black
	public int FgColorIndex { get; set; } = 6; // ColorType.White
	public bool HazardStripes { get; set; }

	// Live IC10 overrides (-1 / 0 = use configured value; volatile for background-thread IC10 reads/writes)
	private volatile int _logicModeOverride = -1;
	private volatile int _logicIconOverride;
	private volatile int _logicColorOverride = -1;
	private volatile bool _visualDirty;
	private volatile bool _broadcastDirty;

	private SignBoardLiveScreen _liveScreen;
	private SignBoardConfigScreen _configScreen;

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
	internal static void ClearStaticResources() => SignBoardLiveScreen.ClearStaticResources();

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		_liveScreen = new SignBoardLiveScreen();
		_liveScreen.Build(viewport, EffectiveBgColor, EffectiveFgColor, HazardStripes, ConfiguredText);
		ApplyStaticAppearance();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new SignBoardConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			_configScreen?.ShowSettingsPage(false);
		}
	}

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		_liveScreen?.UpdateViewportSize(virtualSize, MainReferenceSize);
		ApplyStaticAppearance();
	}

	/// <inheritdoc />
	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		_configScreen?.RebuildIconList();
	}

	/// <summary>Applies updated sign board visuals and broadcasts the configuration to peers.</summary>
	internal void NotifyConfigMutated() {
		ApplyStaticAppearance();
		BroadcastConfig();
	}

	private void ApplyStaticAppearance() {
		if (!ScreensBuilt || _liveScreen == null) return;
		_liveScreen.ApplyStaticAppearance(
			EffectiveBgColor,
			EffectiveFgColor,
			HazardStripes,
			EffectiveMode,
			EffectiveIconKey,
			ConfiguredArrow,
			ConfiguredText
		);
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
		if (!IsScreenVisibleToPlayer() || _liveScreen == null) return;

		_liveScreen.Tick(
			Time.deltaTime,
			HazardStripes,
			EffectiveMode,
			EffectiveIconKey,
			ConfiguredArrow,
			ConfiguredText,
			EffectiveFgColor
		);
	}

	// --- IC10 direct Console logic ---

	/// <inheritdoc />
	public override bool CanReadLogic(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	/// <inheritdoc />
	public override bool CanWriteLogic(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting or LogicType.Color;

	/// <inheritdoc />
	public override double GetLogicValue(LogicType logicType) => logicType switch {
		LogicType.Mode => EffectiveMode,
		LogicType.Setting => IconRegistry.TryGetBuiltinId(EffectiveIconKey, out SignIconId bid) ? (int)bid : 0,
		LogicType.Color => _logicColorOverride >= 0 ? _logicColorOverride : FgColorIndex,
		_ => 0.0
	};

	/// <inheritdoc />
	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = ClampLogicToInt(value);
		return logicType switch {
			LogicType.Mode => SetLogicModeOverride(iv),
			LogicType.Setting => SetLogicIconOverride(iv),
			LogicType.Color => SetLogicColorOverride(iv),
			_ => false
		};
	}

	private bool SetLogicModeOverride(int iv) {
		int next = iv < 0 ? -1 : Mathf.Clamp(iv, 0, ModeLabels.Length - 1);
		if (_logicModeOverride != next) {
			_logicModeOverride = next;
			MarkLogicDirty();
		}
		return true;
	}

	private bool SetLogicIconOverride(int iv) {
		int next = iv > 0 && Enum.IsDefined(typeof(SignIconId), iv) ? iv : 0;
		if (_logicIconOverride != next) {
			_logicIconOverride = next;
			MarkLogicDirty();
		}
		return true;
	}

	private bool SetLogicColorOverride(int iv) {
		int next = iv < 0
			? -1
			: ResolveLogicColorIndex(iv);
		if (_logicColorOverride != next) {
			_logicColorOverride = next;
			MarkLogicDirty();
		}
		return true;
	}

	private static int ResolveLogicColorIndex(int iv) =>
		GameManager.IsLogicSelectableColor(iv) ? iv : Mathf.Clamp(iv, 0, TransitPalette.Count - 1);

	private void MarkLogicDirty() {
		_visualDirty = true;
		_broadcastDirty = true;
	}

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		ApplyStaticAppearance();
		_configScreen?.RefreshAfterExternalUpdate();
	}

	/// <inheritdoc />
	public override string SerializePayload() =>
		$"SIGN2|{ConfiguredIconKey ?? string.Empty}|{ConfiguredMode}|{BgColorIndex}|{FgColorIndex}|{_logicModeOverride}|{_logicIconOverride}|{_logicColorOverride}|{PayloadEncoding.Encode(ConfiguredText)}|{(HazardStripes ? 1 : 0)}|{(int)ConfiguredArrow}";

	/// <inheritdoc />
	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		int savedMode = _logicModeOverride;
		int savedIcon = _logicIconOverride;
		int savedColor = _logicColorOverride;
		DeserializePayload(payload);
		_logicModeOverride = savedMode;
		_logicIconOverride = savedIcon;
		_logicColorOverride = savedColor;
	}

	/// <inheritdoc />
	public override void DeserializePayload(string payload) {
		if (string.IsNullOrEmpty(payload)) return;
		string[] parts = payload.Split('|');
		if (parts.Length < 10 || (parts[0] != "SIGN1" && parts[0] != "SIGN2")) return;

		ConfiguredIconKey = ParseIconKey(parts[0], parts[1]);
		ParseDisplayStyle(parts);
		ParseLogicOverrides(parts);

		string decodedText = PayloadEncoding.Decode(parts[8]);
		ConfiguredText = decodedText.Length > MaxConfiguredTextLength
			? decodedText.Substring(0, MaxConfiguredTextLength)
			: decodedText;
		HazardStripes = parts[9] == "1";
		if (parts.Length >= 11
			&& int.TryParse(parts[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out int arrowRaw)
			&& Enum.IsDefined(typeof(ArrowDirection), arrowRaw)) {
			ConfiguredArrow = (ArrowDirection)arrowRaw;
		}
	}

	private void ParseDisplayStyle(string[] parts) {
		if (int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)) ConfiguredMode = Mathf.Clamp(mode, 0, ModeLabels.Length - 1);
		if (int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bg)) BgColorIndex = Mathf.Clamp(bg, 0, TransitPalette.Count - 1);
		if (int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fg)) FgColorIndex = Mathf.Clamp(fg, 0, TransitPalette.Count - 1);
	}

	private string ParseIconKey(string header, string rawKey) {
		if (header == "SIGN1") {
			return int.TryParse(rawKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iconRaw) ? IconRegistry.FromLegacyId(iconRaw) : ConfiguredIconKey;
		}
		return IconRegistry.SanitizeKey(rawKey);
	}

	private void ParseLogicOverrides(string[] parts) {
		if (int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lm)) _logicModeOverride = lm < 0 ? -1 : Mathf.Clamp(lm, 0, ModeLabels.Length - 1);
		if (int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int li)) _logicIconOverride = li > 0 && Enum.IsDefined(typeof(SignIconId), li) ? li : 0;
		if (int.TryParse(parts[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lc)) _logicColorOverride = lc < 0 ? -1 : Mathf.Clamp(lc, 0, TransitPalette.Count - 1);
	}
}
