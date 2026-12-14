// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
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
/// Face compositing, text masking, live/picture material binding, streamed picture updates, and
/// emission handling for <see cref="SignController"/>.
/// </summary>
public partial class SignController {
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
		if (face.Source == PictureSourceKind.ModArtwork) {
			return BuiltinPictureRegistry.GetModArtworkTexture(face.ImageHash) ?? PictureCache.GetPlaceholderTexture();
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

	/// <summary>Binds a streamed custom picture texture onto any face matching <paramref name="hash"/>.</summary>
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
}
