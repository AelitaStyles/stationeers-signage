// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Icons;
using Signage.Networking;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Attached to every PictureFrame and flush-mounted Picture Decal to support proximity-streamed
/// custom artwork blobs, builtin pictures, cover UV tiling, and decal scaling.
/// </summary>
public class PictureFrameController : MonoBehaviour {
	public const float MinDecalScale = PictureDecalVisuals.MinDecalScale;
	public const float MaxDecalScale = PictureDecalVisuals.MaxDecalScale;

	public bool IsDecal;
	public MeshRenderer DecalRenderer;
	public MeshRenderer DecalBackRenderer;
	public PictureSourceKind SourceKind = PictureSourceKind.Builtin;
	public string ImageHash = string.Empty;
	public float DecalScale = 1f;

	internal bool IsStreamedIn;

	private PictureFrame _frame;
	private Texture2D _boundTexture;
	private Texture2D _backAlphaMask;
	private Material _ownedPictureMaterial;
	private Material _ownedBackMaterial;

	private void Awake() {
		_frame = GetComponent<PictureFrame>();
		if (!GameManager.IsBatchMode) {
			PictureStreamManager.RegisterFrame(this);
		}
	}

	private void OnDestroy() {
		PictureStreamManager.UnregisterFrame(this);
		if (_backAlphaMask != null) {
			Destroy(_backAlphaMask);
			_backAlphaMask = null;
		}
		if (_ownedPictureMaterial != null) {
			Destroy(_ownedPictureMaterial);
			_ownedPictureMaterial = null;
		}
		if (_ownedBackMaterial != null) {
			Destroy(_ownedBackMaterial);
			_ownedBackMaterial = null;
		}
	}

	/// <summary>
	/// Clamps a builtin picture index into <paramref name="frame"/>'s available picture list (or non-negative when unavailable).
	/// </summary>
	internal static int ClampBuiltinIndex(PictureFrame frame, int index) {
		int count = frame?.PicturesToChooseFrom?.Count ?? 0;
		return count > 0 ? Mathf.Clamp(index, 0, count - 1) : Mathf.Max(0, index);
	}

	/// <summary>
	/// Sanitises a frame's image hash or mod artwork key according to <paramref name="kind"/>.
	/// </summary>
	internal static string SanitizeImageHash(PictureSourceKind kind, string rawHash) => kind switch {
		PictureSourceKind.CustomBlob => PictureSanitizer.IsValidHash(rawHash) ? rawHash : string.Empty,
		PictureSourceKind.ModArtwork => IconRegistry.SanitizeKey(rawHash),
		_ => string.Empty
	};

	/// <summary>
	/// Selects a builtin picture by index and optionally syncs over multiplayer.
	/// </summary>
	public void SetBuiltinPicture(int index, bool broadcast = true) {
		int clampedIndex = ClampBuiltinIndex(_frame, index);
		SourceKind = PictureSourceKind.Builtin;
		ImageHash = string.Empty;
		IsStreamedIn = false;
		_boundTexture = null;

		if (_frame != null) {
			_frame.CurrentPictureIndex = clampedIndex;
			ApplyBuiltinTexture();
		}

		if (broadcast) {
			SignageNetwork.SendPictureSet(_frame, SourceKind, clampedIndex, string.Empty, DecalScale);
		}
	}

	/// <summary>
	/// Selects a keyed mod artwork entry and applies it immediately.
	/// </summary>
	public void SetModArtwork(string artworkKey, bool broadcast = true) {
		string cleanKey = IconRegistry.SanitizeKey(artworkKey);
		if (string.IsNullOrEmpty(cleanKey)) {
			return;
		}
		SourceKind = PictureSourceKind.ModArtwork;
		ImageHash = cleanKey;
		IsStreamedIn = false;
		_boundTexture = null;

		ApplyModArtworkTexture();

		if (broadcast && _frame != null) {
			SignageNetwork.SendPictureSet(_frame, SourceKind, _frame.CurrentPictureIndex, cleanKey, DecalScale);
		}
	}

	/// <summary>
	/// Selects a content-addressed custom artwork blob and queues proximity streaming.
	/// </summary>
	public void SetCustomBlob(string sha256Hex, bool broadcast = true) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) {
			return;
		}
		SourceKind = PictureSourceKind.CustomBlob;
		ImageHash = sha256Hex;
		_boundTexture = null;

		PictureStreamManager.RequestImmediateCheck();

		if (broadcast) {
			SignageNetwork.SendPictureSet(_frame, SourceKind, _frame != null ? _frame.CurrentPictureIndex : 0, sha256Hex, DecalScale);
		}
	}

	/// <summary>
	/// Updates the decal scale multiplier and resizes the quad/collider immediately.
	/// </summary>
	public void SetDecalScale(float scale, bool broadcast = true) {
		DecalScale = IsDecal ? Mathf.Clamp(scale, MinDecalScale, MaxDecalScale) : 1f;
		if (IsDecal) {
			Texture tex = null;
			if (!GameManager.IsBatchMode) {
				Material mat = ResolvePictureMaterial();
				tex = mat != null ? mat.mainTexture : _boundTexture;
			}
			PictureDecalVisuals.UpdateDimensions(this, _frame, tex);
		}
		if (broadcast && _frame != null) {
			SignageNetwork.SendPictureSet(_frame, SourceKind, _frame.CurrentPictureIndex, ImageHash, DecalScale);
		}
	}

	/// <summary>
	/// Applies the current picture state (rendering builtin images immediately or scheduling proximity streaming for custom blobs).
	/// </summary>
	public void ApplyCurrentPicture() {
		if (GameManager.IsBatchMode || _frame == null) return;

		if (SourceKind == PictureSourceKind.ModArtwork) {
			ApplyModArtworkTexture();
			return;
		}
		if (SourceKind != PictureSourceKind.CustomBlob || !PictureSanitizer.IsValidHash(ImageHash)) {
			ApplyBuiltinTexture();
			return;
		}

		PictureStreamManager.RequestImmediateCheck();
	}

	private void ApplyModArtworkTexture() {
		if (GameManager.IsBatchMode || _frame == null) return;
		Texture2D tex = BuiltinPictureRegistry.GetModArtworkTexture(ImageHash);
		if (tex != null) {
			BindStreamedPicture(tex);
		} else {
			BindStreamedPlaceholder();
		}
	}

	/// <summary>Binds a streamed custom picture texture onto this frame or decal.</summary>
	internal void BindStreamedPicture(Texture2D tex) {
		if (tex == null || _boundTexture == tex) return;
		Material mat = ResolvePictureMaterial();
		if (mat != null) {
			mat.mainTexture = tex;
			ApplySurfaceLayout(mat, tex);
			_boundTexture = tex;
		}
	}

	/// <summary>Binds the placeholder texture while a custom picture is still streaming.</summary>
	internal void BindStreamedPlaceholder() {
		Texture2D placeholder = PictureCache.GetPlaceholderTexture();
		if (placeholder == null || _boundTexture == placeholder) return;
		Material mat = ResolvePictureMaterial();
		if (mat != null) {
			mat.mainTexture = placeholder;
			mat.mainTextureScale = Vector2.one;
			mat.mainTextureOffset = Vector2.zero;
			_boundTexture = placeholder;
			if (IsDecal) {
				PictureDecalVisuals.UpdateBacking(this, null, ref _backAlphaMask, ref _ownedBackMaterial);
			}
		}
	}

	/// <summary>Binds the cloned decal material to <see cref="PictureFrame.PictureImage"/>.</summary>
	internal void BindDecalMaterialToFrame() {
		if (GameManager.IsBatchMode || !IsDecal) return;
		if (_frame == null) _frame = GetComponent<PictureFrame>();
		if (_frame == null) return;
		Material mat = ResolvePictureMaterial();
		if (mat != null) {
			_frame.PictureImage = mat;
		}
	}

	private void ApplyBuiltinTexture() {
		if (GameManager.IsBatchMode || _frame == null) return;
		Material mat = ResolvePictureMaterial();
		if (mat != null) {
			_frame.PictureImage = mat;
		}
		_frame.ChangePicture();
		if (mat != null) {
			ApplySurfaceLayout(mat, mat.mainTexture);
		}
	}

	private void ApplySurfaceLayout(Material mat, Texture tex) {
		if (mat == null) return;
		if (IsDecal) {
			mat.mainTextureScale = Vector2.one;
			mat.mainTextureOffset = Vector2.zero;
			PictureDecalVisuals.UpdateDimensions(this, _frame, tex);
			PictureDecalVisuals.UpdateBacking(this, tex, ref _backAlphaMask, ref _ownedBackMaterial);
			return;
		}
		// Vanilla PictureFrameImages are pre-squashed into 1024x1024 squares to unsquash 1:1 on the 4:3 / 3:4 canvas.
		if (SourceKind == PictureSourceKind.Builtin
			&& _frame != null
			&& BuiltinPictureRegistry.IsVanillaFramePicture(_frame, _frame.CurrentPictureIndex)) {
			mat.mainTextureScale = Vector2.one;
			mat.mainTextureOffset = Vector2.zero;
			return;
		}
		PrefabTextureHelper.ApplyCoverTiling(mat, tex, GetFrameAspect());
	}

	private float GetFrameAspect() {
		if (_frame != null) {
			// All 16 vanilla PictureFrame variants have an exact 4:3 (Landscape) or 3:4 (Portrait) inner canvas (submesh 1).
			return _frame.Orientation switch {
				FrameOrientation.Portrait => 3f / 4f,
				FrameOrientation.Landscape => 4f / 3f,
				_ => 1f
			};
		}
		return 1f;
	}

	private Material ResolvePictureMaterial() {
		if (_frame == null) return null;
		return IsDecal ? ResolveDecalMaterial() : ResolveStandardFrameMaterial();
	}

	private Material ResolveDecalMaterial() {
		MeshRenderer mr = ResolveDecalRenderer();
		if (mr == null) return _frame.PictureImage;

		mr.SetPropertyBlock(null);
		Material mat = TrackOwnedPictureMaterial(mr.material);
		Material[] shared = mr.sharedMaterials;
		if (shared == null || shared.Length < 2 || shared[0] != mat || shared[1] != mat) {
			mr.sharedMaterials = new[] { mat, mat };
		}
		_frame.PictureImage = mat;
		return mat;
	}

	private MeshRenderer ResolveDecalRenderer() {
		if (DecalRenderer != null && DecalRenderer.transform.IsChildOf(transform)) {
			return DecalRenderer;
		}
		Transform quad = transform.Find("FlushDecalQuad");
		if (quad != null) {
			DecalRenderer = quad.GetComponent<MeshRenderer>();
		}
		return DecalRenderer;
	}

	private Material ResolveStandardFrameMaterial() {
		if (_frame.Renderers == null || _frame.Renderers.Count == 0) return _frame.PictureImage;

		Renderer r = _frame.Renderers[0].GetRenderer();
		Material[] mats = r != null ? r.materials : null;
		if (mats == null || mats.Length == 0) return _frame.PictureImage;

		Material mat = TrackOwnedPictureMaterial(mats.Length > 1 ? mats[1] : mats[0]);
		_frame.PictureImage = mat;
		return mat;
	}

	private Material TrackOwnedPictureMaterial(Material next) {
		if (_ownedPictureMaterial != null && _ownedPictureMaterial != next) {
			Destroy(_ownedPictureMaterial);
		}
		_ownedPictureMaterial = next;
		return next;
	}
}
