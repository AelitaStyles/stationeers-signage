// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Signage.Paint;
using Signage.Pictures;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Sibling component attached to Sign, Pipe Label, Cable Label, and Modular Consoles label plate prefabs.
/// Keeps the underlying vanilla or modded Structure intact while adding icon/text/arrow/station
/// compositing, hazard borders, picture streaming, dual-can &amp; phosphor spray painting, and backlit power.
/// </summary>
public class SignController : MonoBehaviour, IPhosphorSurface {
	/// <summary>
	/// Clears the device-to-controller lookup table on world unload.
	/// </summary>
	internal static void ClearSessionState() => SignRuntime.ClearControllerLookup();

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

	/// <summary>Sentinel colour index meaning "inherit from the front face / owner Thing.CustomColor".</summary>
	public const int InheritColorIndex = -2;

	/// <summary>Base world-space width of a flush-mounted sign decal at 1.0x scale.</summary>
	public const float BaseDecalWidth = 1.0f;

	/// <summary>Base world-space height of a flush-mounted sign decal at 1.0x scale.</summary>
	public const float BaseDecalHeight = 0.5f;

	/// <summary>Scale multiplier for flush-mounted sign decals (0.25x to 6.0x).</summary>
	public float DecalScale = 1f;

	/// <summary>Aspect ratio preset for flush-mounted sign decals (1x1, 1x2, or 1x3).</summary>
	public SignDecalAspect DecalAspect = SignDecalAspect.Ratio1x2;

	/// <summary>Horizontal local offset applied to 1x2 decals so they span two SmallGrid cells cleanly.</summary>
	public float DecalOffset1x2X;

	/// <summary>
	/// Optional foreground paint swatch set via Sprayer MkII (-1 = auto contrast).
	/// </summary>
	public int SecondaryColorIndex = -1;

	public PhosphorColorId PrimaryPhosphor = PhosphorColorId.None;
	public PhosphorColorId SecondaryPhosphor = PhosphorColorId.None;

	/// <summary>Optional independent casing/frame paint swatch (-2 = follow front face, -1 = unpainted).</summary>
	public int FrameColorIndex = InheritColorIndex;

	/// <summary>Optional independent back-face background paint swatch (-2 = follow front face, -1 = unpainted).</summary>
	public int BackPrimaryColorIndex = InheritColorIndex;

	/// <summary>Optional independent back-face foreground paint swatch (-2 = follow front face, -1 = auto contrast).</summary>
	public int BackSecondaryColorIndex = InheritColorIndex;

	public PhosphorColorId BackPrimaryPhosphor = PhosphorColorId.None;
	public PhosphorColorId BackSecondaryPhosphor = PhosphorColorId.None;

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

	private readonly SignVisualBuffers _visuals = new();
	private readonly SignPhosphorTicker _phosphor = new();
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

	public bool IsWide => LayoutMode is SignLayoutMode.Text2x1
		or SignLayoutMode.IconArrow2x1
		or SignLayoutMode.Picture2x1
		or SignLayoutMode.Station2x1
		or SignLayoutMode.StripLabel
		or SignLayoutMode.TextDecal
		or SignLayoutMode.IconArrowDecal;
	public bool IsStripLabel => LayoutMode == SignLayoutMode.StripLabel;
	public bool IsBanner => LayoutMode == SignLayoutMode.Banner;
	public bool IsModularLabel => SignRuntime.IsModularLabel(OwnerStructure);
	public bool IsIconSign => LayoutMode is SignLayoutMode.Icon1x1 or SignLayoutMode.IconArrow2x1;
	public bool IsTextDecal => LayoutMode == SignLayoutMode.TextDecal;
	public bool IsIconArrowDecal => LayoutMode == SignLayoutMode.IconArrowDecal;
	public bool IsIconDecal => LayoutMode == SignLayoutMode.IconDecal;
	public bool IsDecal => LayoutMode is SignLayoutMode.TextDecal or SignLayoutMode.IconArrowDecal or SignLayoutMode.IconDecal;
	public bool IsPictureSign => LayoutMode is SignLayoutMode.Picture1x1 or SignLayoutMode.Picture2x1;
	public bool HasActivePicture => IsPictureSign || (IsBanner && IsPictureFaceSelected(FrontPicture));
	public bool IsStationSign => LayoutMode == SignLayoutMode.Station2x1;
	public bool AllowsArrows => SignRuntime.AllowsArrows(this);
	public bool IsFlagSign => MountMode == SignMountMode.Flag;
	public bool IsBacklit => LightingMode == SignLightingMode.Backlit;
	public bool IsPhotoluminescent => !IsBacklit && !HasActivePicture && HasAnyPhosphor;
	public bool HasFrontPhosphor => PrimaryPhosphor != PhosphorColorId.None || SecondaryPhosphor != PhosphorColorId.None;
	public bool HasBackPhosphor => IsFlagSign && (ResolveBackPrimaryPhosphor() != PhosphorColorId.None || ResolveBackSecondaryPhosphor() != PhosphorColorId.None);
	public bool HasAnyPhosphor => HasFrontPhosphor || HasBackPhosphor;
	public bool HasIndependentBackPaint => BackPrimaryColorIndex != InheritColorIndex
		|| BackSecondaryColorIndex != InheritColorIndex
		|| BackPrimaryPhosphor != PhosphorColorId.None
		|| BackSecondaryPhosphor != PhosphorColorId.None;

	/// <summary>Returns the effective primary phosphor colour for the back face (falling back to front when not overridden).</summary>
	public PhosphorColorId ResolveBackPrimaryPhosphor() =>
		HasIndependentBackPaint ? BackPrimaryPhosphor : PrimaryPhosphor;

	/// <summary>Returns the effective secondary phosphor colour for the back face (falling back to front when not overridden).</summary>
	public PhosphorColorId ResolveBackSecondaryPhosphor() =>
		HasIndependentBackPaint ? BackSecondaryPhosphor : SecondaryPhosphor;
	public bool IsIlluminated => IsBacklit ? BacklitPower.IsLit(Owner) : IsPhotoluminescent;

	bool IPhosphorSurface.IsSurfaceAlive => this != null && SignRuntime.IsOwnerAlive(OwnerStructure) && IsPhotoluminescent;
	Vector3 IPhosphorSurface.WorldPosition => transform.position;

	/// <summary>
	/// Thread-safe lookup for background power and atmospherics threads that must not call GetComponent.
	/// </summary>
	public static bool TryGetForDevice(Device device, out SignController controller) =>
		SignRuntime.TryGetController(device, out controller);

	/// <summary>
	/// Initialises textures, materials, defaults, and streaming hooks when the owning sign or label wakes.
	/// </summary>
	public void OnSignAwake(Structure owner) {
		OwnerStructure = owner;
		Owner = owner as Device;
		if (Owner != null) SignRuntime.RegisterController(Owner, this);

		ResolveFrontSurface(owner);

		if (IsBacklit && Owner != null && Owner.UsedPower <= 0f) {
			Owner.UsedPower = 5f;
		}

		if (!_defaultsApplied) {
			_defaultsApplied = true;
			SignRuntime.ApplyInitialDefaults(this, owner);
		}

		if (!GameManager.IsBatchMode) {
			_visuals.InitializeClientVisuals(this);
		}

		_phosphor.SyncRegistration(this);
		UpdateDecalDimensions();
		RefreshVisuals();
	}

	/// <summary>
	/// Resizes the flush decal quad and selection collider to match <see cref="DecalScale"/>.
	/// </summary>
	public void UpdateDecalDimensions() {
		if (!IsDecal) return;
		SignRuntime.UpdateDecalDimensions(this);
	}

	/// <summary>
	/// Re-renders sign faces, updates casing atlas &amp; LED state, and synchronises emission.
	/// </summary>
	public void RefreshVisuals() {
		UpdateDecalDimensions();
		if (GameManager.IsBatchMode || OwnerStructure == null) return;
		if (!SignRuntime.IsWorldRunning()) {
			ScheduleDeferredRefresh();
			return;
		}

		_phosphor.SyncRegistration(this);
		if (HasActivePicture) {
			_visuals.RenderPictureFaces(this);
			return;
		}

		if (!IsFlagSign) FrontFace.Enabled = true;
		_visuals.RenderStandardFaces(this, ScheduleDeferredRefresh);
	}

	/// <summary>Resolves the front label mesh renderer and material slot if not yet discovered.</summary>
	internal void EnsureFrontSurfaceResolved() {
		if (FrontFaceRenderer == null && OwnerStructure != null) {
			ResolveFrontSurface(OwnerStructure);
		}
	}

	/// <summary>Records the current battery LED state after casing visuals update.</summary>
	internal void SyncLastLedState() => LastLedState = BacklitPower.ComputeLedState(Owner, IsBacklit);

	/// <summary>Records the current backlit illumination state after emission updates.</summary>
	internal void SyncLastBacklitLit() => _lastBacklitLit = IsIlluminated;

	/// <summary>Records the current phosphor charge as rendered so future ticks can detect meaningful deltas.</summary>
	internal void MarkPhosphorChargeRendered() => _phosphor.MarkChargeRendered(PhosphorCharge);

	private void ResolveFrontSurface(Structure owner) {
		SignRuntime.PrepareOwnerSurface(this, owner, out MeshRenderer mr, out int matIdx);
		FrontFaceRenderer = mr;
		FrontMaterialIndex = matIdx;
	}

	private void OnDestroy() {
		if (!ReferenceEquals(Owner, null)) SignRuntime.UnregisterController(Owner);
		_phosphor.Unregister(this);
		SignRuntime.UnregisterPictureIfNeeded(this);
		_visuals.DestroyAll();
	}

	private void ScheduleDeferredRefresh() {
		_needsDeferredRefresh = true;
		enabled = true;
	}

	private void Update() {
		if (_needsDeferredRefresh && !GameManager.IsBatchMode && OwnerStructure != null && SignRuntime.IsWorldRunning()) {
			_needsDeferredRefresh = false;
			RefreshVisuals();
		}
		if (Owner == null || !IsBacklit) {
			if (!_needsDeferredRefresh) enabled = false;
			return;
		}
		UpdateBacklitRuntime();
	}

	private void UpdateBacklitRuntime() {
		if (BacklitPower.TryConsumePendingPowerInteract(out bool powered)) {
			SignRuntime.SyncPoweredInteractable(Owner, powered);
		}
		if (GameManager.IsBatchMode || !BacklitPower.ConsumeVisualsDirty()) return;

		bool nowLit = IsIlluminated;
		if (nowLit != _lastBacklitLit) {
			_lastBacklitLit = nowLit;
			_visuals.UpdateEmission(this, GetSignBackgroundColor());
		}
		RefreshBatteryLedIfNeeded();
	}

	/// <summary>Returns the sign's painted background colour (or dark charcoal when unpainted).</summary>
	public Color GetSignBackgroundColor() => SignRuntime.ResolveBackgroundColor(this);

	bool IPhosphorSurface.IsReadyToStep(float now) => _phosphor.IsReadyToStep(now);
	void IPhosphorSurface.DeferNextStep(float nextTime) => _phosphor.DeferNextStep(nextTime);

	void IPhosphorSurface.StepPhosphor(
		float now,
		float invGameHourSec,
		float solarIntensity,
		Vector3 sunDir,
		PhosphorSimulationManager.CachedLight[] lights
	) => _phosphor.Step(this, _visuals, now, invGameHourSec, solarIntensity, sunDir, lights);

	/// <summary>Returns true when viewerWorldPos is looking at the reverse side of a projecting Flag sign.</summary>
	public bool IsLookingAtBackFace(Vector3 viewerWorldPos) {
		if (!IsFlagSign) return false;
		Vector3 toViewer = (viewerWorldPos - transform.position).normalized;
		return Vector3.Dot(transform.right, toViewer) < 0f;
	}

	/// <summary>Applies updated front/back face configuration and optionally broadcasts the change over multiplayer.</summary>
	public void ApplyConfig(SignFaceState front, SignFaceState back, int? secondaryColorIndex = null, bool broadcast = true) {
		FrontFace = front;
		BackFace = back;
		if (!IsFlagSign) FrontFace.Enabled = true;
		SignRuntime.SanitizeArrowsIfDisallowed(this);
		if (secondaryColorIndex.HasValue) SecondaryColorIndex = secondaryColorIndex.Value;
		if (broadcast) ApplyAndSyncConfig();
		else RefreshVisuals();
	}

	/// <summary>Refreshes local visuals and broadcasts the current sign state to peers.</summary>
	public void ApplyAndSyncConfig() {
		RefreshVisuals();
		SignRuntime.BroadcastConfig(this);
		SignRuntime.NotifyDesignChanged(this);
	}

	/// <summary>Updates the picture source for the front or back face of a Picture Sign or Banner and optionally syncs over the network.</summary>
	public void SetPictureFace(bool backFace, PictureSourceKind source, int builtinIndex, string imageHash, bool broadcast = true) {
		if (!IsPictureSign && !IsBanner) return;
		SignPictureFaceState updated = new() { Source = source, BuiltinIndex = builtinIndex, ImageHash = imageHash ?? string.Empty };
		if (backFace && IsFlagSign) BackPicture = updated;
		else FrontPicture = updated;
		if (IsBanner && !GameManager.IsBatchMode) SignRuntime.RegisterPictureIfNeeded(this);
		if (broadcast) ApplyAndSyncConfig();
		else RefreshVisuals();
	}

	/// <summary>Clears any active picture on a Banner so it returns to solid-colour / icon / text mode.</summary>
	public void ClearPictureFace(bool broadcast = true) {
		if (!IsBanner) return;
		FrontPicture = NoPictureState;
		if (broadcast) ApplyAndSyncConfig();
		else RefreshVisuals();
	}

	/// <summary>Sentinel picture state indicating no picture is selected on a hybrid Banner.</summary>
	internal static readonly SignPictureFaceState NoPictureState = new() {
		Source = PictureSourceKind.Builtin,
		BuiltinIndex = -1,
		ImageHash = string.Empty
	};

	/// <summary>Returns <c>true</c> when <paramref name="face"/> selects an active picture rather than <see cref="NoPictureState"/>.</summary>
	internal static bool IsPictureFaceSelected(SignPictureFaceState face) => face.Source switch {
		PictureSourceKind.CustomBlob => !string.IsNullOrEmpty(face.ImageHash),
		PictureSourceKind.ModArtwork => !string.IsNullOrEmpty(face.ImageHash),
		_ => face.BuiltinIndex >= 0
	};

	/// <summary>Binds a newly streamed custom artwork texture to matching faces on this Picture Sign.</summary>
	internal void BindStreamedPicture(string hash, Texture2D tex) => _visuals.BindStreamedPicture(this, hash, tex);

	/// <summary>Binds the loading placeholder to custom artwork faces while out of range or decoding.</summary>
	internal void BindStreamedPlaceholder(bool? backFace = null) => _visuals.BindStreamedPlaceholder(this, backFace);

	// --- Backlit power delegation ---

	/// <summary>Returns watts demanded from <paramref name="cableNetwork"/> for backlighting and battery recharge.</summary>
	public float GetBacklitUsedPower(CableNetwork cableNetwork) =>
		IsBacklit ? BacklitPower.GetUsedPower(Owner, cableNetwork) : 0f;

	/// <summary>Accumulates mains power delivered to a backlit sign on the current electricity tick.</summary>
	public void OnBacklitReceivePower(CableNetwork cableNetwork, float powerAdded) {
		if (IsBacklit) BacklitPower.ReceivePower(Owner, cableNetwork, powerAdded, _lastBacklitLit, LastLedState);
	}

	/// <summary>Reconciles mains power and backup battery charge once per simulation tick.</summary>
	public void OnBacklitPowerTick() {
		if (IsBacklit) BacklitPower.OnPowerTick(Owner, _lastBacklitLit, LastLedState);
	}

	/// <summary>Checks whether backlit visual state or Powered interactable needs updating on the main thread.</summary>
	public void CheckBacklitPowerState() {
		if (IsBacklit) BacklitPower.CheckState(Owner, _lastBacklitLit, LastLedState);
	}

	private void RefreshBatteryLedIfNeeded() {
		if (!UsesCustomAtlas || GameManager.IsBatchMode) return;
		BatteryLedState current = BacklitPower.ComputeLedState(Owner, IsBacklit);
		if (current != LastLedState) {
			LastLedState = current;
			SignRuntime.ApplyCasingMaterial(this);
		}
	}
}
