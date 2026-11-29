// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Manages natural aspect-ratio sizing, collider bounds, and transparent-cutout backing masks
/// for flush-mounted Picture Decals.
/// </summary>
internal static class DecalVisuals {
	public const float BaseDecalSize = 1.0f;
	public const float MinDecalScale = 0.25f;
	public const float MaxDecalScale = 4.0f;

	/// <summary>
	/// Clamps a raw serialized or network decal scale to a safe positive range (defaulting to 1.0).
	/// </summary>
	public static float ClampScale(float raw) =>
		(!float.IsNaN(raw) && !float.IsInfinity(raw) && raw > 0f)
			? Mathf.Clamp(raw, MinDecalScale, MaxDecalScale)
			: 1f;

	/// <summary>
	/// Scales the decal quad and selection collider to match the texture's natural aspect ratio and DecalScale.
	/// </summary>
	public static void UpdateDimensions(PictureFrameController controller, PictureFrame frame, Texture tex) {
		float aspect = (tex != null && tex.width > 0 && tex.height > 0)
			? (float)tex.width / tex.height
			: 1f;
		float scale = Mathf.Clamp(controller.DecalScale > 0f ? controller.DecalScale : 1f, MinDecalScale, MaxDecalScale);
		float maxDim = BaseDecalSize * scale;
		float width = aspect >= 1f ? maxDim : maxDim * aspect;
		float height = aspect >= 1f ? maxDim / aspect : maxDim;

		Transform quad = controller.DecalRenderer != null
			? controller.DecalRenderer.transform
			: controller.transform.Find("FlushDecalQuad");
		if (quad != null) {
			quad.localScale = new Vector3(width, height, 1f);
		}

		BoxCollider col = controller.GetComponent<BoxCollider>() ?? controller.GetComponentInChildren<BoxCollider>(true);
		if (col != null) {
			col.size = new Vector3(width, height, 0.02f);
			if (frame != null) {
				frame.Bounds = new Bounds(col.center, col.size);
			}
		}
	}

	/// <summary>
	/// Updates the decal's opaque rear backing quad: opaque images use untextured white, while
	/// PNGs with transparent pixels receive a 1:1 white silhouette alpha mask.
	/// </summary>
	public static void UpdateBacking(
		PictureFrameController controller,
		Texture tex,
		ref Texture2D ownedBackMask,
		ref Material ownedBackMaterial
	) {
		if (GameManager.IsBatchMode) return;

		MeshRenderer backMr = controller.DecalBackRenderer;
		if (backMr == null || !backMr.transform.IsChildOf(controller.transform)) {
			Transform quad = controller.DecalRenderer != null
				? controller.DecalRenderer.transform
				: controller.transform.Find("FlushDecalQuad");
			Transform back = quad != null ? quad.Find("FlushDecalBack") : null;
			if (back != null) {
				backMr = back.GetComponent<MeshRenderer>();
				controller.DecalBackRenderer = backMr;
			}
		}
		if (backMr == null) return;

		if (ownedBackMask != null) {
			Object.Destroy(ownedBackMask);
			ownedBackMask = null;
		}

		Material backMat = backMr.material;
		if (ownedBackMaterial != null && ownedBackMaterial != backMat) {
			Object.Destroy(ownedBackMaterial);
		}
		ownedBackMaterial = backMat;
		if (backMat == null) return;

		if (tex == null || tex.width <= 0 || tex.height <= 0) {
			backMat.mainTexture = null;
			backMat.mainTextureScale = Vector2.one;
			backMat.mainTextureOffset = Vector2.zero;
			return;
		}

		const int maxSampleDim = 256;
		int w = tex.width;
		int h = tex.height;
		if (w > maxSampleDim || h > maxSampleDim) {
			if (w >= h) {
				h = Mathf.Max(1, Mathf.RoundToInt((float)h * maxSampleDim / w));
				w = maxSampleDim;
			} else {
				w = Mathf.Max(1, Mathf.RoundToInt((float)w * maxSampleDim / h));
				h = maxSampleDim;
			}
		}

		Texture2D sample = TextureUtility.BlitToReadable(tex, w, h, mipChain: false);
		if (sample == null) return;
		Color32[] pixels;
		try {
			pixels = sample.GetPixels32();
		} finally {
			Object.Destroy(sample);
		}

		bool hasTransparency = false;
		for (int i = 0; i < pixels.Length; i++) {
			if (pixels[i].a < 90) {
				hasTransparency = true;
				break;
			}
		}

		if (!hasTransparency) {
			backMat.mainTexture = null;
			backMat.mainTextureScale = Vector2.one;
			backMat.mainTextureOffset = Vector2.zero;
			return;
		}

		for (int i = 0; i < pixels.Length; i++) {
			pixels[i] = new Color32(255, 255, 255, pixels[i].a);
		}

		ownedBackMask = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false) {
			name = "SignageDecalBackMask",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		ownedBackMask.SetPixels32(pixels);
		ownedBackMask.Apply(updateMipmaps: false, makeNoLongerReadable: true);

		backMat.mainTexture = ownedBackMask;
		// Mirror U to align the rear-facing quad 1:1 with the front face
		backMat.mainTextureScale = new Vector2(-1f, 1f);
		backMat.mainTextureOffset = new Vector2(1f, 0f);
	}
}
