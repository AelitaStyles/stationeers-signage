// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects.Motherboards;
using Signage.Config;
using Signage.Pictures;
using Signage.UI;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that displays a configurable single-image or multi-slide billboard
/// using Signage's built-in, mod-registered, local custom, or URL-imported artwork.
/// Supports Cover scaling across 1x1, 1x2, and 2x1 consoles, Cut/Crossfade transitions,
/// Auto/Hold/Shuffle playback, and direct IC10 logic control (Setting, Mode).
/// </summary>
public sealed class PictureCircuitboard : CircuitboardBase {
	public readonly List<PictureSlide> Slides = new();
	public int IntervalIndex = PictureBoardState.DefaultIntervalIndex;
	public int TransitionMode; // 0 = Crossfade, 1 = Cut
	public int PlaybackMode;   // 0 = Auto, 1 = Hold, 2 = Shuffle

	// Proximity streaming flag managed by PictureStreamManager
	internal bool IsStreamedIn;

	// Live IC10 overrides (-1 = use configured/automatic value; volatile for off-thread IC10 access)
	private volatile int _logicModeOverride = -1;
	private volatile int _logicSlideOverride = -1;
	private volatile int _currentSlideSnapshot = -1;
	private volatile bool _visualDirty;
	private volatile bool _broadcastDirty;

	// Live screen widgets
	private RawImage _baseImage;
	private RawImage _fadeImage;
	private TextMeshProUGUI _emptyLabel;
	private float _viewportAspect = 1f;

	// Playback & transition state
	private int _currentSlideIndex = -1;
	private int _baseSlideIndex = -1;
	private int _fadeSlideIndex = -1;
	private float _slideTimer;
	private bool _fading;
	private float _fadeElapsed;

	// Config screen pages & widgets
	private GameObject _mainConfigPage;
	private GameObject _settingsConfigPage;
	private TextMeshProUGUI _countBadge;
	private Button _addBtn;
	private Button _editBtn;
	private Button _upBtn;
	private Button _downBtn;
	private Button _deleteBtn;
	private RectTransform _slideListContent;
	private readonly List<Button> _slideButtons = new();
	private readonly List<Texture2D> _slideThumbTextures = new();
	private int _selectedSlideIndex = -1;
	private TMP_Dropdown _intervalDropdown;
	private TMP_Dropdown _transitionDropdown;
	private TMP_Dropdown _playbackDropdown;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected override float MainReferenceSize => 400f;

	private int EffectivePlaybackMode => _logicModeOverride >= 0 ? _logicModeOverride : PlaybackMode;

	internal bool HasCustomBlobSlides {
		get {
			for (int i = 0; i < Slides.Count; i++) {
				if (Slides[i].Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(Slides[i].Key)) {
					return true;
				}
			}
			return false;
		}
	}

	internal Vector3 StreamPosition {
		get {
			Assets.Scripts.Objects.Electrical.Console console = HostConsole;
			return console != null ? console.transform.position : transform.position;
		}
	}

	protected override void OnBoardReady() {
		PictureStreamManager.RegisterBoard(this);
		if (HasCustomBlobSlides) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	protected override void OnDestroy() {
		PictureStreamManager.UnregisterBoard(this);
		base.OnDestroy();
	}

	protected override void BuildMainScreen(RectTransform viewport) {
		var (stage, _) = ScreenBuilder.CreateRoundedSurface(viewport, new Color(0.05f, 0.06f, 0.08f, 1f), "Stage");
		UnityEngine.UI.Mask mask = stage.gameObject.AddComponent<UnityEngine.UI.Mask>();
		mask.showMaskGraphic = true;

		GameObject baseGo = UiPrimitives.CreateChild(stage, "SlideBase", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(baseGo.GetComponent<RectTransform>());
		_baseImage = baseGo.GetComponent<RawImage>();
		_baseImage.raycastTarget = false;
		baseGo.SetActive(false);

		GameObject fadeGo = UiPrimitives.CreateChild(stage, "SlideFade", typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(fadeGo.GetComponent<RectTransform>());
		_fadeImage = fadeGo.GetComponent<RawImage>();
		_fadeImage.raycastTarget = false;
		fadeGo.SetActive(false);

		_emptyLabel = UiPrimitives.CreateLabel(stage, "NO PICTURES", 28f, new Color(0.45f, 0.50f, 0.56f, 1f), FontStyles.Bold);
		_emptyLabel.alignment = TextAlignmentOptions.Center;
		_emptyLabel.raycastTarget = false;
		UiPrimitives.StretchFull(_emptyLabel.rectTransform, paddingX: 20f, paddingY: 20f);

		SnapToCurrentSlide();
	}

	protected override void BuildConfigScreen(RectTransform viewport) {
		// --- Page 1: Slide List ---
		_mainConfigPage = ScreenBuilder.CreatePage(viewport, "MainConfigPage");
		var (hdr, _) = ScreenBuilder.CreateHeader(_mainConfigPage.transform, "Picture");
		_countBadge = UiPrimitives.CreateLabel(hdr.transform, "0 / 16", 13f, new Color(0.68f, 0.74f, 0.80f, 1f), FontStyles.Bold);
		_countBadge.alignment = TextAlignmentOptions.MidlineRight;
		UiPrimitives.SetFixedSize(_countBadge.gameObject.AddComponent<LayoutElement>(), width: 56f, height: 28f);
		ScreenButtonBuilder.CreateIconButton(
			hdr.transform, "Settings", ScreenAssets.SettingsGear, () => ShowSettingsPage(true),
			size: 30f, ScreenVariant.Neutral);

		GameObject actionRow = ScreenBuilder.CreateRow(_mainConfigPage.transform, "ActionRow", height: 32f, spacing: 5f);
		_addBtn = ScreenButtonBuilder.Create(actionRow.transform, "+ ADD", () => {
			if (Slides.Count < PictureBoardState.MaxSlides) {
				PicturePickerUI.OpenForSlide(this, -1);
			}
		}, height: 32f, width: -1f, ScreenVariant.Success);
		_editBtn = ScreenButtonBuilder.Create(actionRow.transform, "EDIT", () => {
			if (_selectedSlideIndex >= 0 && _selectedSlideIndex < Slides.Count) {
				PicturePickerUI.OpenForSlide(this, _selectedSlideIndex);
			}
		}, height: 32f, width: 58f, ScreenVariant.Neutral);
		_upBtn = ScreenButtonBuilder.Create(actionRow.transform, "▲", () => MoveSelectedSlide(-1), height: 32f, width: 32f, ScreenVariant.Neutral);
		_downBtn = ScreenButtonBuilder.Create(actionRow.transform, "▼", () => MoveSelectedSlide(1), height: 32f, width: 32f, ScreenVariant.Neutral);
		_deleteBtn = ScreenButtonBuilder.Create(actionRow.transform, "DEL", DeleteSelectedSlide, height: 32f, width: 48f, ScreenVariant.Danger);

		var (_, content, _, _) = ScreenListBuilder.Create(_mainConfigPage.transform, height: -1f);
		_slideListContent = content;
		RebuildSlideList();

		// --- Page 2: Slideshow Settings ---
		_settingsConfigPage = ScreenBuilder.CreatePage(viewport, "SettingsConfigPage");
		var (settingsHdr, _) = ScreenBuilder.CreateHeader(_settingsConfigPage.transform, "Picture Settings");
		ScreenButtonBuilder.Create(settingsHdr.transform, "BACK", () => ShowSettingsPage(false), height: 28f, width: 78f, ScreenVariant.Neutral);

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Slide Interval");
		_intervalDropdown = ScreenInputBuilder.CreateDropdown(_settingsConfigPage.transform, PictureBoardState.IntervalPresetLabels, idx => {
			int next = Mathf.Clamp(idx, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1);
			if (IntervalIndex == next) return;
			IntervalIndex = next;
			_slideTimer = 0f;
			BroadcastConfig();
		}, height: 34f);
		_intervalDropdown.SetValueWithoutNotify(Mathf.Clamp(IntervalIndex, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1));

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Transition");
		_transitionDropdown = ScreenInputBuilder.CreateDropdown(_settingsConfigPage.transform, PictureBoardState.TransitionLabels, idx => {
			int next = Mathf.Clamp(idx, 0, PictureBoardState.TransitionLabels.Length - 1);
			if (TransitionMode == next) return;
			TransitionMode = next;
			BroadcastConfig();
		}, height: 34f);
		_transitionDropdown.SetValueWithoutNotify(Mathf.Clamp(TransitionMode, 0, PictureBoardState.TransitionLabels.Length - 1));

		ScreenBuilder.CreateSectionHeader(_settingsConfigPage.transform, "Playback Mode");
		_playbackDropdown = ScreenInputBuilder.CreateDropdown(_settingsConfigPage.transform, PictureBoardState.PlaybackModeLabels, idx => {
			int next = Mathf.Clamp(idx, 0, PictureBoardState.PlaybackModeLabels.Length - 1);
			if (PlaybackMode == next) return;
			PlaybackMode = next;
			_slideTimer = 0f;
			BroadcastConfig();
		}, height: 34f);
		_playbackDropdown.SetValueWithoutNotify(Mathf.Clamp(PlaybackMode, 0, PictureBoardState.PlaybackModeLabels.Length - 1));

		ShowSettingsPage(false);
	}

	private void ShowSettingsPage(bool showSettings) {
		if (_mainConfigPage != null) _mainConfigPage.SetActive(!showSettings);
		if (_settingsConfigPage != null) _settingsConfigPage.SetActive(showSettings);
	}

	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			ShowSettingsPage(false);
			RebuildSlideList();
		}
	}

	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		_viewportAspect = virtualSize.x / virtualSize.y;
		ApplyCoverUv(_baseImage);
		ApplyCoverUv(_fadeImage);
	}

	/// <summary>
	/// Applies a slide chosen in <see cref="PicturePickerUI"/>, either appending (<c>slideIndex &lt; 0</c>)
	/// or replacing the existing slide at <paramref name="slideIndex"/>.
	/// </summary>
	internal void ApplyPickedSlide(int slideIndex, PictureSlide slide) {
		if (slideIndex < 0) {
			if (Slides.Count >= PictureBoardState.MaxSlides) return;
			Slides.Add(slide);
			_selectedSlideIndex = Slides.Count - 1;
		} else if (slideIndex < Slides.Count) {
			Slides[slideIndex] = slide;
			_selectedSlideIndex = slideIndex;
		} else {
			return;
		}

		if (slide.Source == PictureSourceKind.CustomBlob) {
			PictureStreamManager.RequestImmediateCheck();
		}

		RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	private void MoveSelectedSlide(int delta) {
		int from = _selectedSlideIndex;
		int to = from + delta;
		if (from < 0 || from >= Slides.Count || to < 0 || to >= Slides.Count) return;

		(Slides[from], Slides[to]) = (Slides[to], Slides[from]);
		_selectedSlideIndex = to;
		if (_currentSlideIndex == from) {
			_currentSlideIndex = to;
		} else if (_currentSlideIndex == to) {
			_currentSlideIndex = from;
		}
		_currentSlideSnapshot = _currentSlideIndex;

		RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	private void DeleteSelectedSlide() {
		if (_selectedSlideIndex < 0 || _selectedSlideIndex >= Slides.Count) return;
		Slides.RemoveAt(_selectedSlideIndex);
		if (Slides.Count == 0) {
			_selectedSlideIndex = -1;
			_currentSlideIndex = -1;
		} else {
			_selectedSlideIndex = Mathf.Clamp(_selectedSlideIndex, 0, Slides.Count - 1);
			_currentSlideIndex = Mathf.Clamp(_currentSlideIndex, 0, Slides.Count - 1);
		}
		_currentSlideSnapshot = _currentSlideIndex;

		RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	private void RebuildSlideList() {
		if (_slideListContent == null) return;
		UiPrimitives.ClearChildren(_slideListContent);
		_slideButtons.Clear();
		_slideThumbTextures.Clear();

		if (_selectedSlideIndex >= Slides.Count) {
			_selectedSlideIndex = Slides.Count - 1;
		}

		List<int> indices = new(Slides.Count);
		for (int i = 0; i < Slides.Count; i++) {
			indices.Add(i);
		}

		void AddSlideButton(Transform parent, int captured) {
			PictureSlide slide = Slides[captured];
			Texture2D thumb = ResolveSlideTexture(slide);
			string label = slide.GetDisplayLabel(captured + 1);
			Button btn = ScreenListBuilder.CreateItem(parent, label, thumb, () => {
				_selectedSlideIndex = captured;
				SyncSlideSelection();
			}, selected: captured == _selectedSlideIndex, height: 34f);
			_slideButtons.Add(btn);
			_slideThumbTextures.Add(thumb);
		}

		if (IsConfigWide) {
			ScreenListBuilder.PopulateTwoColumn(_slideListContent, indices, AddSlideButton, rowHeight: 34f, spacing: 6f, rowPrefix: "SlidePair");
		} else {
			for (int i = 0; i < indices.Count; i++) {
				AddSlideButton(_slideListContent, indices[i]);
			}
		}

		if (_countBadge != null) {
			_countBadge.text = $"{Slides.Count} / {PictureBoardState.MaxSlides}";
		}
		SyncSlideSelection();
	}

	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		RebuildSlideList();
	}

	private void SyncSlideSelection() {
		for (int i = 0; i < _slideButtons.Count; i++) {
			ScreenListBuilder.SetItemSelected(_slideButtons[i], i == _selectedSlideIndex);
		}
		bool hasSel = _selectedSlideIndex >= 0 && _selectedSlideIndex < Slides.Count;
		if (_addBtn != null) _addBtn.interactable = Slides.Count < PictureBoardState.MaxSlides;
		if (_editBtn != null) _editBtn.interactable = hasSel;
		if (_upBtn != null) _upBtn.interactable = hasSel && _selectedSlideIndex > 0;
		if (_downBtn != null) _downBtn.interactable = hasSel && _selectedSlideIndex < Slides.Count - 1;
		if (_deleteBtn != null) _deleteBtn.interactable = hasSel;
	}

	private void SyncSettingsDropdowns() {
		if (_intervalDropdown != null) {
			_intervalDropdown.SetValueWithoutNotify(Mathf.Clamp(IntervalIndex, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1));
		}
		if (_transitionDropdown != null) {
			_transitionDropdown.SetValueWithoutNotify(Mathf.Clamp(TransitionMode, 0, PictureBoardState.TransitionLabels.Length - 1));
		}
		if (_playbackDropdown != null) {
			_playbackDropdown.SetValueWithoutNotify(Mathf.Clamp(PlaybackMode, 0, PictureBoardState.PlaybackModeLabels.Length - 1));
		}
	}

	private void Update() {
		if (_broadcastDirty) {
			_broadcastDirty = false;
			BroadcastConfig();
		}
		if (_visualDirty) {
			_visualDirty = false;
			ApplyLogicVisualUpdate();
		}

		if (!IsScreenVisibleToPlayer()) return;

		if (Slides.Count == 0) {
			if (_currentSlideIndex != -1) {
				SnapToCurrentSlide();
			}
			return;
		}

		AdvanceSlideAnimation(_baseSlideIndex, Time.deltaTime);
		if (_fading) {
			AdvanceSlideAnimation(_fadeSlideIndex, Time.deltaTime);
			_fadeElapsed += Time.deltaTime;
			float t = Mathf.Clamp01(_fadeElapsed / PictureBoardState.CrossfadeDurationSeconds);
			float smooth = t * t * (3f - 2f * t);
			if (_fadeImage != null) {
				_fadeImage.color = new Color(1f, 1f, 1f, smooth);
			}
			if (_fadeElapsed >= PictureBoardState.CrossfadeDurationSeconds) {
				FinishCrossfade();
			}
		}

		int pinned = _logicSlideOverride;
		if (pinned >= 0) {
			int target = Mathf.Clamp(pinned, 0, Slides.Count - 1);
			if (_currentSlideIndex != target) {
				TransitionToSlide(target);
			}
			return;
		}

		if (_currentSlideIndex < 0 || _currentSlideIndex >= Slides.Count) {
			SnapToCurrentSlide();
		}

		if (Slides.Count <= 1 || EffectivePlaybackMode == 1) {
			return;
		}

		int intervalIdx = Mathf.Clamp(IntervalIndex, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1);
		float interval = PictureBoardState.IntervalPresetsSeconds[intervalIdx];
		_slideTimer += Time.deltaTime;
		if (_slideTimer >= interval) {
			_slideTimer = 0f;
			int next = PickNextSlideIndex();
			TransitionToSlide(next);
		}
	}

	private int PickNextSlideIndex() {
		if (Slides.Count <= 1) return 0;
		if (EffectivePlaybackMode == 2) {
			int pick = UnityEngine.Random.Range(0, Slides.Count - 1);
			return pick >= _currentSlideIndex ? pick + 1 : pick;
		}
		return (_currentSlideIndex + 1) % Slides.Count;
	}

	private void ApplyLogicVisualUpdate() {
		if (!ScreensBuilt || Slides.Count == 0) return;
		int pinned = _logicSlideOverride;
		if (pinned >= 0) {
			int target = Mathf.Clamp(pinned, 0, Slides.Count - 1);
			if (_currentSlideIndex != target) {
				TransitionToSlide(target);
			}
		}
	}

	private void SnapToCurrentSlide() {
		if (!ScreensBuilt) return;
		_fading = false;
		_fadeElapsed = 0f;
		_fadeSlideIndex = -1;
		_slideTimer = 0f;

		if (Slides.Count == 0) {
			_currentSlideIndex = -1;
			_baseSlideIndex = -1;
			_currentSlideSnapshot = -1;
			if (_baseImage != null) _baseImage.gameObject.SetActive(false);
			if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
			if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(true);
			return;
		}

		int target = _logicSlideOverride >= 0
			? Mathf.Clamp(_logicSlideOverride, 0, Slides.Count - 1)
			: (_currentSlideIndex >= 0 && _currentSlideIndex < Slides.Count ? _currentSlideIndex : 0);

		_currentSlideIndex = target;
		_baseSlideIndex = target;
		_currentSlideSnapshot = target;

		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);
		if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
		if (_baseImage != null) {
			BindSlideToImage(_baseImage, Slides[target], alpha: 1f);
			_baseImage.gameObject.SetActive(true);
		}
	}

	private void TransitionToSlide(int targetIndex) {
		if (!ScreensBuilt || targetIndex < 0 || targetIndex >= Slides.Count) return;

		if (_fading) {
			FinishCrossfade();
		}

		_currentSlideIndex = targetIndex;
		_currentSlideSnapshot = targetIndex;

		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);

		bool useFade = TransitionMode == 0 && _baseImage != null && _baseImage.gameObject.activeSelf && _fadeImage != null;
		if (!useFade) {
			_baseSlideIndex = targetIndex;
			if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
			if (_baseImage != null) {
				BindSlideToImage(_baseImage, Slides[targetIndex], alpha: 1f);
				_baseImage.gameObject.SetActive(true);
			}
			return;
		}

		_fadeSlideIndex = targetIndex;
		_fadeElapsed = 0f;
		_fading = true;
		BindSlideToImage(_fadeImage, Slides[targetIndex], alpha: 0f);
		_fadeImage.gameObject.SetActive(true);
	}

	private void FinishCrossfade() {
		_fading = false;
		_fadeElapsed = 0f;
		if (_fadeImage != null && _baseImage != null && _fadeSlideIndex >= 0) {
			_baseSlideIndex = _fadeSlideIndex;
			_baseImage.texture = _fadeImage.texture;
			_baseImage.uvRect = _fadeImage.uvRect;
			_baseImage.color = Color.white;
			_baseImage.gameObject.SetActive(true);
		}
		_fadeSlideIndex = -1;
		if (_fadeImage != null) {
			_fadeImage.gameObject.SetActive(false);
		}
	}

	private void BindSlideToImage(RawImage img, PictureSlide slide, float alpha) {
		if (img == null) return;
		if (slide.Source == PictureSourceKind.CustomBlob) {
			AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(slide.Key);
			if (anim != null && anim.IsFiniteLoop && anim.HasFinished) {
				anim.ResetToFirstFrame();
			}
		}
		img.texture = ResolveSlideTexture(slide);
		img.color = new Color(1f, 1f, 1f, alpha);
		ApplyCoverUv(img);
	}

	private void AdvanceSlideAnimation(int slideIndex, float deltaTime) {
		if (slideIndex < 0 || slideIndex >= Slides.Count) return;
		PictureSlide slide = Slides[slideIndex];
		if (slide.Source != PictureSourceKind.CustomBlob) return;
		AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(slide.Key);
		anim?.Advance(deltaTime);
	}

	private void ApplyCoverUv(RawImage img) => UiPrimitives.ApplyCoverUv(img, _viewportAspect);

	private static Texture2D ResolveSlideTexture(PictureSlide slide) {
		switch (slide.Source) {
			case PictureSourceKind.CustomBlob: {
				AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(slide.Key);
				if (anim != null && anim.Texture != null) return anim.Texture;
				Texture2D loaded = PictureCache.TryGetLoadedTexture(slide.Key);
				return loaded != null ? loaded : PictureCache.GetPlaceholderTexture();
			}
			case PictureSourceKind.ModArtwork: {
				Texture2D art = BuiltinPictureRegistry.GetModArtworkTexture(slide.Key);
				return art != null ? art : PictureCache.GetPlaceholderTexture();
			}
			default: {
				Texture2D builtin = BuiltinPictureRegistry.GetBuiltinTexture(slide.BuiltinIndex);
				return builtin != null ? builtin : PictureCache.GetPlaceholderTexture();
			}
		}
	}

	/// <summary>
	/// Called by <see cref="PictureStreamManager"/> when a custom artwork blob finishes decoding.
	/// </summary>
	internal void OnStreamedTextureAvailable(string hash, Texture2D tex) {
		if (!ScreensBuilt || tex == null || string.IsNullOrEmpty(hash)) return;

		if (_baseImage != null && _baseSlideIndex >= 0 && _baseSlideIndex < Slides.Count) {
			PictureSlide s = Slides[_baseSlideIndex];
			if (s.Source == PictureSourceKind.CustomBlob && s.Key == hash) {
				if (_baseImage.texture != tex) {
					_baseImage.texture = tex;
					ApplyCoverUv(_baseImage);
				}
			}
		}
		if (_fadeImage != null && _fading && _fadeSlideIndex >= 0 && _fadeSlideIndex < Slides.Count) {
			PictureSlide s = Slides[_fadeSlideIndex];
			if (s.Source == PictureSourceKind.CustomBlob && s.Key == hash) {
				if (_fadeImage.texture != tex) {
					_fadeImage.texture = tex;
					ApplyCoverUv(_fadeImage);
				}
			}
		}
		if (!IsNormalMode) {
			bool thumbNeedsUpdate = false;
			for (int i = 0; i < Slides.Count; i++) {
				if (Slides[i].Source == PictureSourceKind.CustomBlob && Slides[i].Key == hash) {
					if (i >= _slideThumbTextures.Count || _slideThumbTextures[i] != tex) {
						thumbNeedsUpdate = true;
						break;
					}
				}
			}
			if (thumbNeedsUpdate) {
				RebuildSlideList();
			}
		}
	}

	/// <summary>
	/// Called by <see cref="PictureStreamManager"/> when the camera leaves streaming range so evicted textures are unbound.
	/// </summary>
	internal void OnStreamedOut() {
		if (!ScreensBuilt) return;
		Texture2D placeholder = PictureCache.GetPlaceholderTexture();

		if (_baseImage != null && _baseSlideIndex >= 0 && _baseSlideIndex < Slides.Count
			&& Slides[_baseSlideIndex].Source == PictureSourceKind.CustomBlob) {
			_baseImage.texture = placeholder;
			ApplyCoverUv(_baseImage);
		}
		if (_fadeImage != null && _fading && _fadeSlideIndex >= 0 && _fadeSlideIndex < Slides.Count
			&& Slides[_fadeSlideIndex].Source == PictureSourceKind.CustomBlob) {
			_fadeImage.texture = placeholder;
			ApplyCoverUv(_fadeImage);
		}
		if (!IsNormalMode) {
			RebuildSlideList();
		}
	}

	// --- IC10 direct Console logic ---

	public override bool CanLogicRead(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting;

	public override bool CanLogicWrite(LogicType logicType) =>
		logicType is LogicType.Mode or LogicType.Setting;

	public override double GetLogicValue(LogicType logicType) => logicType switch {
		LogicType.Mode => EffectivePlaybackMode,
		LogicType.Setting => _currentSlideSnapshot,
		_ => 0.0
	};

	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = ClampLogicToInt(value);
		bool changed = false;

		switch (logicType) {
			case LogicType.Mode:
				int nextMode = iv < 0 ? -1 : Mathf.Clamp(iv, 0, PictureBoardState.PlaybackModeLabels.Length - 1);
				if (_logicModeOverride != nextMode) {
					_logicModeOverride = nextMode;
					changed = true;
				}
				break;
			case LogicType.Setting:
				int nextSlide = iv < 0 ? -1 : Mathf.Clamp(iv, 0, PictureBoardState.MaxSlides - 1);
				if (_logicSlideOverride != nextSlide) {
					_logicSlideOverride = nextSlide;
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
		SyncSettingsDropdowns();
		RebuildSlideList();
		SnapToCurrentSlide();
		if (HasCustomBlobSlides) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	public override string SerializePayload() =>
		PictureBoardState.SerializePayload(Slides, IntervalIndex, TransitionMode, PlaybackMode, _logicModeOverride, _logicSlideOverride);

	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		int savedMode = _logicModeOverride;
		int savedSlide = _logicSlideOverride;
		DeserializePayload(payload);
		_logicModeOverride = savedMode;
		_logicSlideOverride = savedSlide;

		// Reject custom blob slides that are disallowed or not cached on the server;
		// CircuitboardConfigMessage echoes the authoritative payload back to the sender when stripped.
		bool uploadsAllowed = SignageConfig.IsConnectionAllowedToUpload(senderHostId);
		for (int i = Slides.Count - 1; i >= 0; i--) {
			PictureSlide s = Slides[i];
			if (s.Source == PictureSourceKind.CustomBlob
				&& (!uploadsAllowed || !PictureCache.HasCachedBlob(s.Key))) {
				Slides.RemoveAt(i);
			}
		}
	}

	public override void DeserializePayload(string payload) {
		int lm = _logicModeOverride;
		int ls = _logicSlideOverride;
		if (PictureBoardState.TryDeserializePayload(payload, Slides, ref IntervalIndex, ref TransitionMode, ref PlaybackMode, ref lm, ref ls)) {
			_logicModeOverride = lm;
			_logicSlideOverride = ls;
		}
	}
}
