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
/// Sibling component attached to Sign, Pipe Label, and Cable Label prefabs.
/// Keeps the underlying vanilla/modded Device intact while adding icon/text/arrow/station
/// compositing, picture streaming, dual-can &amp; phosphor spray painting, and backlit backup power.
/// </summary>
public class SignController : MonoBehaviour, IPhosphorSurface {
	private static readonly ConcurrentDictionary<Device, SignController> ControllersByDevice = new();
	private static readonly ConcurrentDictionary<(Mesh Mesh, int Submesh), float> StripAspectCache = new();
	private const float DefaultStripLabelAspect = 2.5f;

	public SignLayoutMode LayoutMode = SignLayoutMode.Text1x1;
	public SignMountMode MountMode = SignMountMode.Flat;
	public SignLightingMode LightingMode = SignLightingMode.Standard;

	public MeshRenderer BackFaceRenderer;
	public int BackMaterialIndex;
	public bool UsesCustomAtlas;
	public bool RotateFaceTexture90CW;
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
	public bool IsIconSign => LayoutMode is SignLayoutMode.Icon1x1 or SignLayoutMode.IconArrow2x1;
	public bool IsPictureSign => LayoutMode is SignLayoutMode.Picture1x1 or SignLayoutMode.Picture2x1;
	public bool IsStationSign => LayoutMode == SignLayoutMode.Station2x1;
	public bool IsFlagSign => MountMode == SignMountMode.Flag;
	public bool IsBacklit => LightingMode == SignLightingMode.Backlit;
	public bool IsPhotoluminescent => !IsBacklit && !IsPictureSign
		&& (PrimaryPhosphor != PhosphorColorId.None || SecondaryPhosphor != PhosphorColorId.None);
	public bool IsIlluminated => IsBacklit ? BacklitPower.IsLit(Owner) : IsPhotoluminescent;

	bool IPhosphorSurface.IsSurfaceAlive => this != null && Owner != null && IsPhotoluminescent;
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

	private (int Width, int Height) GetCanvasSize() {
		if (!IsStripLabel) {
			return (IsWide ? 1024 : 512, 512);
		}
		float aspect = ResolveStripLabelAspect();
		int height = Mathf.Clamp(Mathf.RoundToInt(1024f / aspect / 4f) * 4, 256, 512);
		return (1024, height);
	}

	/// <summary>
	/// Measures the physical UV aspect ratio (|dP/du| / |dP/dv|) of the label submesh when readable,
	/// falling back to the vanilla Pipe Label surface ratio (~2.5:1) so icons and text never stretch.
	/// </summary>
	private float ResolveStripLabelAspect() {
		if (FrontFaceRenderer == null || FrontMaterialIndex < 0) {
			return DefaultStripLabelAspect;
		}
		MeshFilter mf = FrontFaceRenderer.GetComponent<MeshFilter>();
		Mesh mesh = mf != null ? mf.sharedMesh : null;
		if (mesh == null || !mesh.isReadable || FrontMaterialIndex >= mesh.subMeshCount) {
			return DefaultStripLabelAspect;
		}
		var key = (mesh, FrontMaterialIndex);
		if (StripAspectCache.TryGetValue(key, out float cached)) {
			return cached;
		}

		Vector3[] verts = mesh.vertices;
		Vector2[] uvs = mesh.uv;
		int[] tris = mesh.GetTriangles(FrontMaterialIndex);
		if (verts == null || uvs == null || uvs.Length != verts.Length || tris == null || tris.Length < 3) {
			StripAspectCache[key] = DefaultStripLabelAspect;
			return DefaultStripLabelAspect;
		}

		double sumDu = 0.0;
		double sumDv = 0.0;
		double totalWeight = 0.0;
		for (int i = 0; i + 2 < tris.Length; i += 3) {
			int i0 = tris[i];
			int i1 = tris[i + 1];
			int i2 = tris[i + 2];
			Vector3 dp1 = verts[i1] - verts[i0];
			Vector3 dp2 = verts[i2] - verts[i0];
			Vector2 duv1 = uvs[i1] - uvs[i0];
			Vector2 duv2 = uvs[i2] - uvs[i0];
			float det = duv1.x * duv2.y - duv2.x * duv1.y;
			float absDet = Mathf.Abs(det);
			if (absDet < 1e-7f) continue;

			float invDet = 1f / det;
			Vector3 dPdu = (dp1 * duv2.y - dp2 * duv1.y) * invDet;
			Vector3 dPdv = (dp2 * duv1.x - dp1 * duv2.x) * invDet;
			sumDu += dPdu.magnitude * absDet;
			sumDv += dPdv.magnitude * absDet;
			totalWeight += absDet;
		}

		float aspect = (totalWeight > 1e-7 && sumDv > 1e-7)
			? Mathf.Clamp((float)(sumDu / sumDv), 1.5f, 5f)
			: DefaultStripLabelAspect;
		StripAspectCache[key] = aspect;
		return aspect;
	}

	/// <summary>
	/// Initialises textures, materials, defaults, and streaming hooks when the owning Device wakes.
	/// </summary>
	public void OnSignAwake(Device owner) {
		Owner = owner;
		if (owner != null) {
			ControllersByDevice[owner] = this;
		}
		ResolveFrontSurface(owner);
		TextureUtility.EnsureRendererPropertyDictionaries(owner);

		if (IsBacklit && Owner.UsedPower <= 0f) {
			Owner.UsedPower = 5f;
		}

		ApplyInitialDefaults(owner);
		BindLiveMaterials(normalizeNew: true);

		if (!GameManager.IsBatchMode) {
			if (IsPictureSign) {
				PictureCache.OnBlobAvailable += HandlePictureBlobAvailable;
				PictureStreamManager.RegisterSign(this);
			} else {
				(int w, int h) = GetCanvasSize();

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

	private void ApplyInitialDefaults(Device owner) {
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
				: (CableLabelsCompat.IsCableLabel(owner) ? "Cable Label" : (owner.DisplayName ?? string.Empty));
		}
	}

	private void ResolveFrontSurface(Device owner) {
		if (owner is Sign sign) {
			FrontFaceRenderer = sign.MeshRenderer;
			FrontMaterialIndex = sign.materialLabelIndex;
		} else if (owner is Label pipeLabel) {
			FrontFaceRenderer = pipeLabel.MeshRenderer;
			FrontMaterialIndex = pipeLabel.materialLabelIndex;
		} else if (CableLabelsCompat.TryGetLabelSurface(owner, out MeshRenderer mr, out int matIdx)) {
			FrontFaceRenderer = mr;
			FrontMaterialIndex = matIdx;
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
		if (_needsDeferredRefresh && !GameManager.IsBatchMode && Owner != null && GameManager.GameState == GameState.Running) {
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
		int swatchIdx = TextureUtility.GetCustomColorIndex(Owner);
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
		if (GameManager.IsBatchMode || Owner == null) {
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

		RenderFace(_frontTexture, _frontEmissionTexture, FrontFace, bg, fgOverride, isGlow);
		if (IsFlagSign) {
			RenderFace(_backTexture, _backEmissionTexture, BackFace, bg, fgOverride, isGlow);
		}

		FinalizeFrameVisuals(bg);
	}

	private void RenderFace(
		Texture2D target,
		Texture2D emissionTarget,
		SignFaceState face,
		Color bg,
		Color? fgOverride,
		bool isGlow
	) {
		if (target == null) return;

		SignFaceLayout layout = SignLayoutCalculator.Compute(target.width, target.height, LayoutMode, face);
		Texture2D textMask = null;
		Texture2D badgeMask = null;
		Texture2D stationCircleMask = null;
		try {
			if (layout.HasText) {
				textMask = SignTextRenderer.RenderTextMask(face.Text, layout.TextRect.width, layout.TextRect.height, layout.TextAlignment);
				if (textMask == null && !string.IsNullOrWhiteSpace(face.Text)) {
					ScheduleDeferredRefresh();
				}
			}
			if (layout.HasBadgeText) {
				string badgeText = IsStationSign ? layout.StationLineLabel : face.BadgeCode;
				badgeMask = SignTextRenderer.RenderTextMask(badgeText, layout.BadgeTextRect.width, layout.BadgeTextRect.height, layout.BadgeTextAlignment);
				if (badgeMask == null && !string.IsNullOrWhiteSpace(badgeText)) {
					ScheduleDeferredRefresh();
				}
			}
			if (layout.HasStationCircleCode) {
				stationCircleMask = SignTextRenderer.RenderTextMask(
					layout.StationCircleCode,
					layout.StationCircleCodeRect.width,
					layout.StationCircleCodeRect.height,
					TextAlignmentOptions.Center
				);
				if (stationCircleMask == null && !string.IsNullOrWhiteSpace(layout.StationCircleCode)) {
					ScheduleDeferredRefresh();
				}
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
				rotate90CW: RotateFaceTexture90CW
			);
		} finally {
			if (textMask != null) Destroy(textMask);
			if (badgeMask != null) Destroy(badgeMask);
			if (stationCircleMask != null) Destroy(stationCircleMask);
		}
	}

	private void BindLiveMaterials(bool normalizeNew) {
		if (FrontFaceRenderer == null && Owner != null) {
			ResolveFrontSurface(Owner);
		}
		if (FrontFaceRenderer != null && FrontMaterialIndex >= 0) {
			Material[] mats = FrontFaceRenderer.materials;
			if (mats != null && FrontMaterialIndex < mats.Length) {
				Material nextFront = mats[FrontMaterialIndex];
				bool replaced = _frontMaterial != nextFront;
				if (replaced) {
					if (_frontMaterial != null) {
						Destroy(_frontMaterial);
					}
					_boundFrontPictureSource = null;
				}
				_frontMaterial = nextFront;
				if (replaced && normalizeNew && _frontMaterial != null) {
					SignModelLoader.NormalizeLabelMaterial(_frontMaterial);
				}
				if (Owner is Sign ownerSign) {
					ownerSign._material = _frontMaterial;
				}
				if (_frontTexture != null && _frontMaterial != null) {
					_frontMaterial.mainTexture = _frontTexture;
				}
			}
		}

		if (IsFlagSign && BackFaceRenderer != null) {
			Material[] mats = BackFaceRenderer.materials;
			if (mats != null && BackMaterialIndex >= 0 && BackMaterialIndex < mats.Length) {
				Material nextBack = mats[BackMaterialIndex];
				bool replaced = _backMaterial != nextBack;
				if (replaced) {
					if (_backMaterial != null) {
						Destroy(_backMaterial);
					}
					_boundBackPictureSource = null;
				}
				_backMaterial = nextBack;
				if (replaced && normalizeNew && _backMaterial != null) {
					SignModelLoader.NormalizeLabelMaterial(_backMaterial);
				}
				if (_backTexture != null && _backMaterial != null) {
					_backMaterial.mainTexture = _backTexture;
				}
			}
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
			Texture2D rotated = CreateRotatedSquarePicture(tex);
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

	private static Texture2D CreateRotatedSquarePicture(Texture2D src) {
		const int size = 512;
		Texture2D readable = TextureUtility.CopyToReadable(src);
		if (readable == null) return null;
		try {
			int srcW = readable.width;
			int srcH = readable.height;
			Color32[] srcPx = readable.GetPixels32();
			Color32[] square = new Color32[size * size];

			// Centre-crop cover into a square before rotating 90 deg CW
			int cropSide = Mathf.Min(srcW, srcH);
			int x0 = (srcW - cropSide) / 2;
			int y0 = (srcH - cropSide) / 2;
			for (int y = 0; y < size; y++) {
				int sy = y0 + (y * cropSide) / size;
				int dstRow = y * size;
				int srcRow = sy * srcW;
				for (int x = 0; x < size; x++) {
					int sx = x0 + (x * cropSide) / size;
					square[dstRow + x] = srcPx[srcRow + sx];
				}
			}

			Color32[] rotated = SignTextureCompositor.RotateSquarePixels90CW(square, size);
			Texture2D dst = CreateSignTexture(size, size);
			dst.SetPixels32(rotated);
			dst.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			return dst;
		} finally {
			Destroy(readable);
		}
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
			mat.EnableKeyword("_EMISSION");
			mat.globalIlluminationFlags = isPhotoluminescent
				? MaterialGlobalIlluminationFlags.EmissiveIsBlack
				: MaterialGlobalIlluminationFlags.None;
			if (mat.HasProperty(TextureUtility.EmissionMapId)) {
				mat.SetTexture(TextureUtility.EmissionMapId, faceTex);
			}
			if (mat.HasProperty(TextureUtility.EmissionColorId)) {
				mat.SetColor(TextureUtility.EmissionColorId, Color.white * intensity);
			}
		} else {
			if (mat.HasProperty(TextureUtility.EmissionColorId)) {
				mat.SetColor(TextureUtility.EmissionColorId, Color.black);
			}
			if (mat.HasProperty(TextureUtility.EmissionMapId)) {
				mat.SetTexture(TextureUtility.EmissionMapId, null);
			}
			mat.DisableKeyword("_EMISSION");
		}
	}

	private void SyncPhosphorRegistration() {
		if (GameManager.IsBatchMode) return;
		bool shouldRun = IsPhotoluminescent && Owner != null && !Owner.IsCursor;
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

	public float GetBacklitUsedPower(CableNetwork cableNetwork) =>
		IsBacklit ? BacklitPower.GetUsedPower(Owner, cableNetwork) : 0f;

	public void OnBacklitReceivePower(CableNetwork cableNetwork, float powerAdded) {
		if (IsBacklit) {
			BacklitPower.ReceivePower(Owner, cableNetwork, powerAdded, _lastBacklitLit, LastLedState);
		}
	}

	public void OnBacklitPowerTick() {
		if (IsBacklit) {
			BacklitPower.OnPowerTick(Owner, _lastBacklitLit, LastLedState);
		}
	}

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
