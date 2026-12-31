// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using Signage.Circuitboards;
using Signage.Core;
using Signage.Pictures;
using Signage.Signs;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.UI;

/// <summary>
/// Native uGUI modal opened with the Labeller on Picture Frames, Flush Decals, and Picture Signs.
/// Supports Builtin artwork, local CustomPictures files, and debounced HTTP/HTTPS URL imports.
/// </summary>
public sealed class PicturePickerUI : ModalWindowBase {
	protected override string InputStateKey => "SignagePicturePicker";
	protected override bool CanCloseOnEscape => !_busy;
	/// <inheritdoc />
	protected override void OnEscapePressed() => Close();

	/// <summary>Active image source tab inside <see cref="PicturePickerUI"/>.</summary>
	private enum PickerTab {
		Builtin = 0,
		Custom = 1,
		ImportUrl = 2
	}

	private static readonly SingletonModalHost<PicturePickerUI> Host = new("Signage_PicturePickerUI");

	/// <summary>Whether the picture picker modal is currently open.</summary>
	public static bool IsOpen => Host.IsOpen;

	private readonly OwnedUnityResourceBag _resources = new();
	private IPicturePickerTarget _target;
	private PickerTab _tab = PickerTab.Builtin;
	private bool _busy;

	private GameObject _modalRoot;
	private TextMeshProUGUI _titleLabel;
	private PicturePickerHeaderBars _headerBars;
	private Button _builtinTabBtn;
	private Button _customTabBtn;
	private Button _urlTabBtn;
	private PicturePickerGridController _grids;
	private PictureDecalScaleBar _scaleBar;
	private PictureUrlPane _urlPane;
	private Button _confirmBtn;
	private TextMeshProUGUI _statusLabel;

	/// <summary>Opens the picture picker for a vanilla Picture Frame or Flush Decal.</summary>
	public static void OpenForFrame(PictureFrame frame) {
		if (frame != null) OpenTarget(PictureUrlPane.CreateFrameTarget(frame));
	}

	/// <summary>Opens the picture picker for a flat or double-sided Picture Sign.</summary>
	public static void OpenForSign(SignController sign, bool startOnBackFace = false) {
		if (sign != null) OpenTarget(PictureUrlPane.CreateSignTarget(sign, startOnBackFace));
	}

	/// <summary>Opens the picture picker for a Picture Circuitboard slide (pass <c>-1</c> to append a new slide).</summary>
	internal static void OpenForSlide(PictureCircuitboard board, int slideIndex) {
		if (board != null) OpenTarget(PictureUrlPane.CreateSlideTarget(board, slideIndex));
	}

	/// <summary>Closes the modal and releases temporary picker thumbnails.</summary>
	public static void Close(bool force = false) {
		PicturePickerUI inst = Host.Current;
		if (inst == null || (!force && inst._busy)) return;
		inst.CloseModal();
	}

	/// <inheritdoc />
	public override void CloseModal() {
		_urlPane?.CancelAndClear();
		_target = null;
		if (_modalRoot != null) _modalRoot.SetActive(false);
		_grids?.Clear();
		ReleaseModalInput();
	}

	/// <summary>Closes the modal, releases cached thumbnails, and destroys the persistent UI instance on plugin teardown.</summary>
	internal static void Shutdown() => Host.Reset();

	private static void OpenTarget(IPicturePickerTarget target) {
		if (target == null || !target.IsAlive) return;
		PicturePickerUI inst = EnsureInstance();
		if (inst == null) return;
		inst._target = target;
		inst._busy = false;
		inst._grids.ResetForTarget(target);
		inst._urlPane.ResetForOpen();
		inst._statusLabel.text = string.Empty;
		inst._titleLabel.text = target.WindowTitle;
		inst._headerBars.Sync(target);

		inst._scaleBar.SyncForTarget(target);
		inst._modalRoot.SetActive(true);
		inst._modalRoot.transform.SetAsLastSibling();
		inst.SwitchTab(inst._tab);
		inst.AcquireModalInput();
	}

	private static PicturePickerUI EnsureInstance() {
		bool created = Host.Current == null;
		PicturePickerUI inst = Host.GetOrCreate();
		if (inst != null && created) {
			inst.BuildUi();
			inst._resources.Track(inst._modalRoot);
		}
		return inst;
	}

	/// <inheritdoc />
	protected override void Update() {
		if (IsModalInputAcquired && (_target == null || !_target.IsAlive)) {
			Close(force: true);
			return;
		}
		if (IsModalInputAcquired && _tab == PickerTab.ImportUrl) {
			_urlPane?.Tick(Time.unscaledDeltaTime);
		}
		base.Update();
	}

	/// <inheritdoc />
	protected override void OnDestroy() {
		_urlPane?.CancelAndClear();
		PicturePickerHeaderBars.ReleaseThumbnails();
		_resources.DestroyAll();
		Host.NotifyDestroyed(this);
		base.OnDestroy();
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_PicturePickerModal", 620f, 560f, autoFitHeight: false);
		_modalRoot = root;
		_titleLabel = ModalBuilder.CreateHeader(panel, "PICTURE FRAME");

		_headerBars = new PicturePickerHeaderBars(SelectFace, SwitchBannerToSignPicker);
		_headerBars.Build(panel);

		GameObject tabRow = ButtonBuilder.CreateTabBar(panel, "PictureTabBar");
		_builtinTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "Builtin", () => SwitchTab(PickerTab.Builtin));
		_customTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "Local Files", () => SwitchTab(PickerTab.Custom));
		_urlTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "URL", () => SwitchTab(PickerTab.ImportUrl));

		_grids = new PicturePickerGridController(() => _target, UpdateConfirmInteractable);
		_grids.BuildBuiltinPane(panel);
		_grids.BuildCustomPane(panel);

		_urlPane = new PictureUrlPane(SetStatus, UpdateConfirmInteractable, () => _target);
		_urlPane.Build(panel);

		_scaleBar = new PictureDecalScaleBar(UpdateConfirmInteractable);
		_scaleBar.Build(panel);

		_statusLabel = PictureUrlPane.BuildStatusLabel(panel);

		_confirmBtn = ModalBuilder.CreateCancelConfirmFooter(panel, () => Close(), () => ConfirmSelectionAsync().Forget());
		_modalRoot.SetActive(false);
	}

	private void SwitchBannerToSignPicker() {
		if (_busy || _target == null) return;
		IPicturePickerTarget target = _target;
		Close();
		PicturePickerHeaderBars.TryOpenBannerSignPicker(target);
	}

	private void SelectFace(bool back) {
		if (_target == null || !_target.HasMultipleFaces) return;
		_target.EditingBackFace = back;
		_headerBars.SyncFaceHighlight(back);
		_grids.SelectedBuiltinIndex = _target.GetCurrentBuiltinIndex();
		_grids.SelectedModArtworkKey = _target.GetCurrentModArtworkKey() ?? string.Empty;
		_grids.SyncBuiltinTileHighlights();
		UpdateConfirmInteractable();
	}

	private void SwitchTab(PickerTab tab) {
		_tab = tab;
		ButtonBuilder.SetTabActive(_builtinTabBtn, tab == PickerTab.Builtin);
		ButtonBuilder.SetTabActive(_customTabBtn, tab == PickerTab.Custom);
		ButtonBuilder.SetTabActive(_urlTabBtn, tab == PickerTab.ImportUrl);

		_grids.SetPaneVisibility(tab == PickerTab.Builtin, tab == PickerTab.Custom);
		_urlPane.SetVisible(tab == PickerTab.ImportUrl);
		_statusLabel.text = string.Empty;

		if (tab == PickerTab.Builtin) _grids.PopulateBuiltinGrid();
		else if (tab == PickerTab.Custom) _grids.PopulateLocalGrid();
		else if (tab == PickerTab.ImportUrl) _urlPane.FocusInput();
		UpdateConfirmInteractable();
	}

	private void UpdateConfirmInteractable() {
		if (_confirmBtn == null) return;
		if (_busy) {
			_confirmBtn.interactable = false;
			return;
		}
		bool hasImageChoice = _tab switch {
			PickerTab.Builtin   => _grids.SelectedBuiltinIndex >= 0 || !string.IsNullOrEmpty(_grids.SelectedModArtworkKey),
			PickerTab.Custom    => _grids.SelectedLocalFile != null,
			PickerTab.ImportUrl => _urlPane.HasValidChoice,
			_ => false
		};
		_confirmBtn.interactable = hasImageChoice || _scaleBar.HasPendingChange(_target);
	}

	private async UniTaskVoid ConfirmSelectionAsync() {
		if (_busy || _target == null) return;

		if (_tab == PickerTab.Builtin) {
			PicturePickerSubmission.ConfirmBuiltin(_target, _grids, _scaleBar.SelectedScale, () => Close());
			return;
		}

		SetBusy(true);
		try {
			bool closed = _tab == PickerTab.Custom
				? await PicturePickerSubmission.ConfirmLocalAsync(_target, _grids.SelectedLocalFile, _scaleBar.SelectedScale, SetStatus, () => Close(force: true))
				: await PicturePickerSubmission.ConfirmUrlAsync(_target, _urlPane.UrlText, _urlPane.PreviewController, _scaleBar.SelectedScale, SetStatus, () => Close(force: true));
			if (closed) return;
		} finally {
			SetBusy(false);
		}
	}

	private void SetBusy(bool busy) {
		_busy = busy;
		UpdateConfirmInteractable();
	}

	private void SetStatus(string msg) => _statusLabel.text = msg;
}

/// <summary>Manages the banner mode bar and Front/Back flag face tabs inside <see cref="PicturePickerUI"/>.</summary>
internal sealed class PicturePickerHeaderBars {
	private readonly Action<bool> _onSelectFace;
	private readonly BannerModeTabBar _bannerModeBar;

	private GameObject _faceTabBar;
	private Button _frontTabBtn;
	private Button _backTabBtn;

	public PicturePickerHeaderBars(Action<bool> onSelectFace, Action onSwitchBannerToSign) {
		_onSelectFace = onSelectFace;
		_bannerModeBar = new BannerModeTabBar(isPictureActive: true, onSwitch: onSwitchBannerToSign);
	}

	/// <summary>Builds the banner mode switcher and Front/Back face tab bars inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_bannerModeBar.Build(panel);
		_faceTabBar = ButtonBuilder.CreateTabBar(panel, "FlagTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(_faceTabBar.transform, "Front", () => _onSelectFace(false));
		_backTabBtn = ButtonBuilder.CreateTab(_faceTabBar.transform, "Back", () => _onSelectFace(true));
		_faceTabBar.SetActive(false);
	}

	/// <summary>Synchronises banner mode bar and face tab visibility/highlight to <paramref name="target"/>.</summary>
	public void Sync(IPicturePickerTarget target) {
		_bannerModeBar.SetVisible(target?.BannerSign != null);
		bool multiFace = target != null && target.HasMultipleFaces;
		_faceTabBar.SetActive(multiFace);
		if (multiFace) {
			SyncFaceHighlight(target.EditingBackFace);
		}
	}

	/// <summary>Updates the Front/Back active tab highlight.</summary>
	public void SyncFaceHighlight(bool back) {
		ButtonBuilder.SetTabActive(_frontTabBtn, !back);
		ButtonBuilder.SetTabActive(_backTabBtn, back);
	}

	/// <summary>Releases cached picker thumbnails when <see cref="PicturePickerUI"/> is destroyed.</summary>
	public static void ReleaseThumbnails() => PicturePickerThumbnails.ReleaseAll();

	/// <summary>Opens the Sign picker modal when <paramref name="target"/> wraps a hybrid Banner.</summary>
	public static void TryOpenBannerSignPicker(IPicturePickerTarget target) {
		SignController banner = target?.BannerSign;
		if (banner != null) {
			BannerModeTabBar.OpenSignPicker(banner);
		}
	}
}

/// <summary>Manages the URL input field, live preview stage, and footer status label inside <see cref="PicturePickerUI"/>.</summary>
internal sealed class PictureUrlPane {
	private readonly Action<string> _setStatus;
	private readonly Action _onChanged;
	private readonly Func<IPicturePickerTarget> _getTarget;

	private GameObject _pane;
	private TMP_InputField _urlInput;
	private PictureUrlPreviewController _urlPreview;

	internal string UrlText => _urlInput != null ? _urlInput.text : null;
	internal PictureUrlPreviewController PreviewController => _urlPreview;
	internal bool HasValidChoice => _urlPreview.PreviewedBytes != null || PictureUrlPreviewController.IsValidHttpUrl(UrlText);

	internal PictureUrlPane(Action<string> setStatus, Action onChanged, Func<IPicturePickerTarget> getTarget) {
		_setStatus = setStatus;
		_onChanged = onChanged;
		_getTarget = getTarget;
	}

	/// <summary>Builds the URL input field, recessed preview frame, and live preview controller.</summary>
	internal void Build(Transform panel) {
		_pane = ModalBuilder.CreateFlexPane(panel, "UrlPane");
		_urlInput = InputFieldBuilder.Create(_pane.transform, "https://example.com/image.png", 512, height: 40f, multiLine: false);

		GameObject previewFrame = ModalBuilder.CreateRecessedBox(_pane.transform, "UrlPreviewFrame", 160f, flexibleHeight: true);
		GameObject pvImgGo = UiPrimitives.CreateChild(previewFrame.transform, "PreviewImage", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(pvImgGo.GetComponent<RectTransform>(), 4f, 4f);
		RawImage previewImg = pvImgGo.GetComponent<RawImage>();
		previewImg.color = Color.white;
		previewImg.raycastTarget = false;
		previewImg.enabled = false;

		TextMeshProUGUI previewStatus = ModalBuilder.CreateOverlayLabel(previewFrame.transform, "Preview");
		_urlPreview = new PictureUrlPreviewController(
			previewImg,
			previewStatus,
			_setStatus,
			_onChanged,
			() => _getTarget() != null,
			() => { IPicturePickerTarget t = _getTarget(); return t != null && t.IsDecal; },
			() => { IPicturePickerTarget t = _getTarget(); return t != null && t.AllowAnimatedImages; }
		);

		_urlInput.onValueChanged.AddListener(val => _urlPreview.Trigger(val, immediate: false));
		_urlInput.onSubmit.AddListener(val => _urlPreview.Trigger(val, immediate: true));
	}

	/// <summary>Wraps a vanilla Picture Frame or Decal as an <see cref="IPicturePickerTarget"/>.</summary>
	internal static IPicturePickerTarget CreateFrameTarget(PictureFrame frame) => new PictureFramePickerTarget(frame);

	/// <summary>Wraps a Picture Sign face as an <see cref="IPicturePickerTarget"/>.</summary>
	internal static IPicturePickerTarget CreateSignTarget(SignController sign, bool backFace) => new PictureSignPickerTarget(sign, backFace);

	/// <summary>Wraps a Picture Circuitboard slide slot as an <see cref="IPicturePickerTarget"/>.</summary>
	internal static IPicturePickerTarget CreateSlideTarget(PictureCircuitboard board, int slideIndex) => new PictureSlidePickerTarget(board, slideIndex);

	/// <summary>Creates the compact muted footer status label inside <paramref name="panel"/>.</summary>
	internal static TextMeshProUGUI BuildStatusLabel(Transform panel) {
		TextMeshProUGUI statusLabel = UiPrimitives.CreateLabel(panel, string.Empty, 12f, UiTheme.TextMuted);
		LayoutElement sle = statusLabel.gameObject.AddComponent<LayoutElement>();
		sle.preferredHeight = 18f;
		sle.minHeight = 18f;
		sle.flexibleHeight = 0f;
		return statusLabel;
	}

	/// <summary>Clears any previous URL text and cancels in-flight preview downloads when the modal opens.</summary>
	internal void ResetForOpen() {
		_urlPreview.CancelAndClear();
		_urlInput.SetTextWithoutNotify(string.Empty);
	}

	/// <summary>Shows or hides the URL import pane.</summary>
	internal void SetVisible(bool visible) => _pane.SetActive(visible);

	/// <summary>Cancels any active URL download and releases the preview texture.</summary>
	internal void CancelAndClear() => _urlPreview?.CancelAndClear();

	/// <summary>Advances animated preview playback while the URL tab is active.</summary>
	internal void Tick(float deltaTime) => _urlPreview?.Tick(deltaTime);

	/// <summary>Focuses and activates the URL input field.</summary>
	internal void FocusInput() {
		_urlInput.Select();
		_urlInput.ActivateInputField();
	}
}

/// <summary>Manages the decal scale slider row inside <see cref="PicturePickerUI"/>.</summary>
internal sealed class PictureDecalScaleBar {
	private readonly Action _onChanged;
	private GameObject _row;
	private Slider _slider;
	private TextMeshProUGUI _valueLabel;

	public float SelectedScale { get; private set; } = 1f;

	public PictureDecalScaleBar(Action onChanged) => _onChanged = onChanged;

	/// <summary>Builds the decal scale slider row inside <paramref name="panel"/>.</summary>
	public void Build(Transform panel) {
		_row = ModalBuilder.CreateRow(panel, "DecalScaleRow", 30f, 12f);
		TextMeshProUGUI scaleLbl = ModalBuilder.CreateSectionHeader(_row.transform, "Scale");
		LayoutElement le = scaleLbl.gameObject.GetComponent<LayoutElement>();
		le.preferredWidth = 64f;
		le.flexibleWidth = 0f;

		var (slider, valLabel) = SliderBuilder.Create(
			_row.transform,
			PictureFrameController.MinDecalScale,
			PictureFrameController.MaxDecalScale,
			1.0f,
			val => {
				SelectedScale = Mathf.Round(val * 20f) / 20f;
				if (_valueLabel != null) _valueLabel.text = FormatScale(SelectedScale);
				_onChanged();
			},
			FormatScale,
			height: 28f,
			valuePillWidth: 62f
		);
		_slider = slider;
		_valueLabel = valLabel;
		_row.SetActive(false);
	}

	/// <summary>Synchronises slider visibility and value from <paramref name="target"/>.</summary>
	public void SyncForTarget(IPicturePickerTarget target) {
		SelectedScale = target.DecalScale;
		_row.SetActive(target.IsDecal);
		if (target.IsDecal && _slider != null) {
			_slider.SetValueWithoutNotify(SelectedScale);
			if (_valueLabel != null) _valueLabel.text = FormatScale(SelectedScale);
		}
	}

	/// <summary>Returns <c>true</c> when the user adjusted the decal scale away from the target's saved scale.</summary>
	public bool HasPendingChange(IPicturePickerTarget target) =>
		target != null && target.IsDecal && !Mathf.Approximately(SelectedScale, target.DecalScale);

	private static string FormatScale(float scale) => $"{Mathf.Round(scale * 20f) / 20f:0.00}x";
}

/// <summary>Handles builtin, local file, and URL confirmation/upload flows for <see cref="PicturePickerUI"/>.</summary>
internal static class PicturePickerSubmission {
	/// <summary>Applies the chosen builtin or mod artwork entry (or decal scale-only change) and closes the modal.</summary>
	internal static void ConfirmBuiltin(IPicturePickerTarget target, PicturePickerGridController grids, float scale, Action close) {
		if (!string.IsNullOrEmpty(grids.SelectedModArtworkKey)) {
			target.ApplyModArtwork(grids.SelectedModArtworkKey, scale);
			close();
			return;
		}
		if (grids.SelectedBuiltinIndex < 0) {
			if (target.IsDecal) {
				target.ApplyDecalScaleOnly(scale);
				close();
			}
			return;
		}
		target.ApplyBuiltinPicture(grids.SelectedBuiltinIndex, scale);
		close();
	}

	/// <summary>Reads, sanitises, uploads, and applies a selected local artwork file.</summary>
	internal static async UniTask<bool> ConfirmLocalAsync(
		IPicturePickerTarget target,
		FileInfo file,
		float scale,
		Action<string> setStatus,
		Action forceClose
	) {
		if (file == null || !file.Exists) {
			return HandleEmpty(target, scale, "Select an image.", setStatus, forceClose);
		}
		if (!SignageConfig.EffectiveAllowCustomUploads) {
			setStatus("Custom uploads disabled on this server.");
			return false;
		}

		var (readOk, raw, readErr) = await ReadLocalFileAsync(file);
		if (!target.IsAlive) return false;
		if (!readOk) {
			setStatus(readErr);
			return false;
		}
		if (!PictureSanitiser.TrySanitizeForUpload(raw, target.IsDecal, out byte[] sanitized, out string hash, out string sanErr, allowGif: target.AllowAnimatedImages)) {
			setStatus(sanErr);
			return false;
		}
		return await ApplyCustomAsync(target, hash, sanitized, scale, setStatus, forceClose);
	}

	/// <summary>Downloads (or reuses previewed bytes), uploads, and applies an artwork image from an HTTP/HTTPS URL.</summary>
	internal static async UniTask<bool> ConfirmUrlAsync(
		IPicturePickerTarget target,
		string rawUrl,
		PictureUrlPreviewController urlPreview,
		float scale,
		Action<string> setStatus,
		Action forceClose
	) {
		string url = (rawUrl ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(url)) {
			return HandleEmpty(target, scale, "Enter a valid URL.", setStatus, forceClose);
		}
		if (!SignageConfig.EffectiveAllowCustomUploads) {
			setStatus("Custom uploads disabled on this server.");
			return false;
		}
		if (urlPreview.HasReadyPreviewFor(url)) {
			return await ApplyCustomAsync(target, urlPreview.PreviewedHash, urlPreview.PreviewedBytes, scale, setStatus, forceClose);
		}
		if (!PictureUrlPreviewController.IsValidHttpUrl(url)) {
			setStatus("Enter a valid URL.");
			return false;
		}

		setStatus("Downloading...");
		var (ok, bytes, hash, error) = await PictureCache.DownloadAndSanitizeUrlAsync(url, target.IsDecal, allowGif: target.AllowAnimatedImages);
		if (!target.IsAlive) return false;
		if (!ok || bytes == null) {
			setStatus(error);
			return false;
		}
		return await ApplyCustomAsync(target, hash, bytes, scale, setStatus, forceClose);
	}

	private static bool HandleEmpty(IPicturePickerTarget target, float scale, string msg, Action<string> setStatus, Action forceClose) {
		if (target.IsDecal) {
			target.ApplyDecalScaleOnly(scale);
			forceClose();
			return true;
		}
		setStatus(msg);
		return false;
	}

	private static async UniTask<(bool ok, byte[] bytes, string error)> ReadLocalFileAsync(FileInfo file) {
		var result = await UniTask.RunOnThreadPool(() => {
			try {
				file.Refresh();
				if (!file.Exists) {
					return (false, (byte[])null, "File no longer exists.");
				}
				if (file.Length > PictureSanitiser.MaxRawSourceBytes) {
					return (false, (byte[])null, $"File too large (max {PictureSanitiser.MaxRawSourceBytes / (1024 * 1024)} MB).");
				}
				return (true, File.ReadAllBytes(file.FullName), (string)null);
			} catch (Exception) {
				return (false, (byte[])null, "Could not read file.");
			}
		});
		await UniTask.SwitchToMainThread();
		return result;
	}

	private static async UniTask<bool> ApplyCustomAsync(
		IPicturePickerTarget target,
		string hash,
		byte[] sanitized,
		float scale,
		Action<string> setStatus,
		Action forceClose
	) {
		setStatus("Uploading...");
		var (ok, error) = await target.ApplyCustomPictureAsync(hash, sanitized, scale);
		if (!target.IsAlive) return false;
		if (!ok) {
			setStatus(error);
			return false;
		}
		forceClose();
		return true;
	}
}
