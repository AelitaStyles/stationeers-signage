// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Icons;
using Signage.Paint;
using Signage.Pictures;
using Signage.Utilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Signs;

/// <summary>
/// Owns GPU textures, live material instances, colour resolution, and face rendering/emission
/// for a <see cref="SignController"/>.
/// </summary>
internal sealed class SignVisualBuffers {
	private Texture2D _frontTexture;
	private Texture2D _backTexture;
	private Texture2D _frontEmissionTexture;
	private Texture2D _backEmissionTexture;
	private Texture2D _boundFrontPictureSource;
	private Texture2D _boundBackPictureSource;
	private Material _frontMaterial;
	private Material _backMaterial;

	/// <summary>Initialises face materials and backing textures when the sign wakes on a client.</summary>
	public void InitializeClientVisuals(SignController sign) {
		BindLiveMaterials(sign, normalizeNew: true);
		if (sign.IsPictureSign) {
			PictureStreamManager.RegisterSign(sign);
			return;
		}

		(int w, int h) = SignSurfaceResolver.GetCanvasSize(sign);
		if (SignSurfaceResolver.IsSquarishModularPlate(sign.OwnerStructure, sign.FrontFaceRenderer, sign.FrontMaterialIndex)) {
			sign.LayoutMode = SignLayoutMode.Icon1x1;
		}

		_frontTexture = CreateSignTexture(w, h);
		if (_frontMaterial != null) _frontMaterial.mainTexture = _frontTexture;

		if (sign.IsFlagSign && _backMaterial != null) {
			_backTexture = CreateSignTexture(w, h);
			_backMaterial.mainTexture = _backTexture;
		}
	}

	/// <summary>Destroys all owned textures and instanced face materials.</summary>
	public void DestroyAll() {
		DestroyAndClear(ref _frontTexture);
		DestroyAndClear(ref _backTexture);
		DestroyAndClear(ref _frontEmissionTexture);
		DestroyAndClear(ref _backEmissionTexture);
		DestroyAndClear(ref _frontMaterial);
		DestroyAndClear(ref _backMaterial);
	}

	/// <summary>Renders standard text/icon/station/strip faces onto the sign's backing textures.</summary>
	public void RenderStandardFaces(SignController sign, Action scheduleDeferredRefresh) {
		BindLiveMaterials(sign, normalizeNew: false);
		Color bg = SignColorAndDefaults.ResolveBackgroundColor(sign);
		Color? fgOverride = SignColorAndDefaults.ResolveForegroundOverrideColor(sign);
		bool isGlow = sign.IsPhotoluminescent;

		EnsureEmissionTextures(sign, isGlow);
		SignFaceRenderer.RenderStandardFace(sign, _frontTexture, _frontEmissionTexture, sign.FrontFace, bg, fgOverride, isGlow, isBackFace: false, scheduleDeferredRefresh);
		if (sign.IsFlagSign) {
			SignFaceRenderer.RenderStandardFace(sign, _backTexture, _backEmissionTexture, sign.BackFace, bg, fgOverride, isGlow, isBackFace: true, scheduleDeferredRefresh);
		}

		FinalizeFrameVisuals(sign, bg);
	}

	/// <summary>Renders picture faces and requests proximity streaming when custom blobs are assigned.</summary>
	public void RenderPictureFaces(SignController sign) {
		BindLiveMaterials(sign, normalizeNew: true);
		Color bg = SignColorAndDefaults.ResolveBackgroundColor(sign);

		BindPictureMaterial(sign, _frontMaterial, SignPictureTextureResolver.ResolvePictureFaceTexture(sign.FrontPicture));
		if (sign.IsFlagSign) {
			BindPictureMaterial(sign, _backMaterial, SignPictureTextureResolver.ResolvePictureFaceTexture(sign.BackPicture));
		}

		FinalizeFrameVisuals(sign, bg);

		if (SignPictureTextureResolver.IsCustomBlobPicture(sign.FrontPicture)
			|| (sign.IsFlagSign && SignPictureTextureResolver.IsCustomBlobPicture(sign.BackPicture))) {
			PictureStreamManager.RequestImmediateCheck();
		}
	}

	/// <summary>Binds a streamed custom picture texture onto any face matching <paramref name="hash"/>.</summary>
	public void BindStreamedPicture(SignController sign, string hash, Texture2D tex) {
		if (!sign.IsPictureSign || tex == null || string.IsNullOrEmpty(hash)) return;
		bool changed = false;
		if (sign.FrontPicture.Source == PictureSourceKind.CustomBlob && sign.FrontPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(sign, _frontMaterial, tex);
		}
		if (sign.IsFlagSign && sign.BackPicture.Source == PictureSourceKind.CustomBlob && sign.BackPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(sign, _backMaterial, tex);
		}
		if (changed) {
			UpdateEmission(sign, SignColorAndDefaults.ResolveBackgroundColor(sign));
		}
	}

	/// <summary>Binds the loading placeholder to the specified face (or both when <paramref name="backFace"/> is null).</summary>
	public void BindStreamedPlaceholder(SignController sign, bool? backFace) {
		if (!sign.IsPictureSign) return;
		Texture2D placeholder = SignPictureTextureResolver.GetPlaceholderTexture();
		bool changed = false;
		if (backFace != true && sign.FrontPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(sign, _frontMaterial, placeholder);
		}
		if (backFace != false && sign.IsFlagSign && sign.BackPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(sign, _backMaterial, placeholder);
		}
		if (changed) {
			UpdateEmission(sign, SignColorAndDefaults.ResolveBackgroundColor(sign));
		}
	}

	/// <summary>Updates emission on both faces and the optional backlit point light.</summary>
	public void UpdateEmission(SignController sign, Color bgColor) {
		bool lit = sign.IsIlluminated;
		float intensity = ComputeEmissionIntensity(sign);
		bool frontEnabled = sign.IsPictureSign || sign.FrontFace.Enabled;
		bool backEnabled = sign.IsPictureSign || sign.BackFace.Enabled;

		Texture2D frontMap = ResolveEmissionMap(sign, _frontMaterial, _frontEmissionTexture, _frontTexture);
		SignFaceRenderer.ApplyFaceEmission(_frontMaterial, frontMap, lit && frontEnabled, intensity, isPhotoluminescent: sign.IsPhotoluminescent);

		if (sign.IsFlagSign) {
			Texture2D backMap = ResolveEmissionMap(sign, _backMaterial, _backEmissionTexture, _backTexture);
			SignFaceRenderer.ApplyFaceEmission(_backMaterial, backMap, lit && backEnabled, intensity, isPhotoluminescent: sign.IsPhotoluminescent);
		}

		if (sign.IsPhotoluminescent) {
			sign.MarkPhosphorChargeRendered();
		}
		UpdateBacklightGlow(sign.BacklightGlow, bgColor, lit && (frontEnabled || (sign.IsFlagSign && backEnabled)));
	}

	/// <summary>Updates phosphor emission intensity on live face materials after a charge tick.</summary>
	public void ApplyPhosphorEmission(SignController sign) {
		float intensity = ComputeEmissionIntensity(sign);
		SignFaceRenderer.ApplyFaceEmission(_frontMaterial, (_frontEmissionTexture != null ? _frontEmissionTexture : _frontTexture), sign.FrontFace.Enabled, intensity, isPhotoluminescent: true);
		if (sign.IsFlagSign) {
			SignFaceRenderer.ApplyFaceEmission(_backMaterial, (_backEmissionTexture != null ? _backEmissionTexture : _backTexture), sign.BackFace.Enabled, intensity, isPhotoluminescent: true);
		}
	}

	private static float ComputeEmissionIntensity(SignController sign) {
		if (sign.IsBacklit) return 0.85f;
		if (!sign.IsPhotoluminescent) return 0f;
		bool hasLargePhosphorFill = sign.PrimaryPhosphor != PhosphorColorId.None
			|| sign.IsStationSign
			|| (sign.FrontFace.Enabled && sign.FrontFace.HasLineBadge)
			|| (sign.IsFlagSign && sign.BackFace.Enabled && sign.BackFace.HasLineBadge);
		float maxIntensity = hasLargePhosphorFill ? 0.28f : 0.44f;
		return PhosphorPhysics.ComputeEmissionIntensity(sign.PhosphorCharge, maxIntensity);
	}

	private void BindLiveMaterials(SignController sign, bool normalizeNew) {
		sign.EnsureFrontSurfaceResolved();

		SignFaceRenderer.BindFaceMaterial(
			sign.FrontFaceRenderer,
			sign.FrontMaterialIndex,
			ref _frontMaterial,
			ref _boundFrontPictureSource,
			_frontTexture,
			normalizeNew: normalizeNew && !sign.IsModularLabel
		);
		SignSurfaceResolver.SyncOwnerSignMaterial(sign.Owner, _frontMaterial);

		if (sign.IsFlagSign) {
			SignFaceRenderer.BindFaceMaterial(
				sign.BackFaceRenderer,
				sign.BackMaterialIndex,
				ref _backMaterial,
				ref _boundBackPictureSource,
				_backTexture,
				normalizeNew: normalizeNew
			);
		}
	}

	private void EnsureEmissionTextures(SignController sign, bool isGlow) {
		if (isGlow) {
			(int w, int h) = SignSurfaceResolver.GetCanvasSize(sign);
			if (_frontTexture != null && _frontEmissionTexture == null) _frontEmissionTexture = CreateSignTexture(w, h);
			if (sign.IsFlagSign && _backTexture != null && _backEmissionTexture == null) _backEmissionTexture = CreateSignTexture(w, h);
			return;
		}
		DestroyAndClear(ref _frontEmissionTexture);
		DestroyAndClear(ref _backEmissionTexture);
	}

	private void FinalizeFrameVisuals(SignController sign, Color bg) {
		if (sign.UsesCustomAtlas) {
			SignFaceRenderer.ApplyCasingMaterial(sign);
			sign.SyncLastLedState();
		}
		sign.SyncLastBacklitLit();
		UpdateEmission(sign, bg);
	}

	private bool BindPictureMaterial(SignController sign, Material mat, Texture2D tex) {
		if (mat == null) return false;
		if (mat == _backMaterial) {
			return SignFaceRenderer.BindPictureMaterial(mat, tex, sign.RotateFaceTexture90CW, sign.IsWide, ref _backTexture, ref _boundBackPictureSource);
		}
		return SignFaceRenderer.BindPictureMaterial(mat, tex, sign.RotateFaceTexture90CW, sign.IsWide, ref _frontTexture, ref _boundFrontPictureSource);
	}

	private static Texture2D ResolveEmissionMap(SignController sign, Material mat, Texture2D emissionTex, Texture2D baseTex) {
		if (sign.IsPictureSign) return mat != null ? mat.mainTexture as Texture2D : null;
		return sign.IsPhotoluminescent && emissionTex != null ? emissionTex : baseTex;
	}

	private static void UpdateBacklightGlow(Light glow, Color bgColor, bool anyFaceLit) {
		if (glow == null) return;
		glow.enabled = anyFaceLit;
		if (anyFaceLit) {
			glow.color = Color.Lerp(bgColor, Color.white, 0.35f);
		}
	}

	private static Texture2D CreateSignTexture(int width, int height) => new(width, height, TextureFormat.RGBA32, mipChain: true) {
		wrapMode = TextureWrapMode.Clamp,
		filterMode = FilterMode.Trilinear,
		anisoLevel = 4
	};

	private static void DestroyAndClear<T>(ref T asset) where T : Object {
		if (asset != null) {
			Object.Destroy(asset);
			asset = null;
		}
	}
}
