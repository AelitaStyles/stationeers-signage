// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Pipes;
using Signage.Paint;
using Signage.Prefabs;
using Stationeers.PrefabKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Signs;

/// <summary>
/// Stateless rendering, material binding, picture resolution, and casing/power helpers for <see cref="SignController"/>.
/// </summary>
internal static class SignFaceRenderer {
	/// <summary>Updates the server-side Powered interactable on a backlit sign when its state changes.</summary>
	internal static void SyncPoweredInteractable(Device owner, bool powered) {
		if ((NetworkManager.IsServer || !NetworkManager.IsClient)
			&& owner.InteractPowered != null
			&& owner.Powered != powered) {
			OnServer.Interact(owner.InteractPowered, powered ? 1 : 0, true);
		}
	}

	/// <summary>Applies the shared casing atlas material matching <paramref name="sign"/>'s colour and LED state.</summary>
	internal static void ApplyCasingMaterial(SignController sign) =>
		SignCasingAtlas.ApplyCasingMaterial(sign);

	/// <summary>Ensures an instanced material is bound to the renderer slot and assigns <paramref name="faceTexture"/>.</summary>
	internal static void BindFaceMaterial(
		MeshRenderer renderer,
		int materialIndex,
		ref Material liveMaterial,
		ref Texture2D boundPictureSource,
		Texture2D faceTexture,
		bool normalizeNew
	) {
		Material next = TryGetMaterialSlot(renderer, materialIndex);
		if (next == null) return;

		bool replaced = liveMaterial != next;
		if (replaced) {
			if (liveMaterial != null) Object.Destroy(liveMaterial);
			boundPictureSource = null;
			liveMaterial = next;
			if (normalizeNew) SignModelLoader.NormalizeLabelMaterial(liveMaterial);
		}
		if (faceTexture != null) {
			liveMaterial.mainTexture = faceTexture;
		}
	}

	private static Material TryGetMaterialSlot(MeshRenderer renderer, int materialIndex) {
		if (renderer == null || materialIndex < 0) return null;
		Material[] mats = renderer.materials;
		return mats != null && materialIndex < mats.Length ? mats[materialIndex] : null;
	}

	/// <summary>Rasterises text masks and composites a standard text, icon, station, or strip face onto <paramref name="target"/>.</summary>
	internal static void RenderStandardFace(
		SignController sign,
		Texture2D target,
		Texture2D emissionTarget,
		SignFaceMetallicOptions metallicOptions,
		SignFaceState face,
		Color bg,
		Color? fgOverride,
		bool isGlow,
		bool isBackFace,
		Action scheduleDeferredRefresh
	) {
		if (target == null) return;

		bool isModular = sign.IsModularLabel;
		ComputeCornerRounding(sign, isModular, isBackFace, out bool roundLeft, out bool roundRight);
		SignFaceLayout layout = SignLayoutCalculator.Compute(target.width, target.height, sign.LayoutMode, face, roundLeft, roundRight);

		Texture2D textMask = null;
		Texture2D badgeMask = null;
		Texture2D stationCircleMask = null;
		try {
			if (layout.HasText) {
				textMask = RenderMaskOrDefer(face.Text, layout.TextRect, layout.TextAlignment, scheduleDeferredRefresh);
			}
			if (layout.HasBadgeText) {
				string badgeText = sign.IsStationSign ? layout.StationLineLabel : face.BadgeCode;
				badgeMask = RenderMaskOrDefer(badgeText, layout.BadgeTextRect, layout.BadgeTextAlignment, scheduleDeferredRefresh);
			}
			if (layout.HasStationCircleCode) {
				stationCircleMask = RenderMaskOrDefer(layout.StationCircleCode, layout.StationCircleCodeRect, TextAlignmentOptions.Center, scheduleDeferredRefresh);
			}

			ResolveFacePhosphors(sign, isBackFace, out PhosphorColorId p1, out PhosphorColorId p2);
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
				primaryPhosphor: p1,
				secondaryPhosphor: p2,
				rotate90CW: sign.RotateFaceTexture90CW,
				transparentBackground: UsesTransparentBackground(sign, isModular, p1),
				metallic: metallicOptions
			);
		} finally {
			if (textMask != null) Object.Destroy(textMask);
			if (badgeMask != null) Object.Destroy(badgeMask);
			if (stationCircleMask != null) Object.Destroy(stationCircleMask);
		}
	}

	internal static bool UsesTransparentBackground(SignController sign, bool isModular, PhosphorColorId primaryPhosphor) =>
		sign.IsDecal || (isModular && primaryPhosphor == PhosphorColorId.None);

	internal static void ResolveFacePhosphors(SignController sign, bool isBackFace, out PhosphorColorId p1, out PhosphorColorId p2) {
		if (sign.IsDecal) {
			p1 = Paint.PhosphorColorId.None;
			p2 = sign.PrimaryPhosphor;
			return;
		}
		if (isBackFace && sign.IsFlagSign) {
			p1 = sign.ResolveBackPrimaryPhosphor();
			p2 = sign.ResolveBackSecondaryPhosphor();
			return;
		}
		p1 = sign.PrimaryPhosphor;
		p2 = sign.SecondaryPhosphor;
	}

	private static void ComputeCornerRounding(SignController sign, bool isModular, bool isBackFace, out bool roundLeft, out bool roundRight) {
		if (sign.IsFlagSign) {
			bool mountOnLeft = isBackFace ? sign.FlagBackMountOnLeft : sign.FlagFrontMountOnLeft;
			roundLeft = !mountOnLeft;
			roundRight = mountOnLeft;
			return;
		}
		roundLeft = !isModular;
		roundRight = !isModular;
	}

	private static Texture2D RenderMaskOrDefer(string text, RectInt rect, TextAlignmentOptions alignment, Action scheduleDeferredRefresh) {
		Texture2D mask = SignTextRenderer.RenderTextMask(text, rect.width, rect.height, alignment);
		if (mask == null && !string.IsNullOrWhiteSpace(text)) {
			scheduleDeferredRefresh();
		}
		return mask;
	}

	/// <summary>Binds a picture texture onto <paramref name="mat"/> with cover-crop tiling or 90-degree CW rotation.</summary>
	internal static bool BindPictureMaterial(
		Material mat,
		Texture2D tex,
		bool rotate90Cw,
		float targetAspect,
		ref Texture2D ownedRotatedTex,
		ref Texture2D boundSource
	) {
		if (mat == null || (tex != null && boundSource == tex && mat.mainTexture != null)) {
			return false;
		}

		if (TryBindRotatedPicture(mat, tex, rotate90Cw, ref ownedRotatedTex, ref boundSource)) {
			return true;
		}

		boundSource = tex;
		mat.mainTexture = tex;
		PrefabTextureHelper.ApplyCoverTiling(mat, tex, targetAspect > 0.05f ? targetAspect : 1f);
		return true;
	}

	private static bool TryBindRotatedPicture(
		Material mat,
		Texture2D tex,
		bool rotate90Cw,
		ref Texture2D ownedRotatedTex,
		ref Texture2D boundSource
	) {
		if (!rotate90Cw || tex == null || tex.width <= 0 || tex.height <= 0) return false;
		Texture2D rotated = SignRotatedCoverTexture.Create(tex, size: 512);
		if (rotated == null) return false;

		if (ownedRotatedTex != null) Object.Destroy(ownedRotatedTex);
		ownedRotatedTex = rotated;
		boundSource = tex;
		mat.mainTexture = rotated;
		mat.mainTextureScale = Vector2.one;
		mat.mainTextureOffset = Vector2.zero;
		return true;
	}

	/// <summary>Applies or clears emissive illumination on a sign face material.</summary>
	internal static void ApplyFaceEmission(Material mat, Texture2D faceTex, bool enabled, float intensity, bool isPhotoluminescent) {
		if (mat == null) return;
		if (enabled && intensity > 0.001f && faceTex != null) {
			PrefabTextureHelper.SetEmission(mat, Color.white * intensity, faceTex, emissiveIsBlack: isPhotoluminescent);
		} else {
			MetallicPaintHelper.ClearEmission(mat);
		}
	}
}

/// <summary>
/// Builds square-cropped, 90-degree clockwise-rotated textures for 1x1 flag meshes whose UVs are rotated 90 degrees CCW.
/// </summary>
internal static class SignRotatedCoverTexture {
	/// <summary>Centre-crops <paramref name="source"/> to a square and rotates it 90 degrees clockwise.</summary>
	internal static Texture2D Create(Texture2D source, int size = 512) {
		Texture2D readable = PrefabTextureHelper.CopyToReadable(source);
		if (readable == null) return null;
		try {
			int srcW = readable.width;
			int srcH = readable.height;
			Color32[] srcPx = readable.GetPixels32();
			Color32[] square = new Color32[size * size];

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

			Color32[] rotated = PixelDrawing.RotateSquare90CW(square, size);
			Texture2D dst = new(size, size, TextureFormat.RGBA32, mipChain: true) {
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Trilinear,
				anisoLevel = 4,
				hideFlags = HideFlags.HideAndDontSave
			};
			dst.SetPixels32(rotated);
			dst.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			return dst;
		} finally {
			Object.Destroy(readable);
		}
	}
}
