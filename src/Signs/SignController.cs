// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Signage.Compat;
using Signage.Icons;
using Signage.Networking;
using Signage.Paint;
using Signage.Pictures;
using Signage.Prefabs;
using Signage.Utilities;
using TMPro;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Sibling component attached to Sign, Pipe Label, Cable Label, and Modular Consoles label plate prefabs.
/// Keeps the underlying vanilla or modded Structure intact while adding icon/text/arrow/station
/// compositing, hazard borders, picture streaming, dual-can &amp; phosphor spray painting, and backlit power.
/// </summary>
public class SignController : MonoBehaviour, IPhosphorSurface {
	private static readonly ConcurrentDictionary<Device, SignController> ControllersByDevice = new();

	/// <summary>
	/// Clears the device-to-controller lookup table on world unload.
	/// </summary>
	internal static void ClearSessionState() => ControllersByDevice.Clear();
	private const float DefaultStripLabelAspect = 2.5f;

	public SignLayoutMode LayoutMode = SignLayoutMode.Text1x1;
	public SignMountMode MountMode = SignMountMode.Flat;
	public SignLightingMode LightingMode = SignLightingMode.Standard;

	public MeshRenderer BackFaceRenderer;
	public int BackMaterialIndex;
	public bool UsesCustomAtlas;
	public bool RotateFaceTexture90CW;
	public bool FlagFrontMountOnLeft = true;
	public bool FlagBackMountOnLeft;
	public Light BacklightGlow;

	/// <summary>
	/// Optional foreground paint swatch set via Sprayer MkII (-1 = auto contrast).
	/// </summary>
	public int SecondaryColorIndex = -1;

	public PhosphorColorId PrimaryPhosphor = PhosphorColorId.None;
	public PhosphorColorId SecondaryPhosphor = PhosphorColorId.None;

	public SignFaceState FrontFace = SignFaceState.Blank;
	public SignFaceState BackFace = SignFaceState.Blank;

	// Picture Sign per-face state (only used when IsPictureSign == true)
	public SignPictureFaceState FrontPicture = SignPictureFaceState.Default;
	public SignPictureFaceState BackPicture = SignPictureFaceState.Default;
	internal bool IsStreamedIn;

	public readonly SignBacklitPower BacklitPower = new();

	public Device Owner { get; private set; }
	public Structure OwnerStructure { get; private set; }
	public MeshRenderer FrontFaceRenderer { get; private set; }
	public int FrontMaterialIndex { get; private set; } = -1;

	public float PhosphorCharge = 0.75f;

	private Texture2D _frontTexture;
	private Texture2D _backTexture;
	private Texture2D _frontEmissionTexture;
	private Texture2D _backEmissionTexture;
	private Texture2D _boundFrontPictureSource;
	private Texture2D _boundBackPictureSource;
	private Material _frontMaterial;
	private Material _backMaterial;

	private bool _phosphorRegistered;
	private float _lastRenderedCharge = -1f;
	private float _nextLightSampleTime;
	private float _lastLightSampleTime;
	private volatile int _lastLedStateRaw = -1;
	private volatile bool _lastBacklitLit;
	private bool _defaultsApplied;
	private bool _needsDeferredRefresh;

	private BatteryLedState? LastLedState {
		get {
			int raw = _lastLedStateRaw;
			return raw >= 0 ? (BatteryLedState)raw : null;
		}
		set => _lastLedStateRaw = value.HasValue ? (int)value.Value : -1;
	}

	public bool IsWide => LayoutMode is SignLayoutMode.Text2x1 or SignLayoutMode.IconArrow2x1 or SignLayoutMode.Picture2x1 or SignLayoutMode.Station2x1 or SignLayoutMode.StripLabel;
	public bool IsStripLabel => LayoutMode == SignLayoutMode.StripLabel;
	public bool IsModularLabel => ModularConsoleCompat.IsModularLabel(OwnerStructure);
	public bool IsIconSign => LayoutMode is SignLayoutMode.Icon1x1 or SignLayoutMode.IconArrow2x1;
	public bool IsPictureSign => LayoutMode is SignLayoutMode.Picture1x1 or SignLayoutMode.Picture2x1;
	public bool IsStationSign => LayoutMode == SignLayoutMode.Station2x1;
	public bool IsFlagSign => MountMode == SignMountMode.Flag;
	public bool IsBacklit => LightingMode == SignLightingMode.Backlit;
	public bool IsPhotoluminescent => !IsBacklit && !IsPictureSign
		&& (PrimaryPhosphor != PhosphorColorId.None || SecondaryPhosphor != PhosphorColorId.None);
	public bool IsIlluminated => IsBacklit ? BacklitPower.IsLit(Owner) : IsPhotoluminescent;

	bool IPhosphorSurface.IsSurfaceAlive => this != null && OwnerStructure != null && !OwnerStructure.BeingDestroyed && IsPhotoluminescent;
	Vector3 IPhosphorSurface.WorldPosition => transform.position;

	/// <summary>
	/// Thread-safe lookup for background power and atmospherics threads that must not call GetComponent.
	/// </summary>
	public static bool TryGetForDevice(Device device, out SignController controller) {
		if (device == null) {
			controller = null;
			return false;
		}
		return ControllersByDevice.TryGetValue(device, out controller);
	}

	private float EmissionIntensity {
		get {
			if (IsBacklit) return 0.85f;
			if (!IsPhotoluminescent) return 0f;
			bool hasLargePhosphorFill = PrimaryPhosphor != PhosphorColorId.None
				|| IsStationSign
				|| (FrontFace.Enabled && FrontFace.HasLineBadge)
				|| (IsFlagSign && BackFace.Enabled && BackFace.HasLineBadge);
			float maxIntensity = hasLargePhosphorFill ? 0.28f : 0.44f;
			return PhosphorPhysics.ComputeEmissionIntensity(PhosphorCharge, maxIntensity);
		}
	}

	/// <summary>
	/// Width-to-height ratio of the label face the canvas will be mapped onto (UV-space aspect, so that
	/// the texture is not stretched). Modular plates use measured values; other strips read their mesh.
	/// </summary>
	private float ResolveStripAspect() {
		bool isModular = IsModularLabel;
		if (isModular && ModularConsoleCompat.TryGetLabelAspect(OwnerStructure, out float modAspect)) {
			return modAspect;
		}
		return SignModelLoader.MeasureSubmeshUvAspect(
			FrontFaceRenderer,
			FrontMaterialIndex,
			isModular ? 0.8f : 1.5f,
			isModular ? 8f : 5f,
			DefaultStripLabelAspect
		);
	}

	private bool IsSquarishModularPlate => IsModularLabel && ResolveStripAspect() <= 1.25f;

	private (int Width, int Height) GetCanvasSize() {
		if (!IsStripLabel && !IsModularLabel) {
			return (IsWide ? 1024 : 512, 512);
		}
		bool isModular = IsModularLabel;
		float aspect = ResolveStripAspect();
		if (isModular && aspect <= 1.25f) {
			int squareH = Mathf.Clamp(Mathf.RoundToInt(512f / aspect / 4f) * 4, 384, 704);
			return (512, squareH);
		}
		int minH = isModular ? 160 : 256;
		// Clamp the height for legibility and memory, then derive the width from it so the canvas keeps the
		// face's true aspect ratio (a fixed width would stretch the content whenever the height clamps).
		int height = Mathf.Clamp(Mathf.RoundToInt(1024f / aspect / 4f) * 4, minH, 512);
		int width = Mathf.Clamp(Mathf.RoundToInt(height * aspect / 4f) * 4, 512, 2048);
		return (width, height);
	}

	/// <summary>
	/// Initialises textures, materials, defaults, and streaming hooks when the owning sign or label wakes.
	/// </summary>
	public void OnSignAwake(Structure owner) {
		OwnerStructure = owner;
		Owner = owner as Device;
		if (Owner != null) {
			ControllersByDevice[Owner] = this;
		}
		ResolveFrontSurface(owner);
		TextureUtility.EnsureRendererPropertyDictionaries(owner);

		if (IsBacklit && Owner != null && Owner.UsedPower <= 0f) {
			Owner.UsedPower = 5f;
		}

		ApplyInitialDefaults(owner);

		if (!GameManager.IsBatchMode) {
			BindLiveMaterials(normalizeNew: true);
			if (IsPictureSign) {
				PictureCache.OnBlobAvailable += HandlePictureBlobAvailable;
				PictureStreamManager.RegisterSign(this);
			} else {
				(int w, int h) = GetCanvasSize();
				if (IsSquarishModularPlate) {
					LayoutMode = SignLayoutMode.Icon1x1;
				}

				_frontTexture = CreateSignTexture(w, h);
				if (_frontMaterial != null) {
					_frontMaterial.mainTexture = _frontTexture;
				}

				if (IsFlagSign && _backMaterial != null) {
					_backTexture = CreateSignTexture(w, h);
					_backMaterial.mainTexture = _backTexture;
				}
			}
		}

		SyncPhosphorRegistration();
		RefreshVisuals();
	}

	private void ApplyInitialDefaults(Structure owner) {
		if (_defaultsApplied) return;
		_defaultsApplied = true;

		bool isUntouched = FrontFace.Icon == SignIconId.None
			&& FrontFace.Arrow == ArrowDirection.None
			&& string.IsNullOrEmpty(FrontFace.Text)
			&& !FrontFace.HasLineBadge;

		if (!isUntouched) return;

		if (IsStationSign) {
			SignFaceState sample = new() {
				Enabled = true,
				Icon = SignIconId.None,
				Arrow = ArrowDirection.None,
				Text = "STATION",
				BadgeColorIndex = TransitPalette.DefaultIndex,
				BadgeCode = "LINE 1"
			};
			FrontFace = sample;
			BackFace = sample;
		} else if (IsIconSign) {
			FrontFace.Icon = SignIconId.IsoW001;
			FrontFace.Arrow = LayoutMode == SignLayoutMode.IconArrow2x1 ? ArrowDirection.Right : ArrowDirection.None;
			BackFace = FrontFace.Mirrored();
		} else if (IsStripLabel) {
			FrontFace.Text = owner is Label pipeLabel
				? pipeLabel.DefaultString
				: (CableLabelsCompat.IsCableLabel(owner)
					? "Cable Label"
					: (owner != null ? (owner.CustomName ?? owner.DisplayName ?? string.Empty) : string.Empty));
		}
	}

	private void ResolveFrontSurface(Structure owner) {
		if (owner is Sign sign) {
			FrontFaceRenderer = sign.MeshRenderer;
			FrontMaterialIndex = sign.materialLabelIndex;
		} else if (owner is Label pipeLabel) {
			FrontFaceRenderer = pipeLabel.MeshRenderer;
			FrontMaterialIndex = pipeLabel.materialLabelIndex;
		} else if (CableLabelsCompat.TryGetLabelSurface(owner as Device, out MeshRenderer mr, out int matIdx)) {
			FrontFaceRenderer = mr;
			FrontMaterialIndex = matIdx;
		} else if (ModularConsoleCompat.TryGetLabelSurface(owner, out MeshRenderer modMr, out int modIdx)) {
			FrontFaceRenderer = modMr;
			FrontMaterialIndex = modIdx;
		} else {
			FrontFaceRenderer = null;
			FrontMaterialIndex = -1;
		}
	}

	private static Texture2D CreateSignTexture(int width, int height) => new(width, height, TextureFormat.RGBA32, mipChain: true) {
		wrapMode = TextureWrapMode.Clamp,
		filterMode = FilterMode.Trilinear,
		anisoLevel = 4
	};

	private void OnDestroy() {
		if (Owner != null) {
			ControllersByDevice.TryRemove(Owner, out _);
		}
		if (_phosphorRegistered) {
			PhosphorSimulationManager.Unregister(this);
			_phosphorRegistered = false;
		}
		if (IsPictureSign) {
			PictureCache.OnBlobAvailable -= HandlePictureBlobAvailable;
			PictureStreamManager.UnregisterSign(this);
		}
		if (_frontTexture != null) Destroy(_frontTexture);
		if (_backTexture != null) Destroy(_backTexture);
		if (_frontEmissionTexture != null) Destroy(_frontEmissionTexture);
		if (_backEmissionTexture != null) Destroy(_backEmissionTexture);
		if (_frontMaterial != null) Destroy(_frontMaterial);
		if (_backMaterial != null) Destroy(_backMaterial);
	}

	private void HandlePictureBlobAvailable(string hash) {
		if (!IsPictureSign || string.IsNullOrEmpty(hash)) return;
		bool matchesFront = FrontPicture.Source == PictureSourceKind.CustomBlob && FrontPicture.ImageHash == hash;
		bool matchesBack = IsFlagSign && BackPicture.Source == PictureSourceKind.CustomBlob && BackPicture.ImageHash == hash;
		if (matchesFront || matchesBack) {
			PictureStreamManager.NotifyBlobReady(hash);
		}
	}

	private void ScheduleDeferredRefresh() {
		_needsDeferredRefresh = true;
		enabled = true;
	}

	private void Update() {
		if (_needsDeferredRefresh && !GameManager.IsBatchMode && OwnerStructure != null && GameManager.GameState == GameState.Running) {
			_needsDeferredRefresh = false;
			RefreshVisuals();
		}

		if (Owner == null || !IsBacklit) {
			if (!_needsDeferredRefresh) {
				enabled = false;
			}
			return;
		}

		if (BacklitPower.TryConsumePendingPowerInteract(out bool powered)
			&& (NetworkManager.IsServer || !NetworkManager.IsClient)
			&& Owner.InteractPowered != null
			&& Owner.Powered != powered) {
			OnServer.Interact(Owner.InteractPowered, powered ? 1 : 0, true);
		}

		if (GameManager.IsBatchMode || !BacklitPower.ConsumeVisualsDirty()) {
			return;
		}

		bool nowLit = IsIlluminated;
		if (nowLit != _lastBacklitLit) {
			_lastBacklitLit = nowLit;
			UpdateEmission(GetSignBackgroundColor());
		}
		RefreshBatteryLedIfNeeded();
	}

	/// <summary>
	/// Returns the sign's painted background colour (or dark charcoal when unpainted).
	/// </summary>
	public Color GetSignBackgroundColor() {
		if (PrimaryPhosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(PrimaryPhosphor);
		}
		int swatchIdx = TextureUtility.GetCustomColorIndex(OwnerStructure);
		if (swatchIdx >= 0) {
			ColorSwatch swatch = GameManager.GetColorSwatch(swatchIdx);
			if (swatch != null) {
				return swatch.Color;
			}
		}
		return new Color(0.14f, 0.17f, 0.21f, 1f);
	}

	/// <summary>
	/// Returns the optional foreground override colour from Sprayer MkII or secondary phosphor paint.
	/// </summary>
	public Color? GetForegroundOverrideColor() {
		if (SecondaryPhosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(SecondaryPhosphor);
		}
		if (SecondaryColorIndex >= 0 && GameManager.IsValidColor(SecondaryColorIndex)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(SecondaryColorIndex);
			if (swatch != null) {
				return swatch.Color;
			}
		}
		return null;
	}

	/// <summary>
	/// Re-renders sign faces, updates casing atlas &amp; LED state, and synchronises emission.
	/// </summary>
	public void RefreshVisuals() {
		if (GameManager.IsBatchMode || OwnerStructure == null) {
			return;
		}
		if (GameManager.GameState != GameState.Running) {
			ScheduleDeferredRefresh();
			return;
		}

		SyncPhosphorRegistration();

		if (IsPictureSign) {
			RenderPictureSign();
			return;
		}

		if (!IsFlagSign) {
			FrontFace.Enabled = true;
		}

		BindLiveMaterials(normalizeNew: false);
		Color bg = GetSignBackgroundColor();
		Color? fgOverride = GetForegroundOverrideColor();
		bool isGlow = IsPhotoluminescent;

		if (isGlow) {
			(int w, int h) = GetCanvasSize();
			if (_frontTexture != null && _frontEmissionTexture == null) {
				_frontEmissionTexture = CreateSignTexture(w, h);
			}
			if (IsFlagSign && _backTexture != null && _backEmissionTexture == null) {
				_backEmissionTexture = CreateSignTexture(w, h);
			}
		} else {
			if (_frontEmissionTexture != null) {
				Destroy(_frontEmissionTexture);
				_frontEmissionTexture = null;
			}
			if (_backEmissionTexture != null) {
				Destroy(_backEmissionTexture);
				_backEmissionTexture = null;
			}
		}

		RenderFace(_frontTexture, _frontEmissionTexture, FrontFace, bg, fgOverride, isGlow, isBackFace: false);
		if (IsFlagSign) {
			RenderFace(_backTexture, _backEmissionTexture, BackFace, bg, fgOverride, isGlow, isBackFace: true);
		}

		FinalizeFrameVisuals(bg);
	}

	private void RenderFace(
		Texture2D target,
		Texture2D emissionTarget,
		SignFaceState face,
		Color bg,
		Color? fgOverride,
		bool isGlow,
		bool isBackFace
	) {
		if (target == null) return;

		bool isModular = IsModularLabel;
		bool roundLeft = !isModular;
		bool roundRight = !isModular;
		if (IsFlagSign) {
			bool mountOnLeft = isBackFace ? FlagBackMountOnLeft : FlagFrontMountOnLeft;
			roundLeft = !mountOnLeft;
			roundRight = mountOnLeft;
		}
		SignFaceLayout layout = SignLayoutCalculator.Compute(target.width, target.height, LayoutMode, face, roundLeft, roundRight);
		Texture2D textMask = null;
		Texture2D badgeMask = null;
		Texture2D stationCircleMask = null;
		try {
			if (layout.HasText) {
				textMask = RenderMaskOrDefer(face.Text, layout.TextRect, layout.TextAlignment);
			}
			if (layout.HasBadgeText) {
				string badgeText = IsStationSign ? layout.StationLineLabel : face.BadgeCode;
				badgeMask = RenderMaskOrDefer(badgeText, layout.BadgeTextRect, layout.BadgeTextAlignment);
			}
			if (layout.HasStationCircleCode) {
				stationCircleMask = RenderMaskOrDefer(layout.StationCircleCode, layout.StationCircleCodeRect, TextAlignmentOptions.Center);
			}

			SignTextureCompositor.RenderFace(
				target,
				layout,
				face,
				bg,
				textMask,
				fgOverride,
				isPhotoluminescent: isGlow,
				emissionMaskTarget: emissionTarget,
				rasterizedBadgeMask: badgeMask,
				rasterizedStationCircleMask: stationCircleMask,
				primaryPhosphor: PrimaryPhosphor,
				secondaryPhosphor: SecondaryPhosphor,
				rotate90CW: RotateFaceTexture90CW,
				transparentBackground: isModular && PrimaryPhosphor == PhosphorColorId.None
			);
		} finally {
			if (textMask != null) Destroy(textMask);
			if (badgeMask != null) Destroy(badgeMask);
			if (stationCircleMask != null) Destroy(stationCircleMask);
		}
	}

	private Texture2D RenderMaskOrDefer(string text, RectInt rect, TextAlignmentOptions alignment) {
		Texture2D mask = SignTextRenderer.RenderTextMask(text, rect.width, rect.height, alignment);
		if (mask == null && !string.IsNullOrWhiteSpace(text)) {
			ScheduleDeferredRefresh();
		}
		return mask;
	}

	private void BindLiveMaterials(bool normalizeNew) {
		if (FrontFaceRenderer == null && OwnerStructure != null) {
			ResolveFrontSurface(OwnerStructure);
		}

		BindFaceMaterial(
			FrontFaceRenderer,
			FrontMaterialIndex,
			ref _frontMaterial,
			ref _boundFrontPictureSource,
			_frontTexture,
			normalizeNew: normalizeNew && !IsModularLabel
		);
		if (Owner is Sign ownerSign && _frontMaterial != null) {
			ownerSign._material = _frontMaterial;
		}

		if (IsFlagSign) {
			BindFaceMaterial(
				BackFaceRenderer,
				BackMaterialIndex,
				ref _backMaterial,
				ref _boundBackPictureSource,
				_backTexture,
				normalizeNew: normalizeNew
			);
		}
	}

	private static void BindFaceMaterial(
		MeshRenderer renderer,
		int materialIndex,
		ref Material liveMaterial,
		ref Texture2D boundPictureSource,
		Texture2D faceTexture,
		bool normalizeNew
	) {
		if (renderer == null || materialIndex < 0) return;
		Material[] mats = renderer.materials;
		if (mats == null || materialIndex >= mats.Length) return;

		Material next = mats[materialIndex];
		bool replaced = liveMaterial != next;
		if (replaced) {
			if (liveMaterial != null) {
				Destroy(liveMaterial);
			}
			boundPictureSource = null;
		}
		liveMaterial = next;
		if (replaced && normalizeNew && liveMaterial != null) {
			SignModelLoader.NormalizeLabelMaterial(liveMaterial);
		}
		if (faceTexture != null && liveMaterial != null) {
			liveMaterial.mainTexture = faceTexture;
		}
	}

	private void FinalizeFrameVisuals(Color bg) {
		if (UsesCustomAtlas) {
			SignCasingAtlas.ApplyCasingMaterial(this);
			LastLedState = BacklitPower.ComputeLedState(Owner, IsBacklit);
		}
		_lastBacklitLit = IsIlluminated;
		UpdateEmission(bg);
	}

	private void RenderPictureSign() {
		BindLiveMaterials(normalizeNew: true);
		Color bg = GetSignBackgroundColor();

		BindPictureMaterial(_frontMaterial, ResolvePictureFaceTexture(FrontPicture));
		if (IsFlagSign) {
			BindPictureMaterial(_backMaterial, ResolvePictureFaceTexture(BackPicture));
		}

		FinalizeFrameVisuals(bg);

		bool needsStream = (FrontPicture.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(FrontPicture.ImageHash))
			|| (IsFlagSign && BackPicture.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(BackPicture.ImageHash));
		if (needsStream) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	private static Texture2D ResolvePictureFaceTexture(SignPictureFaceState face) {
		if (face.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(face.ImageHash)) {
			Texture2D loaded = PictureCache.TryGetLoadedTexture(face.ImageHash);
			return loaded != null ? loaded : PictureCache.GetPlaceholderTexture();
		}
		return BuiltinPictureRegistry.GetBuiltinTexture(face.BuiltinIndex) ?? PictureCache.GetPlaceholderTexture();
	}

	private bool BindPictureMaterial(Material mat, Texture2D tex) {
		if (mat == null) return false;
		bool isBack = mat == _backMaterial;
		Texture2D currentSource = isBack ? _boundBackPictureSource : _boundFrontPictureSource;
		if (tex != null && currentSource == tex && mat.mainTexture != null) {
			return false;
		}

		if (RotateFaceTexture90CW && tex != null && tex.width > 0 && tex.height > 0) {
			Texture2D rotated = TextureUtility.CreateRotatedSquareCover(tex, size: 512);
			if (rotated != null) {
				if (isBack) {
					if (_backTexture != null) Destroy(_backTexture);
					_backTexture = rotated;
					_boundBackPictureSource = tex;
				} else {
					if (_frontTexture != null) Destroy(_frontTexture);
					_frontTexture = rotated;
					_boundFrontPictureSource = tex;
				}
				mat.mainTexture = rotated;
				mat.mainTextureScale = Vector2.one;
				mat.mainTextureOffset = Vector2.zero;
				return true;
			}
		}

		if (isBack) {
			_boundBackPictureSource = tex;
		} else {
			_boundFrontPictureSource = tex;
		}
		mat.mainTexture = tex;
		TextureUtility.ApplyCoverTiling(mat, tex, IsWide ? 2f : 1f);
		return true;
	}

	/// <summary>
	/// Updates the picture source for the front or back face of a Picture Sign and optionally syncs over the network.
	/// </summary>
	public void SetPictureFace(bool backFace, PictureSourceKind source, int builtinIndex, string imageHash, bool broadcast = true) {
		if (!IsPictureSign) return;
		SignPictureFaceState updated = new() {
			Source = source,
			BuiltinIndex = builtinIndex,
			ImageHash = imageHash ?? string.Empty
		};
		if (backFace && IsFlagSign) {
			BackPicture = updated;
		} else {
			FrontPicture = updated;
		}
		if (broadcast) {
			ApplyAndSyncConfig();
		} else {
			RefreshVisuals();
		}
	}

	internal void BindStreamedPicture(string hash, Texture2D tex) {
		if (!IsPictureSign || tex == null || string.IsNullOrEmpty(hash)) return;
		bool changed = false;
		if (FrontPicture.Source == PictureSourceKind.CustomBlob && FrontPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(_frontMaterial, tex);
		}
		if (IsFlagSign && BackPicture.Source == PictureSourceKind.CustomBlob && BackPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(_backMaterial, tex);
		}
		if (changed) {
			UpdateEmission(GetSignBackgroundColor());
		}
	}

	/// <summary>
	/// Binds the loading placeholder to the specified face (or both faces when <paramref name="backFace"/> is null).
	/// </summary>
	internal void BindStreamedPlaceholder(bool? backFace = null) {
		if (!IsPictureSign) return;
		Texture2D placeholder = PictureCache.GetPlaceholderTexture();
		bool changed = false;
		if (backFace != true && FrontPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(_frontMaterial, placeholder);
		}
		if (backFace != false && IsFlagSign && BackPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(_backMaterial, placeholder);
		}
		if (changed) {
			UpdateEmission(GetSignBackgroundColor());
		}
	}

	private void UpdateEmission(Color bgColor) {
		bool lit = IsIlluminated;
		float intensity = EmissionIntensity;
		Texture2D frontMap = IsPictureSign
			? _frontMaterial?.mainTexture as Texture2D
			: (IsPhotoluminescent && _frontEmissionTexture != null ? _frontEmissionTexture : _frontTexture);
		Texture2D backMap = IsPictureSign
			? _backMaterial?.mainTexture as Texture2D
			: (IsPhotoluminescent && _backEmissionTexture != null ? _backEmissionTexture : _backTexture);

		bool frontEnabled = IsPictureSign || FrontFace.Enabled;
		bool backEnabled = IsPictureSign || BackFace.Enabled;

		ApplyFaceEmission(_frontMaterial, frontMap, lit && frontEnabled, intensity, isPhotoluminescent: IsPhotoluminescent);
		if (IsFlagSign) {
			ApplyFaceEmission(_backMaterial, backMap, lit && backEnabled, intensity, isPhotoluminescent: IsPhotoluminescent);
		}

		if (IsPhotoluminescent) {
			_lastRenderedCharge = PhosphorCharge;
		}

		if (BacklightGlow != null) {
			bool anyFaceLit = lit && (frontEnabled || (IsFlagSign && backEnabled));
			BacklightGlow.enabled = anyFaceLit;
			if (anyFaceLit) {
				BacklightGlow.color = Color.Lerp(bgColor, Color.white, 0.35f);
			}
		}
	}

	private static void ApplyFaceEmission(Material mat, Texture2D faceTex, bool enabled, float intensity, bool isPhotoluminescent) {
		if (mat == null) return;
		if (enabled && intensity > 0.001f && faceTex != null) {
			TextureUtility.SetEmission(mat, Color.white * intensity, faceTex, emissiveIsBlack: isPhotoluminescent);
		} else {
			TextureUtility.ClearEmission(mat);
		}
	}

	private void SyncPhosphorRegistration() {
		if (GameManager.IsBatchMode) return;
		bool shouldRun = IsPhotoluminescent && OwnerStructure != null && !OwnerStructure.IsCursor;
		if (shouldRun && !_phosphorRegistered) {
			_lastLightSampleTime = Time.time;
			_nextLightSampleTime = Time.time + UnityEngine.Random.Range(0.25f, 1.75f);
			PhosphorSimulationManager.Register(this);
			_phosphorRegistered = true;
		} else if (!shouldRun && _phosphorRegistered) {
			PhosphorSimulationManager.Unregister(this);
			_phosphorRegistered = false;
		}
	}

	bool IPhosphorSurface.IsReadyToStep(float now) => now >= _nextLightSampleTime;

	void IPhosphorSurface.DeferNextStep(float nextTime) => _nextLightSampleTime = nextTime;

	void IPhosphorSurface.StepPhosphor(
		float now,
		float invGameHourSec,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) {
		float dt = Mathf.Clamp(now - _lastLightSampleTime, 0.05f, 30f);
		_lastLightSampleTime = now;
		_nextLightSampleTime = now + 1.5f;

		Vector3 samplePos = transform.position + transform.forward * 0.08f;
		Vector3 normal = IsFlagSign ? transform.right : transform.forward;
		float lux = PhosphorPhysics.SampleIncidentLight(
			samplePos,
			normal,
			doubleSided: IsFlagSign,
			checkFacing: true,
			solarIntensity,
			sunDir,
			lights
		);

		PhosphorCharge = PhosphorPhysics.StepCharge(PhosphorCharge, lux, dt * invGameHourSec);

		if (Mathf.Abs(PhosphorCharge - _lastRenderedCharge) > 0.008f) {
			float intensity = EmissionIntensity;
			ApplyFaceEmission(_frontMaterial, _frontEmissionTexture ?? _frontTexture, FrontFace.Enabled, intensity, isPhotoluminescent: true);
			if (IsFlagSign) {
				ApplyFaceEmission(_backMaterial, _backEmissionTexture ?? _backTexture, BackFace.Enabled, intensity, isPhotoluminescent: true);
			}
			_lastRenderedCharge = PhosphorCharge;
		}
	}

	/// <summary>
	/// Returns true when viewerWorldPos is looking at the reverse side of a projecting Flag sign.
	/// </summary>
	public bool IsLookingAtBackFace(Vector3 viewerWorldPos) {
		if (!IsFlagSign) return false;
		Vector3 toViewer = (viewerWorldPos - transform.position).normalized;
		return Vector3.Dot(transform.right, toViewer) < 0f;
	}

	/// <summary>
	/// Applies updated front/back face configuration and optionally broadcasts the change over multiplayer.
	/// </summary>
	public void ApplyConfig(SignFaceState front, SignFaceState back, int? secondaryColorIndex = null, bool broadcast = true) {
		FrontFace = front;
		BackFace = back;
		if (!IsFlagSign) {
			FrontFace.Enabled = true;
		}
		if (secondaryColorIndex.HasValue) {
			SecondaryColorIndex = secondaryColorIndex.Value;
		}
		if (broadcast) {
			ApplyAndSyncConfig();
		} else {
			RefreshVisuals();
		}
	}

	/// <summary>
	/// Refreshes local visuals and broadcasts the current sign state to peers.
	/// </summary>
	public void ApplyAndSyncConfig() {
		RefreshVisuals();
		SignageNetwork.SendSignConfig(this);
	}

	// --- Backlit power delegation ---

	/// <summary>
	/// Returns the watts drawn by this backlit sign on the given cable network.
	/// </summary>
	public float GetBacklitUsedPower(CableNetwork cableNetwork) =>
		IsBacklit ? BacklitPower.GetUsedPower(Owner, cableNetwork) : 0f;

	/// <summary>
	/// Handles incoming power delivered to a backlit sign from its cable network.
	/// </summary>
	public void OnBacklitReceivePower(CableNetwork cableNetwork, float powerAdded) {
		if (IsBacklit) {
			BacklitPower.ReceivePower(Owner, cableNetwork, powerAdded, _lastBacklitLit, LastLedState);
		}
	}

	/// <summary>
	/// Advances backup-battery discharge and visual dirty state on each power tick.
	/// </summary>
	public void OnBacklitPowerTick() {
		if (IsBacklit) {
			BacklitPower.OnPowerTick(Owner, _lastBacklitLit, LastLedState);
		}
	}

	/// <summary>
	/// Re-evaluates lit and LED states after power or interactable changes.
	/// </summary>
	public void CheckBacklitPowerState() {
		if (IsBacklit) {
			BacklitPower.CheckState(Owner, _lastBacklitLit, LastLedState);
		}
	}

	private void RefreshBatteryLedIfNeeded() {
		if (!UsesCustomAtlas || GameManager.IsBatchMode) return;
		BatteryLedState current = BacklitPower.ComputeLedState(Owner, IsBacklit);
		if (current != LastLedState) {
			LastLedState = current;
			SignCasingAtlas.ApplyCasingMaterial(this);
		}
	}
}
