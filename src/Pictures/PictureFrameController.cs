// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Networking;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Attached to every PictureFrame and flush-mounted Picture Decal to support proximity-streamed
/// custom artwork blobs, builtin pictures, cover UV tiling, and decal scaling.
/// </summary>
public class PictureFrameController : MonoBehaviour {
	public const float MinDecalScale = DecalVisuals.MinDecalScale;
	public const float MaxDecalScale = DecalVisuals.MaxDecalScale;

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
			PictureCache.OnBlobAvailable += HandleBlobAvailable;
			PictureStreamManager.RegisterFrame(this);
		}
	}

	private void OnDestroy() {
		PictureCache.OnBlobAvailable -= HandleBlobAvailable;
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

	private void HandleBlobAvailable(string hash) {
		if (SourceKind == PictureSourceKind.CustomBlob && !string.IsNullOrEmpty(ImageHash) && ImageHash == hash) {
			PictureStreamManager.NotifyBlobReady(hash);
		}
	}

	/// <summary>
	/// Selects a builtin picture by index and optionally syncs over multiplayer.
	/// </summary>
	public void SetBuiltinPicture(int index, bool broadcast = true) {
		SourceKind = PictureSourceKind.Builtin;
		ImageHash = string.Empty;
		IsStreamedIn = false;
		_boundTexture = null;

		if (_frame != null) {
			_frame.CurrentPictureIndex = index;
			ApplyBuiltinTexture();
		}

		if (broadcast) {
			SignageNetwork.SendPictureSet(_frame, SourceKind, index, string.Empty, DecalScale);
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
		DecalScale = Mathf.Clamp(scale, MinDecalScale, MaxDecalScale);
		if (IsDecal) {
			Texture tex = null;
			if (!GameManager.IsBatchMode) {
				Material mat = ResolvePictureMaterial();
				tex = mat != null ? mat.mainTexture : _boundTexture;
			}
			DecalVisuals.UpdateDimensions(this, _frame, tex);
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

		if (SourceKind != PictureSourceKind.CustomBlob || !PictureSanitizer.IsValidHash(ImageHash)) {
			ApplyBuiltinTexture();
			return;
		}

		PictureStreamManager.RequestImmediateCheck();
	}

	internal void BindStreamedPicture(Texture2D tex) {
		if (tex == null || _boundTexture == tex) return;
		Material mat = ResolvePictureMaterial();
		if (mat != null) {
			mat.mainTexture = tex;
			ApplySurfaceLayout(mat, tex);
			_boundTexture = tex;
		}
	}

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
				DecalVisuals.UpdateBacking(this, null, ref _backAlphaMask, ref _ownedBackMaterial);
			}
		}
	}

	internal void BindDecalMaterialToFrame() {
		if (GameManager.IsBatchMode || !IsDecal) return;
		_frame ??= GetComponent<PictureFrame>();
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
			DecalVisuals.UpdateDimensions(this, _frame, tex);
			DecalVisuals.UpdateBacking(this, tex, ref _backAlphaMask, ref _ownedBackMaterial);
			return;
		}
		TextureUtility.ApplyCoverTiling(mat, tex, GetFrameAspect());
	}

	private float GetFrameAspect() {
		if (_frame != null && _frame.Renderers != null && _frame.Renderers.Count > 0) {
			Renderer r = _frame.Renderers[0].GetRenderer();
			MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
			if (mf != null && mf.sharedMesh != null) {
				Vector3 size = mf.sharedMesh.bounds.size;
				if (size.x > 0.05f && size.y > 0.05f) {
					float ratio = size.x / size.y;
					bool matchesOrientation = _frame.Orientation switch {
						FrameOrientation.Portrait => ratio < 1f,
						FrameOrientation.Landscape => ratio > 1f,
						_ => true
					};
					if (matchesOrientation) {
						return ratio;
					}
				}
			}
		}

		if (_frame != null) {
			return _frame.Orientation switch {
				FrameOrientation.Portrait => 0.75f,
				FrameOrientation.Landscape => 1.3333f,
				_ => 1f
			};
		}
		return 1f;
	}

	private Material ResolvePictureMaterial() {
		if (_frame == null) return null;
		if (IsDecal) {
			MeshRenderer mr = DecalRenderer;
			if (mr == null || !mr.transform.IsChildOf(transform)) {
				Transform quad = transform.Find("FlushDecalQuad");
				if (quad != null) {
					mr = quad.GetComponent<MeshRenderer>();
					DecalRenderer = mr;
				}
			}
			if (mr != null) {
				mr.SetPropertyBlock(null);
				Material mat = TrackOwnedPictureMaterial(mr.material);
				Material[] shared = mr.sharedMaterials;
				if (shared == null || shared.Length < 2 || shared[0] != mat || shared[1] != mat) {
					mr.sharedMaterials = new[] { mat, mat };
				}
				_frame.PictureImage = mat;
				return mat;
			}
			return _frame.PictureImage;
		}

		if (_frame.Renderers != null && _frame.Renderers.Count > 0) {
			Renderer r = _frame.Renderers[0].GetRenderer();
			if (r != null) {
				Material[] mats = r.materials;
				if (mats != null && mats.Length > 1) {
					Material mat = TrackOwnedPictureMaterial(mats[1]);
					_frame.PictureImage = mat;
					return mat;
				}
				if (mats != null && mats.Length == 1) {
					Material mat = TrackOwnedPictureMaterial(mats[0]);
					_frame.PictureImage = mat;
					return mat;
				}
			}
		}

		return _frame.PictureImage;
	}

	private Material TrackOwnedPictureMaterial(Material next) {
		if (_ownedPictureMaterial != null && _ownedPictureMaterial != next) {
			Destroy(_ownedPictureMaterial);
		}
		_ownedPictureMaterial = next;
		return next;
	}
}
