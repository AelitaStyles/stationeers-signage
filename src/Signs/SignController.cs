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
using Signage.TankLabels;
using Signage.Utilities;
using Stationeers.ModKit;
using TMPro;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Sibling component attached to Sign, Pipe Label, Cable Label, and Modular Consoles label plate prefabs.
/// Keeps the underlying vanilla or modded Structure intact while adding icon/text/arrow/station
/// compositing, hazard borders, picture streaming, dual-can &amp; phosphor spray painting, and backlit power.
/// </summary>
public partial class SignController : MonoBehaviour, IPhosphorSurface {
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

	bool IPhosphorSurface.IsSurfaceAlive => this != null && OwnerStructure.IsAlive() && IsPhotoluminescent;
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
		if (LabelSurfaceRegistry.TryGetAspect(OwnerStructure, out float customAspect)) {
			return customAspect;
		}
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

		bool isUntouched = !FrontFace.HasIcon
			&& FrontFace.Arrow == ArrowDirection.None
			&& string.IsNullOrEmpty(FrontFace.Text)
			&& !FrontFace.HasLineBadge;

		if (!isUntouched) return;

		if (IsStationSign) {
			SignFaceState sample = new() {
				Enabled = true,
				IconKey = string.Empty,
				Arrow = ArrowDirection.None,
				Text = "STATION",
				BadgeColorIndex = TransitPalette.DefaultIndex,
				BadgeCode = "LINE 1"
			};
			FrontFace = sample;
			BackFace = sample;
		} else if (IsIconSign) {
			FrontFace.IconKey = IconRegistry.IsoW001Key;
			FrontFace.Arrow = LayoutMode == SignLayoutMode.IconArrow2x1 ? ArrowDirection.Right : ArrowDirection.None;
			BackFace = FrontFace.Mirrored();
		} else if (IsStripLabel) {
			FrontFace.Text = owner is Label pipeLabel
				? pipeLabel.DefaultString
				: (owner != null && owner.GetComponent<TankLabel>() != null
					? "Tank Label"
					: (CableLabelsCompat.IsCableLabel(owner)
						? "Cable Label"
						: (owner != null ? (owner.CustomName ?? owner.DisplayName ?? string.Empty) : string.Empty)));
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
		} else if (LabelSurfaceRegistry.TryGetSurface(owner, out MeshRenderer customMr, out int customIdx)) {
			FrontFaceRenderer = customMr;
			FrontMaterialIndex = customIdx;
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
			PictureStreamManager.UnregisterSign(this);
		}
		if (_frontTexture != null) Destroy(_frontTexture);
		if (_backTexture != null) Destroy(_backTexture);
		if (_frontEmissionTexture != null) Destroy(_frontEmissionTexture);
		if (_backEmissionTexture != null) Destroy(_backEmissionTexture);
		if (_frontMaterial != null) Destroy(_frontMaterial);
		if (_backMaterial != null) Destroy(_backMaterial);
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
