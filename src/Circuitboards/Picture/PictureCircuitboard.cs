// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Threading;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Motherboards;
using Signage.Core;
using Signage.Pictures;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Console circuitboard that displays a configurable single-image or multi-slide billboard
/// using Signage's built-in, mod-registered, local custom, or URL-imported artwork.
/// Supports Cover scaling across 1x1, 1x2, and 2x1 consoles, Cut/Crossfade transitions,
/// Auto/Hold/Shuffle playback, and direct IC10 logic control (Open, Activate, Setting, Mode).
/// </summary>
public sealed class PictureCircuitboard : CircuitboardBase {
	public List<PictureSlide> Slides { get; } = new();
	public int IntervalIndex { get; set; } = PictureBoardState.DefaultIntervalIndex;
	public int TransitionMode { get; set; } // 0 = Crossfade, 1 = Cut
	public int PlaybackMode { get; set; }   // 0 = Auto, 1 = Hold, 2 = Shuffle

	// Proximity streaming flag managed by PictureStreamManager
	internal bool IsStreamedIn;

	// Thread-safe IC10 snapshots and main-thread pending commands
	private volatile int _playbackModeSnapshot;
	private volatile int _currentSlideSnapshot = -1;
	private volatile bool _isNormalModeSnapshot = true;
	private volatile bool _lastLogicActivate;
	private int _pendingPlaybackMode = -1;
	private int _pendingTargetSlide = -1;
	private int _pendingConfigMode = -1;
	private int _pendingHoldAdvance;
	private volatile bool _broadcastDirty;

	// Live screen & playback state
	private PictureSlideStage _stage;
	private int _currentSlideIndex = -1;
	private float _slideTimer;

	private PictureBoardConfigScreen _configScreen;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected override float MainReferenceSize => 400f;

	internal bool HasCustomBlobSlides {
		get {
			for (int i = 0; i < Slides.Count; i++) {
				if (Slides[i].Source == PictureSourceKind.CustomBlob && PictureSanitiser.IsValidHash(Slides[i].Key)) {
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

	/// <inheritdoc />
	protected override void OnBoardReady() {
		PictureStreamManager.RegisterBoard(this);
		if (HasCustomBlobSlides) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	/// <inheritdoc />
	protected override void OnDestroy() {
		PictureStreamManager.UnregisterBoard(this);
		base.OnDestroy();
	}

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		_stage = new PictureSlideStage();
		_stage.Build(viewport);
		SnapToCurrentSlide();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new PictureBoardConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		_isNormalModeSnapshot = isNormal;
		if (!isNormal) {
			_configScreen?.ShowSettingsPage(false);
			_configScreen?.RebuildSlideList();
		}
	}

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		if (virtualSize.x <= 1f || virtualSize.y <= 1f) return;
		_stage?.UpdateAspect(virtualSize.x / virtualSize.y);
	}

	/// <inheritdoc />
	protected override void OnConfigViewportSizeChanged(Vector2 virtualSize) {
		_configScreen?.RebuildSlideList();
	}

	/// <summary>Selects a slideshow interval preset index and broadcasts the change.</summary>
	internal void SetIntervalIndex(int idx) {
		int next = Mathf.Clamp(idx, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1);
		if (IntervalIndex == next) return;
		IntervalIndex = next;
		_slideTimer = 0f;
		BroadcastConfig();
	}

	/// <summary>Selects the slide transition mode (crossfade or cut) and broadcasts the change.</summary>
	internal void SetTransitionMode(int idx) {
		int next = Mathf.Clamp(idx, 0, PictureBoardState.TransitionLabels.Length - 1);
		if (TransitionMode == next) return;
		TransitionMode = next;
		BroadcastConfig();
	}

	/// <summary>Selects the playback mode (auto, hold, or shuffle) and broadcasts the change.</summary>
	internal void SetPlaybackMode(int idx) {
		int next = Mathf.Clamp(idx, 0, PictureBoardState.PlaybackModeLabels.Length - 1);
		if (PlaybackMode == next) return;
		PlaybackMode = next;
		_playbackModeSnapshot = next;
		_slideTimer = 0f;
		BroadcastConfig();
	}

	/// <summary>
	/// Applies a slide chosen in <see cref="UI.PicturePickerUI"/>, either appending (<c>slideIndex &lt; 0</c>)
	/// or replacing the existing slide at <paramref name="slideIndex"/>.
	/// </summary>
	internal void ApplyPickedSlide(int slideIndex, PictureSlide slide) {
		if (slideIndex < 0) {
			if (Slides.Count >= PictureBoardState.MaxSlides) return;
			Slides.Add(slide);
			if (_configScreen != null) _configScreen.SelectedSlideIndex = Slides.Count - 1;
		} else if (slideIndex < Slides.Count) {
			Slides[slideIndex] = slide;
			if (_configScreen != null) _configScreen.SelectedSlideIndex = slideIndex;
		} else {
			return;
		}

		if (slide.Source == PictureSourceKind.CustomBlob) {
			PictureStreamManager.RequestImmediateCheck();
		}

		_configScreen?.RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	/// <summary>Reorders the currently selected slide up or down by <paramref name="delta"/> positions.</summary>
	internal void MoveSelectedSlide(int delta) {
		if (_configScreen == null) return;
		int from = _configScreen.SelectedSlideIndex;
		int to = from + delta;
		if (from < 0 || from >= Slides.Count || to < 0 || to >= Slides.Count) return;

		(Slides[from], Slides[to]) = (Slides[to], Slides[from]);
		_configScreen.SelectedSlideIndex = to;
		if (_currentSlideIndex == from) {
			_currentSlideIndex = to;
		} else if (_currentSlideIndex == to) {
			_currentSlideIndex = from;
		}
		_currentSlideSnapshot = _currentSlideIndex;

		_configScreen.RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	/// <summary>Deletes the currently selected slide, clamping selection and playback indices.</summary>
	internal void DeleteSelectedSlide() {
		if (_configScreen == null) return;
		int idx = _configScreen.SelectedSlideIndex;
		if (idx < 0 || idx >= Slides.Count) return;

		Slides.RemoveAt(idx);
		if (Slides.Count == 0) {
			_configScreen.SelectedSlideIndex = -1;
			_currentSlideIndex = -1;
		} else {
			_configScreen.SelectedSlideIndex = Mathf.Clamp(idx, 0, Slides.Count - 1);
			_currentSlideIndex = Mathf.Clamp(_currentSlideIndex, 0, Slides.Count - 1);
		}
		_currentSlideSnapshot = _currentSlideIndex;

		_configScreen.RebuildSlideList();
		SnapToCurrentSlide();
		BroadcastConfig();
	}

	private void Update() {
		FlushPendingLogicFlags();
		if (!IsScreenVisibleToPlayer()) return;

		if (Slides.Count == 0) {
			if (_currentSlideIndex != -1) SnapToCurrentSlide();
			return;
		}

		_stage?.TickAnimationsAndCrossfade(Slides, Time.deltaTime);
		AdvanceSlidePlayback(Time.deltaTime);
	}

	private void FlushPendingLogicFlags() {
		ApplyPendingConfigMode();
		ApplyPendingPlaybackMode();
		ApplyPendingSlideCommands();
		if (_broadcastDirty) {
			_broadcastDirty = false;
			BroadcastConfig();
		}
	}

	private void ApplyPendingConfigMode() {
		int wantConfig = Interlocked.Exchange(ref _pendingConfigMode, -1);
		if (wantConfig < 0) return;

		Assets.Scripts.Objects.Electrical.Console console = HostConsole;
		if (console != null && console.InteractActivate != null && console.InteractActivate.State != wantConfig) {
			OnServer.Interact(console.InteractActivate, wantConfig);
		}
	}

	private void ApplyPendingPlaybackMode() {
		int nextMode = Interlocked.Exchange(ref _pendingPlaybackMode, -1);
		if (nextMode < 0 || PlaybackMode == nextMode) return;

		PlaybackMode = nextMode;
		_playbackModeSnapshot = nextMode;
		_slideTimer = 0f;
		_configScreen?.SyncSettingsDropdowns();
		_broadcastDirty = true;
	}

	private void ApplyPendingSlideCommands() {
		int targetSlide = Interlocked.Exchange(ref _pendingTargetSlide, -1);
		int advances = Interlocked.Exchange(ref _pendingHoldAdvance, 0);
		if (Slides.Count == 0) return;

		if (targetSlide >= 0) {
			ApplySlideJump(Mathf.Clamp(targetSlide, 0, Slides.Count - 1));
			return;
		}

		if (advances > 0 && PlaybackMode == 1 && Slides.Count > 1) {
			int start = _currentSlideIndex >= 0 ? _currentSlideIndex : 0;
			ApplySlideJump((start + advances) % Slides.Count);
		}
	}

	private void ApplySlideJump(int target) {
		_slideTimer = 0f;
		if (_currentSlideIndex == target) return;

		if (ScreensBuilt && _stage != null) {
			TransitionToSlide(target);
		} else {
			_currentSlideIndex = target;
			_currentSlideSnapshot = target;
		}

		if (PlaybackMode == 1) {
			_broadcastDirty = true;
		}
	}

	private void AdvanceSlidePlayback(float deltaTime) {
		if (_currentSlideIndex < 0 || _currentSlideIndex >= Slides.Count) {
			SnapToCurrentSlide();
		}

		if (Slides.Count <= 1 || PlaybackMode == 1) return;

		int intervalIdx = Mathf.Clamp(IntervalIndex, 0, PictureBoardState.IntervalPresetsSeconds.Length - 1);
		_slideTimer += deltaTime;
		if (_slideTimer >= PictureBoardState.IntervalPresetsSeconds[intervalIdx]) {
			_slideTimer = 0f;
			TransitionToSlide(PickNextSlideIndex());
		}
	}

	private int PickNextSlideIndex() {
		if (Slides.Count <= 1) return 0;
		if (PlaybackMode == 2) {
			int pick = Random.Range(0, Slides.Count - 1);
			return pick >= _currentSlideIndex ? pick + 1 : pick;
		}
		return (_currentSlideIndex + 1) % Slides.Count;
	}

	private void SnapToCurrentSlide() {
		if (!ScreensBuilt || _stage == null) return;
		_slideTimer = 0f;

		if (Slides.Count == 0) {
			_currentSlideIndex = -1;
			_currentSlideSnapshot = -1;
			_stage.ShowEmpty();
			return;
		}

		int target = _currentSlideIndex >= 0 && _currentSlideIndex < Slides.Count ? _currentSlideIndex : 0;
		_currentSlideIndex = target;
		_currentSlideSnapshot = target;
		_stage.SnapToSlide(Slides, target);
	}

	private void TransitionToSlide(int targetIndex) {
		if (!ScreensBuilt || _stage == null || targetIndex < 0 || targetIndex >= Slides.Count) return;
		_currentSlideIndex = targetIndex;
		_currentSlideSnapshot = targetIndex;
		_stage.TransitionToSlide(Slides, targetIndex, allowCrossfade: TransitionMode == 0);
	}

	/// <summary>Resolves the display texture for <paramref name="slide"/>, falling back to the placeholder.</summary>
	internal static Texture2D ResolveSlideTexture(PictureSlide slide) =>
		PictureSlideStage.ResolveSlideTexture(slide);

	/// <summary>Called by <see cref="PictureStreamManager"/> when a custom artwork blob finishes decoding.</summary>
	internal void OnStreamedTextureAvailable(string hash, Texture2D tex) {
		if (!ScreensBuilt || tex == null || string.IsNullOrEmpty(hash)) return;
		_stage?.OnStreamedTextureAvailable(Slides, hash, tex);
		if (!IsNormalMode) _configScreen?.RefreshThumbnailsForHash(hash, tex);
	}

	/// <summary>Called by <see cref="PictureStreamManager"/> when the camera leaves streaming range so evicted textures are unbound.</summary>
	internal void OnStreamedOut() {
		if (!ScreensBuilt) return;
		_stage?.OnStreamedOut(Slides);
		if (!IsNormalMode) _configScreen?.RebuildSlideList();
	}

	// --- IC10 direct Console logic ---

	/// <inheritdoc />
	public override bool CanReadLogic(LogicType logicType) =>
		logicType is LogicType.Open or LogicType.Activate or LogicType.Mode or LogicType.Setting;

	/// <inheritdoc />
	public override bool CanWriteLogic(LogicType logicType) =>
		logicType is LogicType.Open or LogicType.Activate or LogicType.Mode or LogicType.Setting;

	/// <inheritdoc />
	public override double GetLogicValue(LogicType logicType) => logicType switch {
		LogicType.Open => _isNormalModeSnapshot ? 0.0 : 1.0,
		LogicType.Activate => _lastLogicActivate ? 1.0 : 0.0,
		LogicType.Mode => _playbackModeSnapshot,
		LogicType.Setting => _currentSlideSnapshot,
		_ => 0.0
	};

	/// <inheritdoc />
	public override bool SetLogicValue(LogicType logicType, double value) {
		if (double.IsNaN(value) || double.IsInfinity(value)) return true;
		int iv = ClampLogicToInt(value);
		return logicType switch {
			LogicType.Open => QueueConfigMode(iv != 0),
			LogicType.Activate => QueueHoldAdvance(iv != 0),
			LogicType.Mode => QueuePlaybackMode(iv),
			LogicType.Setting => QueueTargetSlide(iv),
			_ => false
		};
	}

	private bool QueueConfigMode(bool wantConfig) {
		Interlocked.Exchange(ref _pendingConfigMode, wantConfig ? 1 : 0);
		return true;
	}

	private bool QueueHoldAdvance(bool active) {
		bool risingEdge = active && !_lastLogicActivate;
		_lastLogicActivate = active;
		if (risingEdge && _playbackModeSnapshot == 1) {
			Interlocked.Increment(ref _pendingHoldAdvance);
		}
		return true;
	}

	private bool QueuePlaybackMode(int iv) {
		int nextMode = iv < 0 ? 0 : Mathf.Clamp(iv, 0, PictureBoardState.PlaybackModeLabels.Length - 1);
		_playbackModeSnapshot = nextMode;
		Interlocked.Exchange(ref _pendingPlaybackMode, nextMode);
		return true;
	}

	private bool QueueTargetSlide(int iv) {
		if (iv >= 0) {
			Interlocked.Exchange(ref _pendingTargetSlide, Mathf.Clamp(iv, 0, PictureBoardState.MaxSlides - 1));
		}
		return true;
	}

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		_configScreen?.SyncSettingsDropdowns();
		_configScreen?.RebuildSlideList();
		SnapToCurrentSlide();
		if (HasCustomBlobSlides) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	/// <inheritdoc />
	public override string SerializePayload() =>
		PictureBoardState.SerializePayload(Slides, IntervalIndex, TransitionMode, PlaybackMode, -1, PlaybackMode == 1 ? _currentSlideIndex : -1);

	/// <inheritdoc />
	public override void DeserializeClientPayload(string payload, long senderHostId = -1) {
		HashSet<string> existingCustomHashes = PictureBoardState.CollectCustomBlobHashes(Slides);
		DeserializePayload(payload);

		// Reject newly introduced custom blob slides that are disallowed or not cached on the server,
		// while preserving existing custom blobs already accepted on this board so non-uploaders
		// can adjust settings or built-in slides without wiping an uploader's slides.
		PictureBoardState.StripDisallowedNewCustomSlides(
			Slides,
			existingCustomHashes,
			SignageConfig.IsConnectionAllowedToUpload(senderHostId),
			PictureCache.HasCachedBlob
		);

		if (Slides.Count == 0) {
			_currentSlideIndex = -1;
		} else if (_currentSlideIndex >= Slides.Count) {
			_currentSlideIndex = Slides.Count - 1;
		}
		_currentSlideSnapshot = _currentSlideIndex;
	}

	/// <inheritdoc />
	public override void DeserializePayload(string payload) {
		int interval = IntervalIndex;
		int transition = TransitionMode;
		int playback = PlaybackMode;
		int legacyLogicMode = -1;
		int legacyLogicSlide = -1;
		if (PictureBoardState.TryDeserializePayload(payload, Slides, ref interval, ref transition, ref playback, ref legacyLogicMode, ref legacyLogicSlide)) {
			IntervalIndex = interval;
			TransitionMode = transition;
			PlaybackMode = legacyLogicMode >= 0 ? legacyLogicMode : playback;
			_playbackModeSnapshot = PlaybackMode;
			if (legacyLogicSlide >= 0 && Slides.Count > 0) {
				_currentSlideIndex = Mathf.Clamp(legacyLogicSlide, 0, Slides.Count - 1);
				_currentSlideSnapshot = _currentSlideIndex;
			}
		}
	}
}
