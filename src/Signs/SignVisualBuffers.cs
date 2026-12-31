// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Paint;
using Signage.Pictures;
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
	private Texture2D _frontMetallicTexture;
	private Texture2D _backMetallicTexture;
	private Texture2D _boundFrontPictureSource;
	private Texture2D _boundBackPictureSource;
	private Material _frontMaterial;
	private Material _backMaterial;
	private bool _frontMetallicApplied;
	private bool _backMetallicApplied;

	/// <summary>Initialises face materials and backing textures when the sign wakes on a client.</summary>
	public void InitializeClientVisuals(SignController sign) {
		BindLiveMaterials(sign, normalizeNew: true);
		if (sign.IsPictureSign || sign.IsBanner) {
			PictureStreamManager.RegisterSign(sign);
		}
		if (sign.IsPictureSign) {
			return;
		}

		(int w, int h) = SignSurfaceResolver.GetCanvasSize(sign);

		DestroyAndClear(ref _frontTexture);
		DestroyAndClear(ref _backTexture);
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
		DestroyAndClear(ref _frontMetallicTexture);
		DestroyAndClear(ref _backMetallicTexture);
		DestroyAndClear(ref _frontMaterial);
		DestroyAndClear(ref _backMaterial);
		_frontMetallicApplied = false;
		_backMetallicApplied = false;
	}

	/// <summary>Renders standard text/icon/station/strip faces onto the sign's backing textures.</summary>
	public void RenderStandardFaces(SignController sign, Action scheduleDeferredRefresh) {
		EnsureStandardFaceTextures(sign);
		BindLiveMaterials(sign, normalizeNew: false);
		ResetPictureTilingIfNeeded(_frontMaterial, _frontTexture, ref _boundFrontPictureSource);
		Color frontBg = sign.IsDecal ? Color.clear : SignRuntime.ResolveBackgroundColor(sign, isBackFace: false);
		Color? frontFg = sign.IsDecal ? SignDecalRuntime.ResolveInkColor(sign) : SignRuntime.ResolveForegroundOverrideColor(sign, isBackFace: false);
		bool isGlow = sign.IsPhotoluminescent;

		EnsureEmissionTextures(sign, isGlow);

		SignFaceMetallic.RenderFaceWithMetallic(sign, _frontMaterial, _frontTexture, _frontEmissionTexture, ref _frontMetallicTexture, ref _frontMetallicApplied, sign.FrontFace, frontBg, frontFg, isGlow && sign.HasFrontPhosphor, isBackFace: false, scheduleDeferredRefresh);

		if (sign.IsFlagSign) {
			Color backBg = SignRuntime.ResolveBackgroundColor(sign, isBackFace: true);
			Color? backFg = SignRuntime.ResolveForegroundOverrideColor(sign, isBackFace: true);
			SignFaceMetallic.RenderFaceWithMetallic(sign, _backMaterial, _backTexture, _backEmissionTexture, ref _backMetallicTexture, ref _backMetallicApplied, sign.BackFace, backBg, backFg, isGlow && sign.HasBackPhosphor, isBackFace: true, scheduleDeferredRefresh);
		}

		FinalizeFrameVisuals(sign, frontBg);
	}

	/// <summary>Renders picture faces and requests proximity streaming when custom blobs are assigned.</summary>
	public void RenderPictureFaces(SignController sign) {
		BindLiveMaterials(sign, normalizeNew: true);
		ClearPictureFaceMetallic();
		Color bg = SignRuntime.ResolveBackgroundColor(sign);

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
		if (!sign.HasActivePicture || tex == null || string.IsNullOrEmpty(hash)) return;
		bool changed = false;
		if (sign.FrontPicture.Source == PictureSourceKind.CustomBlob && sign.FrontPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(sign, _frontMaterial, tex);
		}
		if (sign.IsFlagSign && sign.BackPicture.Source == PictureSourceKind.CustomBlob && sign.BackPicture.ImageHash == hash) {
			changed |= BindPictureMaterial(sign, _backMaterial, tex);
		}
		if (changed) {
			UpdateEmission(sign, SignRuntime.ResolveBackgroundColor(sign));
		}
	}

	/// <summary>Binds the loading placeholder to the specified face (or both when <paramref name="backFace"/> is null).</summary>
	public void BindStreamedPlaceholder(SignController sign, bool? backFace) {
		if (!sign.HasActivePicture) return;
		Texture2D placeholder = SignPictureTextureResolver.GetPlaceholderTexture();
		bool changed = false;
		if (backFace != true && sign.FrontPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(sign, _frontMaterial, placeholder);
		}
		if (backFace != false && sign.IsFlagSign && sign.BackPicture.Source == PictureSourceKind.CustomBlob) {
			changed |= BindPictureMaterial(sign, _backMaterial, placeholder);
		}
		if (changed) {
			UpdateEmission(sign, SignRuntime.ResolveBackgroundColor(sign));
		}
	}

	/// <summary>Updates emission on both faces and the optional backlit point light.</summary>
	public void UpdateEmission(SignController sign, Color bgColor) {
		bool lit = sign.IsIlluminated;
		float intensity = ComputeEmissionIntensity(sign);
		bool frontEnabled = sign.HasActivePicture || sign.FrontFace.Enabled;
		bool backEnabled = sign.HasActivePicture || sign.BackFace.Enabled;

		ApplyFaceEmissionSlot(sign, _frontMaterial, _frontEmissionTexture, _frontTexture, IsFaceLit(sign, lit, isBack: false) && frontEnabled, intensity);
		if (sign.IsFlagSign) {
			ApplyFaceEmissionSlot(sign, _backMaterial, _backEmissionTexture, _backTexture, IsFaceLit(sign, lit, isBack: true) && backEnabled, intensity);
		}

		if (sign.IsPhotoluminescent) {
			sign.MarkPhosphorChargeRendered();
		}
		UpdateBacklightGlow(sign.BacklightGlow, bgColor, lit && (frontEnabled || (sign.IsFlagSign && backEnabled)));
	}

	private static bool IsFaceLit(SignController sign, bool lit, bool isBack) {
		if (!lit) return false;
		if (sign.IsBacklit) return true;
		return isBack ? sign.HasBackPhosphor : sign.HasFrontPhosphor;
	}

	private static void ApplyFaceEmissionSlot(SignController sign, Material mat, Texture2D emissionTex, Texture2D baseTex, bool enabled, float intensity) {
		Texture2D map = ResolveEmissionMap(sign, mat, emissionTex, baseTex);
		SignFaceRenderer.ApplyFaceEmission(mat, map, enabled, intensity, isPhotoluminescent: sign.IsPhotoluminescent);
	}

	/// <summary>Updates phosphor emission intensity on live face materials after a charge tick.</summary>
	public void ApplyPhosphorEmission(SignController sign) {
		float intensity = ComputeEmissionIntensity(sign);
		SignFaceRenderer.ApplyFaceEmission(_frontMaterial, (_frontEmissionTexture != null ? _frontEmissionTexture : _frontTexture), sign.FrontFace.Enabled && sign.HasFrontPhosphor, intensity, isPhotoluminescent: true);
		if (sign.IsFlagSign) {
			SignFaceRenderer.ApplyFaceEmission(_backMaterial, (_backEmissionTexture != null ? _backEmissionTexture : _backTexture), sign.BackFace.Enabled && sign.HasBackPhosphor, intensity, isPhotoluminescent: true);
		}
	}

	private static float ComputeEmissionIntensity(SignController sign) {
		if (sign.IsBacklit) return 0.85f;
		if (!sign.IsPhotoluminescent) return 0f;
		float maxIntensity = HasLargePhosphorFill(sign) ? 0.28f : 0.44f;
		return PhosphorPhysics.ComputeEmissionIntensity(sign.PhosphorCharge, maxIntensity);
	}

	private static bool HasLargePhosphorFill(SignController sign) {
		if (sign.IsDecal) return false;
		if (sign.PrimaryPhosphor != PhosphorColorId.None || sign.IsStationSign) return true;
		if (sign.IsFlagSign && sign.ResolveBackPrimaryPhosphor() != PhosphorColorId.None) return true;
		return (sign.FrontFace.Enabled && sign.FrontFace.HasLineBadge)
			|| (sign.IsFlagSign && sign.BackFace.Enabled && sign.BackFace.HasLineBadge);
	}

	private void BindLiveMaterials(SignController sign, bool normalizeNew) {
		sign.EnsureFrontSurfaceResolved();

		SignFaceRenderer.BindFaceMaterial(
			sign.FrontFaceRenderer,
			sign.FrontMaterialIndex,
			ref _frontMaterial,
			ref _boundFrontPictureSource,
			_frontTexture,
			normalizeNew: normalizeNew && !sign.IsModularLabel && !sign.IsDecal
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

	private void EnsureStandardFaceTextures(SignController sign) {
		(int w, int h) = SignSurfaceResolver.GetCanvasSize(sign);
		if (_frontTexture != null && _frontTexture.width == w && _frontTexture.height == h) return;

		DestroyAndClear(ref _frontTexture);
		DestroyAndClear(ref _frontEmissionTexture);
		DestroyAndClear(ref _frontMetallicTexture);
		_frontTexture = CreateSignTexture(w, h);
		if (_frontMaterial != null) _frontMaterial.mainTexture = _frontTexture;
	}

	private void ClearPictureFaceMetallic() {
		SignFaceMetallic.ResetForPicture(_frontMaterial, ref _frontMetallicTexture, ref _frontMetallicApplied);
		SignFaceMetallic.ResetForPicture(_backMaterial, ref _backMetallicTexture, ref _backMetallicApplied);
	}

	private void EnsureEmissionTextures(SignController sign, bool isGlow) {
		if (isGlow) {
			(int w, int h) = SignSurfaceResolver.GetCanvasSize(sign);
			if (_frontTexture != null && (_frontEmissionTexture == null || _frontEmissionTexture.width != w || _frontEmissionTexture.height != h)) {
				DestroyAndClear(ref _frontEmissionTexture);
				_frontEmissionTexture = CreateSignTexture(w, h);
			}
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

	private static void ResetPictureTilingIfNeeded(Material mat, Texture2D standardTex, ref Texture2D boundPictureSource) {
		if (mat == null) return;
		if (boundPictureSource != null || mat.mainTexture != standardTex) {
			boundPictureSource = null;
			mat.mainTexture = standardTex;
			mat.mainTextureScale = Vector2.one;
			mat.mainTextureOffset = Vector2.zero;
		}
	}

	private bool BindPictureMaterial(SignController sign, Material mat, Texture2D tex) {
		if (mat == null) return false;
		float aspect = SignSurfaceResolver.ResolveSurfaceAspect(sign);
		if (mat == _backMaterial) {
			return SignFaceRenderer.BindPictureMaterial(mat, tex, sign.RotateFaceTexture90CW, aspect, ref _backTexture, ref _boundBackPictureSource);
		}
		return SignFaceRenderer.BindPictureMaterial(mat, tex, sign.RotateFaceTexture90CW, aspect, ref _frontTexture, ref _boundFrontPictureSource);
	}

	private static Texture2D ResolveEmissionMap(SignController sign, Material mat, Texture2D emissionTex, Texture2D baseTex) {
		if (sign.HasActivePicture) return mat != null ? mat.mainTexture as Texture2D : null;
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
		anisoLevel = 4,
		hideFlags = HideFlags.HideAndDontSave
	};

	private static void DestroyAndClear<T>(ref T asset) where T : Object {
		if (asset != null) {
			Object.Destroy(asset);
			asset = null;
		}
	}
}
