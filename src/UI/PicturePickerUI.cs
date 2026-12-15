// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using Signage.Circuitboards;
using Signage.Config;
using Signage.Pictures;
using Signage.Signs;
using Signage.Utilities;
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
	protected override void OnEscapePressed() => Close();

	private const float TileWidth = 174f;
	private const float TileHeight = 122f;
	private const float TileAspect = TileWidth / TileHeight;

	private enum PickerTab {
		Builtin = 0,
		Custom = 1,
		ImportUrl = 2
	}

	private static PicturePickerUI _instance;
	private static readonly Dictionary<string, Texture2D> ThumbnailCache = new();

	private IPicturePickerTarget _target;
	private PickerTab _tab = PickerTab.Builtin;
	private bool _busy;
	private int _thumbnailLoadGeneration;

	private int _selectedBuiltinIndex = -1;
	private string _selectedModArtworkKey = string.Empty;
	private readonly List<string> _builtinModArtworkKeys = new();
	private FileInfo _selectedLocalFile;
	private float _selectedDecalScale = 1f;

	private readonly List<Button> _builtinTiles = new();
	private readonly List<(FileInfo file, Button tile)> _localTiles = new();

	private GameObject _modalRoot;
	private TextMeshProUGUI _titleLabel;
	private GameObject _faceTabBar;
	private Button _frontTabBtn;
	private Button _backTabBtn;
	private Button _builtinTabBtn;
	private Button _customTabBtn;
	private Button _urlTabBtn;
	private GameObject _builtinPane;
	private RectTransform _builtinGridContent;
	private GameObject _customPane;
	private TextMeshProUGUI _localFolderHeader;
	private RectTransform _localGridContent;
	private TextMeshProUGUI _localEmptyOverlay;
	private GameObject _urlPane;
	private TMP_InputField _urlInput;
	private PictureUrlPreviewController _urlPreview;
	private GameObject _scaleRow;
	private Slider _scaleSlider;
	private TextMeshProUGUI _scaleValueLabel;
	private Button _confirmBtn;
	private TextMeshProUGUI _statusLabel;

	/// <summary>
	/// Opens the picture picker for a vanilla Picture Frame or Flush Decal.
	/// </summary>
	public static void OpenForFrame(PictureFrame frame) {
		if (frame == null) return;
		OpenTarget(new PictureFramePickerTarget(frame));
	}

	/// <summary>
	/// Opens the picture picker for a flat or double-sided Picture Sign.
	/// </summary>
	public static void OpenForSign(SignController sign, bool startOnBackFace = false) {
		if (sign == null) return;
		OpenTarget(new PictureSignPickerTarget(sign, startOnBackFace));
	}

	/// <summary>
	/// Opens the picture picker for a Picture Circuitboard slide (pass <c>-1</c> to append a new slide).
	/// </summary>
	internal static void OpenForSlide(PictureCircuitboard board, int slideIndex) {
		if (board == null) return;
		OpenTarget(new PictureSlidePickerTarget(board, slideIndex));
	}

	/// <summary>
	/// Closes the modal and releases temporary picker thumbnails.
	/// </summary>
	public static void Close(bool force = false) {
		if (_instance == null || (!force && _instance._busy)) return;
		_instance._thumbnailLoadGeneration++;
		_instance._urlPreview?.CancelAndClear();
		_instance._target = null;
		_instance._selectedBuiltinIndex = -1;
		_instance._selectedModArtworkKey = string.Empty;
		_instance._selectedLocalFile = null;
		if (_instance._modalRoot != null) {
			_instance._modalRoot.SetActive(false);
		}
		if (_instance._builtinGridContent != null) {
			UiPrimitives.ClearChildren(_instance._builtinGridContent);
		}
		_instance._builtinTiles.Clear();
		_instance._builtinModArtworkKeys.Clear();
		if (_instance._localGridContent != null) {
			UiPrimitives.ClearChildren(_instance._localGridContent);
		}
		_instance._localTiles.Clear();
		ReleasePickerThumbnails();
		_instance.ReleaseModalInput();
	}

	/// <summary>
	/// Closes the modal, releases cached thumbnails, and destroys the persistent UI instance on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		Close(force: true);
		if (_instance != null) {
			PicturePickerUI inst = _instance;
			_instance = null;
			if (inst._modalRoot != null) Destroy(inst._modalRoot);
			Destroy(inst.gameObject);
		}
	}

	private static void OpenTarget(IPicturePickerTarget target) {
		if (target == null || !target.IsAlive || UiPrimitives.IsHeadless) return;
		EnsureInstance();
		_instance._target = target;
		_instance._busy = false;
		_instance._selectedBuiltinIndex = target.GetCurrentBuiltinIndex();
		_instance._selectedModArtworkKey = target.GetCurrentModArtworkKey() ?? string.Empty;
		_instance._selectedLocalFile = null;
		_instance._urlPreview.CancelAndClear();
		_instance._urlInput.SetTextWithoutNotify(string.Empty);
		_instance._statusLabel.text = string.Empty;
		_instance._titleLabel.text = target.WindowTitle;

		_instance._faceTabBar.SetActive(target.HasMultipleFaces);
		if (target.HasMultipleFaces) {
			ButtonBuilder.SetTabActive(_instance._frontTabBtn, !target.EditingBackFace);
			ButtonBuilder.SetTabActive(_instance._backTabBtn, target.EditingBackFace);
		}

		_instance._selectedDecalScale = target.DecalScale;
		_instance._scaleRow.SetActive(target.IsDecal);
		if (target.IsDecal && _instance._scaleSlider != null) {
			_instance._scaleSlider.SetValueWithoutNotify(_instance._selectedDecalScale);
			if (_instance._scaleValueLabel != null) {
				_instance._scaleValueLabel.text = FormatDecalScale(_instance._selectedDecalScale);
			}
		}

		_instance._modalRoot.SetActive(true);
		_instance._modalRoot.transform.SetAsLastSibling();
		_instance.SwitchTab(_instance._tab);
		_instance.AcquireModalInput();
	}

	private static void EnsureInstance() {
		if (_instance != null) return;
		GameObject go = new GameObject("Signage_PicturePickerUI");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<PicturePickerUI>();
		_instance.BuildUi();
	}

	private static void ReleasePickerThumbnails() {
		foreach (Texture2D tex in ThumbnailCache.Values) {
			if (tex != null) Destroy(tex);
		}
		ThumbnailCache.Clear();
	}

	/// <summary>
	/// Closes the modal if the target frame, sign, or circuitboard is destroyed while the picker is open.
	/// </summary>
	protected override void Update() {
		if (IsModalInputAcquired && (_target == null || !_target.IsAlive)) {
			Close(force: true);
			return;
		}
		if (IsModalInputAcquired && _tab == PickerTab.ImportUrl) {
			_urlPreview?.Tick(Time.unscaledDeltaTime);
		}
		base.Update();
	}

	protected override void OnDestroy() {
		_urlPreview?.CancelAndClear();
		ReleasePickerThumbnails();
		base.OnDestroy();
	}

	private void BuildUi() {
		var (root, panel) = ModalBuilder.Create("Signage_PicturePickerModal", 620f, 560f, autoFitHeight: false);
		_modalRoot = root;

		_titleLabel = ModalBuilder.CreateHeader(panel, "PICTURE FRAME");

		_faceTabBar = ButtonBuilder.CreateTabBar(panel, "FlagTabBar");
		_frontTabBtn = ButtonBuilder.CreateTab(_faceTabBar.transform, "Front", () => SelectFace(false));
		_backTabBtn = ButtonBuilder.CreateTab(_faceTabBar.transform, "Back", () => SelectFace(true));
		_faceTabBar.SetActive(false);

		GameObject tabRow = ButtonBuilder.CreateTabBar(panel, "PictureTabBar");
		_builtinTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "Builtin", () => SwitchTab(PickerTab.Builtin));
		_customTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "Local Files", () => SwitchTab(PickerTab.Custom));
		_urlTabBtn = ButtonBuilder.CreateTab(tabRow.transform, "URL", () => SwitchTab(PickerTab.ImportUrl));

		BuildBuiltinPane(panel);
		BuildCustomPane(panel);
		BuildUrlPane(panel);
		BuildDecalScaleRow(panel);

		_statusLabel = UiPrimitives.CreateLabel(panel, string.Empty, 12f, UiTheme.TextMuted);
		LayoutElement sle = _statusLabel.gameObject.AddComponent<LayoutElement>();
		sle.preferredHeight = 18f;
		sle.minHeight = 18f;
		sle.flexibleHeight = 0f;

		_confirmBtn = ModalBuilder.CreateCancelConfirmFooter(panel, () => Close(), () => ConfirmSelectionAsync().Forget());
		_modalRoot.SetActive(false);
	}

	private void BuildBuiltinPane(Transform panel) {
		_builtinPane = ModalBuilder.CreateFlexPane(panel, "BuiltinPane");
		var (_, content, _) = ScrollAreaBuilder.Create(
			_builtinPane.transform, 360f, useGrid: true,
			cellSize: new Vector2(TileWidth, TileHeight), columns: 3, flexibleHeight: true
		);
		_builtinGridContent = content;
	}

	private void BuildCustomPane(Transform panel) {
		_customPane = ModalBuilder.CreateFlexPane(panel, "CustomPane");
		GameObject headerRow = ModalBuilder.CreateRow(_customPane.transform, "LocalHeader", 26f, 8f);
		_localFolderHeader = ModalBuilder.CreateSectionHeader(headerRow.transform, "CustomPictures");
		_localFolderHeader.overflowMode = TextOverflowModes.Ellipsis;
		_localFolderHeader.enableWordWrapping = false;
		_localFolderHeader.gameObject.GetComponent<LayoutElement>().flexibleWidth = 1f;
		ButtonBuilder.Create(headerRow.transform, "Refresh", PopulateLocalGrid, height: 24f, width: 88f);

		var (_, content, viewport) = ScrollAreaBuilder.Create(
			_customPane.transform, 326f, useGrid: true,
			cellSize: new Vector2(TileWidth, TileHeight), columns: 3, flexibleHeight: true
		);
		_localGridContent = content;
		_localEmptyOverlay = ModalBuilder.CreateOverlayLabel(viewport, "No images found.", paddingX: 24f, paddingY: 16f);
		_localEmptyOverlay.gameObject.SetActive(false);
	}

	private void BuildUrlPane(Transform panel) {
		_urlPane = ModalBuilder.CreateFlexPane(panel, "UrlPane");
		_urlInput = InputFieldBuilder.Create(_urlPane.transform, "https://example.com/image.png", 512, height: 40f, multiLine: false);

		GameObject previewFrame = ModalBuilder.CreateRecessedBox(_urlPane.transform, "UrlPreviewFrame", 160f, flexibleHeight: true);

		GameObject pvImgGo = UiPrimitives.CreateChild(previewFrame.transform, "PreviewImage", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(pvImgGo.GetComponent<RectTransform>(), 4f, 4f);
		RawImage previewImg = pvImgGo.GetComponent<RawImage>();
		previewImg.color = Color.white;
		previewImg.raycastTarget = false;
		previewImg.enabled = false;

		TextMeshProUGUI previewStatus = ModalBuilder.CreateOverlayLabel(
			previewFrame.transform,
			"Preview"
		);

		_urlPreview = new PictureUrlPreviewController(
			previewImg,
			previewStatus,
			msg => _statusLabel.text = msg,
			UpdateConfirmInteractable,
			() => _target != null,
			() => _target != null && _target.IsDecal,
			() => _target != null && _target.AllowAnimatedImages
		);

		_urlInput.onValueChanged.AddListener(val => _urlPreview.Trigger(val, immediate: false));
		_urlInput.onSubmit.AddListener(val => _urlPreview.Trigger(val, immediate: true));
	}

	private void BuildDecalScaleRow(Transform panel) {
		_scaleRow = ModalBuilder.CreateRow(panel, "DecalScaleRow", 30f, 12f);
		TextMeshProUGUI scaleLbl = ModalBuilder.CreateSectionHeader(_scaleRow.transform, "Scale");
		LayoutElement scaleLblLe = scaleLbl.gameObject.GetComponent<LayoutElement>();
		scaleLblLe.preferredWidth = 64f;
		scaleLblLe.flexibleWidth = 0f;

		var (slider, valLabel) = SliderBuilder.Create(
			_scaleRow.transform,
			PictureFrameController.MinDecalScale,
			PictureFrameController.MaxDecalScale,
			1.0f,
			val => {
				float snapped = Mathf.Round(val * 20f) / 20f;
				_selectedDecalScale = snapped;
				if (_scaleValueLabel != null) _scaleValueLabel.text = FormatDecalScale(snapped);
				UpdateConfirmInteractable();
			},
			FormatDecalScale,
			height: 28f,
			valuePillWidth: 62f
		);
		_scaleSlider = slider;
		_scaleValueLabel = valLabel;
		_scaleRow.SetActive(false);
	}

	private void SelectFace(bool back) {
		if (_target == null || !_target.HasMultipleFaces) return;
		_target.EditingBackFace = back;
		ButtonBuilder.SetTabActive(_frontTabBtn, !back);
		ButtonBuilder.SetTabActive(_backTabBtn, back);
		_selectedBuiltinIndex = _target.GetCurrentBuiltinIndex();
		_selectedModArtworkKey = _target.GetCurrentModArtworkKey() ?? string.Empty;
		SyncBuiltinTileHighlights();
		UpdateConfirmInteractable();
	}

	private void SwitchTab(PickerTab tab) {
		_tab = tab;
		ButtonBuilder.SetTabActive(_builtinTabBtn, tab == PickerTab.Builtin);
		ButtonBuilder.SetTabActive(_customTabBtn, tab == PickerTab.Custom);
		ButtonBuilder.SetTabActive(_urlTabBtn, tab == PickerTab.ImportUrl);

		_builtinPane.SetActive(tab == PickerTab.Builtin);
		_customPane.SetActive(tab == PickerTab.Custom);
		_urlPane.SetActive(tab == PickerTab.ImportUrl);
		_statusLabel.text = string.Empty;

		if (tab == PickerTab.Builtin) {
			PopulateBuiltinGrid();
		} else if (tab == PickerTab.Custom) {
			PopulateLocalGrid();
		} else if (tab == PickerTab.ImportUrl) {
			_urlInput.Select();
			_urlInput.ActivateInputField();
		}

		UpdateConfirmInteractable();
	}

	private static string FormatDecalScale(float scale) => $"{Mathf.Round(scale * 20f) / 20f:0.00}x";

	private bool HasPendingScaleChange() =>
		_target != null && _target.IsDecal && !Mathf.Approximately(_selectedDecalScale, _target.DecalScale);

	private void UpdateConfirmInteractable() {
		if (_confirmBtn == null) return;
		if (_busy) {
			_confirmBtn.interactable = false;
			return;
		}
		bool hasImageChoice = _tab switch {
			PickerTab.Builtin   => _selectedBuiltinIndex >= 0 || !string.IsNullOrEmpty(_selectedModArtworkKey),
			PickerTab.Custom    => _selectedLocalFile != null,
			PickerTab.ImportUrl => _urlPreview.PreviewedBytes != null || PictureUrlPreviewController.IsValidHttpUrl(_urlInput?.text),
			_ => false
		};
		_confirmBtn.interactable = hasImageChoice || HasPendingScaleChange();
	}

	private void PopulateBuiltinGrid() {
		_thumbnailLoadGeneration++;
		int gen = _thumbnailLoadGeneration;
		UiPrimitives.ClearChildren(_builtinGridContent);
		_builtinTiles.Clear();
		_builtinModArtworkKeys.Clear();

		IReadOnlyList<byte[]> pictures = _target?.GetBuiltinPictures();
		int count = pictures != null ? pictures.Count : 0;
		string groupKey = _target?.BuiltinGroupKey ?? "Default";
		IReadOnlyList<string> modKeys = BuiltinPictureRegistry.GetAllModArtworkKeys();
		var pending = new List<(int idx, string modKey, string key, RawImage img)>(count + modKeys.Count);

		for (int i = 0; i < count; i++) {
			int idx = i;
			string cacheKey = $"builtin_{groupKey}_{idx}";
			Texture2D initial = GetCachedOrPlaceholder(cacheKey);

			var (tile, raw) = TileBuilder.CreatePicture(_builtinGridContent, initial, TileAspect, () => {
				_selectedBuiltinIndex = idx;
				_selectedModArtworkKey = string.Empty;
				SyncBuiltinTileHighlights();
				UpdateConfirmInteractable();
			});
			_builtinTiles.Add(tile);
			TileBuilder.SetSelected(tile, _selectedBuiltinIndex == idx && string.IsNullOrEmpty(_selectedModArtworkKey));

			if (initial == PictureCache.GetPlaceholderTexture()) {
				pending.Add((idx, null, cacheKey, raw));
			}
		}

		for (int m = 0; m < modKeys.Count; m++) {
			string modKey = modKeys[m];
			_builtinModArtworkKeys.Add(modKey);
			string cacheKey = $"modart_{modKey}";
			Texture2D initial = GetCachedOrPlaceholder(cacheKey);

			var (tile, raw) = TileBuilder.CreatePicture(_builtinGridContent, initial, TileAspect, () => {
				_selectedBuiltinIndex = -1;
				_selectedModArtworkKey = modKey;
				SyncBuiltinTileHighlights();
				UpdateConfirmInteractable();
			});
			_builtinTiles.Add(tile);
			TileBuilder.SetSelected(tile, string.Equals(_selectedModArtworkKey, modKey, StringComparison.Ordinal));

			if (initial == PictureCache.GetPlaceholderTexture()) {
				pending.Add((-1, modKey, cacheKey, raw));
			}
		}

		if (pending.Count > 0) {
			StreamBuiltinThumbnailsAsync(gen, pending).Forget();
		}
	}

	private void SyncBuiltinTileHighlights() {
		int vanillaCount = _builtinTiles.Count - _builtinModArtworkKeys.Count;
		for (int i = 0; i < _builtinTiles.Count; i++) {
			bool selected = i < vanillaCount
				? (i == _selectedBuiltinIndex && string.IsNullOrEmpty(_selectedModArtworkKey))
				: string.Equals(_selectedModArtworkKey, _builtinModArtworkKeys[i - vanillaCount], StringComparison.Ordinal);
			TileBuilder.SetSelected(_builtinTiles[i], selected);
		}
	}

	private async UniTaskVoid StreamBuiltinThumbnailsAsync(int gen, List<(int idx, string modKey, string key, RawImage img)> pending) {
		foreach (var item in pending) {
			if (gen != _thumbnailLoadGeneration || _target == null) return;
			byte[] bytes;
			if (!string.IsNullOrEmpty(item.modKey)) {
				if (!BuiltinPictureRegistry.TryGetModArtworkBytes(item.modKey, out bytes)) continue;
			} else {
				IReadOnlyList<byte[]> pictures = _target.GetBuiltinPictures();
				if (pictures == null || item.idx < 0 || item.idx >= pictures.Count) continue;
				bytes = pictures[item.idx];
			}

			Texture2D thumb = GetOrDecodeThumbnail(item.key, bytes);
			ApplyPreviewToTile(item.img, thumb);
			await UniTask.Yield();
		}
	}

	private void PopulateLocalGrid() {
		_thumbnailLoadGeneration++;
		int gen = _thumbnailLoadGeneration;
		UiPrimitives.ClearChildren(_localGridContent);
		_localTiles.Clear();

		_localFolderHeader.text = SignageConfig.CustomPicturesFolder.Value;
		bool allowGifs = _target != null && _target.AllowAnimatedImages;
		List<FileInfo> files = PictureCache.ListUserArtworkFiles(includeGifs: allowGifs);
		_localEmptyOverlay.gameObject.SetActive(files.Count == 0);
		if (files.Count == 0) {
			_selectedLocalFile = null;
			UpdateConfirmInteractable();
			return;
		}

		var pending = new List<(FileInfo file, string key, RawImage img)>(files.Count);
		foreach (FileInfo file in files) {
			FileInfo captured = file;
			string cacheKey = $"file_{captured.FullName}_{captured.LastWriteTimeUtc.Ticks}";
			Texture2D initial = GetCachedOrPlaceholder(cacheKey);

			var (tile, raw) = TileBuilder.CreatePicture(_localGridContent, initial, TileAspect, () => {
				_selectedLocalFile = captured;
				SyncLocalTileHighlights();
				UpdateConfirmInteractable();
			});
			if (string.Equals(captured.Extension, ".gif", StringComparison.OrdinalIgnoreCase)) {
				AttachFormatBadge(tile.transform, "GIF");
			} else if (string.Equals(captured.Extension, ".webp", StringComparison.OrdinalIgnoreCase)) {
				AttachFormatBadge(tile.transform, "WEBP");
			}
			_localTiles.Add((captured, tile));
			bool selected = _selectedLocalFile != null && string.Equals(_selectedLocalFile.FullName, captured.FullName, StringComparison.OrdinalIgnoreCase);
			TileBuilder.SetSelected(tile, selected);

			if (initial == PictureCache.GetPlaceholderTexture()) {
				pending.Add((captured, cacheKey, raw));
			}
		}

		if (pending.Count > 0) {
			StreamLocalThumbnailsAsync(gen, pending).Forget();
		}
		UpdateConfirmInteractable();
	}

	private void SyncLocalTileHighlights() {
		for (int i = 0; i < _localTiles.Count; i++) {
			bool selected = _selectedLocalFile != null
				&& string.Equals(_localTiles[i].file.FullName, _selectedLocalFile.FullName, StringComparison.OrdinalIgnoreCase);
			TileBuilder.SetSelected(_localTiles[i].tile, selected);
		}
	}

	private static void AttachFormatBadge(Transform tileTransform, string text) {
		if (tileTransform == null) return;
		GameObject badgeGo = UiPrimitives.CreateChild(tileTransform, "FormatBadge", typeof(RectTransform), typeof(Image));
		RectTransform rt = badgeGo.GetComponent<RectTransform>();
		rt.anchorMin = new Vector2(1f, 1f);
		rt.anchorMax = new Vector2(1f, 1f);
		rt.pivot = new Vector2(1f, 1f);
		rt.anchoredPosition = new Vector2(-6f, -6f);
		rt.sizeDelta = new Vector2(text.Length > 3 ? 42f : 34f, 18f);

		Image bg = badgeGo.GetComponent<Image>();
		bg.color = new Color(0.06f, 0.08f, 0.11f, 0.86f);
		bg.raycastTarget = false;

		TextMeshProUGUI lbl = UiPrimitives.CreateLabel(badgeGo.transform, text, 10f, UiTheme.AccentOrange, FontStyles.Bold);
		lbl.alignment = TextAlignmentOptions.Center;
		lbl.raycastTarget = false;
		UiPrimitives.StretchFull(lbl.rectTransform);
	}

	private async UniTaskVoid StreamLocalThumbnailsAsync(int gen, List<(FileInfo file, string key, RawImage img)> pending) {
		foreach (var item in pending) {
			if (gen != _thumbnailLoadGeneration || _target == null) return;

			var (raw, rawW, rawH, rawRgba) = await UniTask.RunOnThreadPool(() => {
				try {
					if (!item.file.Exists || item.file.Length > PictureSanitizer.MaxRawSourceBytes) {
						return ((byte[])null, 0, 0, (byte[])null);
					}
					byte[] data = File.ReadAllBytes(item.file.FullName);
					if (!PictureSanitizer.TryReadHeaderDimensions(data, out DetectedImageFormat fmt, out int w, out int h)
						|| w > PictureSanitizer.MaxRawSourceDimension
						|| h > PictureSanitizer.MaxRawSourceDimension) {
						return ((byte[])null, 0, 0, (byte[])null);
					}
					if (fmt == DetectedImageFormat.Gif) {
						if (GifDecoder.TryDecodeFirstFrame(data, PictureSanitizer.MaxGifDimension, out int gw, out int gh, out byte[] rgba)) {
							return ((byte[])null, gw, gh, rgba);
						}
						return ((byte[])null, 0, 0, (byte[])null);
					}
					if (fmt == DetectedImageFormat.WebP) {
						if (WebPDecoder.TryDecodeFirstFrame(data, PictureSanitizer.MaxRawSourceDimension, out int ww, out int wh, out byte[] rgba)) {
							return ((byte[])null, ww, wh, rgba);
						}
						return ((byte[])null, 0, 0, (byte[])null);
					}
					return (data, 0, 0, (byte[])null);
				} catch {
					return ((byte[])null, 0, 0, (byte[])null);
				}
			});

			if (gen != _thumbnailLoadGeneration || _target == null) return;
			if (rawRgba != null && rawW > 0 && rawH > 0) {
				Texture2D thumb = GetOrCreateRawThumbnail(item.key, rawW, rawH, rawRgba);
				ApplyPreviewToTile(item.img, thumb);
			} else if (raw != null) {
				Texture2D thumb = GetOrDecodeThumbnail(item.key, raw);
				ApplyPreviewToTile(item.img, thumb);
			}
			await UniTask.Yield();
		}
	}

	private static Texture2D GetOrCreateRawThumbnail(string key, int width, int height, byte[] rgba32BottomUp) {
		if (ThumbnailCache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
		if (rgba32BottomUp == null || width <= 0 || height <= 0) return null;

		Texture2D full = new(width, height, TextureFormat.RGBA32, mipChain: false);
		full.LoadRawTextureData(rgba32BottomUp);
		full.Apply(updateMipmaps: false, makeNoLongerReadable: false);

		Texture2D thumb = TextureUtility.ResizeIfLarger(full, 256, destroySource: true);
		thumb.wrapMode = TextureWrapMode.Clamp;
		thumb.filterMode = FilterMode.Bilinear;
		thumb.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		ThumbnailCache[key] = thumb;
		return thumb;
	}

	private static Texture2D GetCachedOrPlaceholder(string cacheKey) =>
		ThumbnailCache.TryGetValue(cacheKey, out Texture2D cached) && cached != null
			? cached
			: PictureCache.GetPlaceholderTexture();

	private static void ApplyPreviewToTile(RawImage img, Texture2D thumb) {
		if (img == null || thumb == null) return;
		img.texture = thumb;
		TileBuilder.ApplyCoverUvRect(img, thumb, TileAspect);
	}

	private static Texture2D GetOrDecodeThumbnail(string key, byte[] bytes) {
		if (ThumbnailCache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
		if (bytes == null || bytes.Length == 0) return null;

		Texture2D full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(full, bytes, false)) {
			Destroy(full);
			return null;
		}

		Texture2D thumb = TextureUtility.ResizeIfLarger(full, 256, destroySource: true);
		thumb.wrapMode = TextureWrapMode.Clamp;
		thumb.filterMode = FilterMode.Bilinear;
		thumb.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		ThumbnailCache[key] = thumb;
		return thumb;
	}

	private async UniTaskVoid ConfirmSelectionAsync() {
		if (_busy || _target == null) return;

		switch (_tab) {
			case PickerTab.Builtin:
				ConfirmBuiltinSelection();
				break;
			case PickerTab.Custom:
				await ConfirmLocalFileSelectionAsync();
				break;
			case PickerTab.ImportUrl:
				await ConfirmUrlSelectionAsync();
				break;
		}
	}

	private void ConfirmBuiltinSelection() {
		if (!string.IsNullOrEmpty(_selectedModArtworkKey)) {
			_target.ApplyModArtwork(_selectedModArtworkKey, _selectedDecalScale);
			Close();
			return;
		}
		if (_selectedBuiltinIndex < 0) {
			if (_target.IsDecal) {
				_target.ApplyDecalScaleOnly(_selectedDecalScale);
				Close();
			}
			return;
		}
		_target.ApplyBuiltinPicture(_selectedBuiltinIndex, _selectedDecalScale);
		Close();
	}

	private async UniTask ConfirmLocalFileSelectionAsync() {
		if (_selectedLocalFile == null || !_selectedLocalFile.Exists) {
			if (_target.IsDecal) {
				_target.ApplyDecalScaleOnly(_selectedDecalScale);
				Close();
				return;
			}
			_statusLabel.text = "Select an image.";
			return;
		}
		if (!SignageConfig.EffectiveAllowCustomUploads) {
			_statusLabel.text = "Custom uploads disabled on this server.";
			return;
		}

		byte[] sanitized;
		string hash;
		try {
			byte[] raw = File.ReadAllBytes(_selectedLocalFile.FullName);
			if (!PictureSanitizer.TrySanitizeForUpload(raw, _target.IsDecal, out sanitized, out hash, out string err, allowGif: _target.AllowAnimatedImages)) {
				_statusLabel.text = err;
				return;
			}
		} catch (Exception) {
			_statusLabel.text = "Could not read file.";
			return;
		}

		await UploadAndCloseAsync(hash, sanitized);
	}

	private async UniTask ConfirmUrlSelectionAsync() {
		string url = (_urlInput.text ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(url) && _target.IsDecal) {
			_target.ApplyDecalScaleOnly(_selectedDecalScale);
			Close();
			return;
		}
		if (!SignageConfig.EffectiveAllowCustomUploads) {
			_statusLabel.text = "Custom uploads disabled on this server.";
			return;
		}
		if (_urlPreview.HasReadyPreviewFor(url)) {
			await UploadAndCloseAsync(_urlPreview.PreviewedHash, _urlPreview.PreviewedBytes);
			return;
		}
		if (!PictureUrlPreviewController.IsValidHttpUrl(url)) {
			_statusLabel.text = "Enter a valid URL.";
			return;
		}

		_busy = true;
		UpdateConfirmInteractable();
		_statusLabel.text = "Downloading...";
		try {
			var (ok, bytes, hash, error) = await PictureCache.DownloadAndSanitizeUrlAsync(url, _target.IsDecal, allowGif: _target.AllowAnimatedImages);
			if (_target == null) return;
			if (!ok || bytes == null) {
				_statusLabel.text = error;
				return;
			}

			_statusLabel.text = "Uploading...";
			var (uploadOk, uploadError) = await _target.ApplyCustomPictureAsync(hash, bytes, _selectedDecalScale);
			if (_target == null) return;
			if (!uploadOk) {
				_statusLabel.text = uploadError;
				return;
			}
			Close(force: true);
		} finally {
			_busy = false;
			UpdateConfirmInteractable();
		}
	}

	private async UniTask UploadAndCloseAsync(string hash, byte[] sanitizedBytes) {
		_busy = true;
		UpdateConfirmInteractable();
		_statusLabel.text = "Uploading...";
		try {
			var (ok, error) = await _target.ApplyCustomPictureAsync(hash, sanitizedBytes, _selectedDecalScale);
			if (_target == null) return;
			if (!ok) {
				_statusLabel.text = error;
				return;
			}
			Close(force: true);
		} finally {
			_busy = false;
			UpdateConfirmInteractable();
		}
	}
}
