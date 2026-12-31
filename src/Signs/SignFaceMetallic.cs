// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Signage.Paint;
using Stationeers.PrefabKit;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Signs;

/// <summary>
/// Resolves per-face metallic PBR finish state, manages linear <c>_MetallicGlossMap</c> textures,
/// and applies metallic or matte properties onto live sign face materials.
/// </summary>
internal static class SignFaceMetallic {
	/// <summary>Resolved metallic PBR finish state for a single sign face.</summary>
	internal readonly struct Spec {
		public readonly MetallicFinishMode Mode;
		public readonly bool BackgroundMetallic;
		public readonly bool ForegroundMetallic;
		public readonly bool BadgeMetallic;
		public readonly float BaseSmoothness;

		public Spec(
			MetallicFinishMode mode,
			bool backgroundMetallic,
			bool foregroundMetallic,
			bool badgeMetallic,
			float baseSmoothness
		) {
			Mode = mode;
			BackgroundMetallic = backgroundMetallic;
			ForegroundMetallic = foregroundMetallic;
			BadgeMetallic = badgeMetallic;
			BaseSmoothness = baseSmoothness;
		}
	}

	/// <summary>
	/// Renders a standard sign face along with any required per-pixel metallic-gloss map and applies
	/// the resolved metallic or matte PBR finish onto <paramref name="material"/>.
	/// </summary>
	internal static void RenderFaceWithMetallic(
		SignController sign,
		Material material,
		Texture2D target,
		Texture2D emissionTarget,
		ref Texture2D metallicTarget,
		ref bool metallicApplied,
		SignFaceState face,
		Color bg,
		Color? fgOverride,
		bool isGlow,
		bool isBackFace,
		Action scheduleDeferredRefresh
	) {
		Spec spec = PrepareFace(sign, face, isBackFace, target, ref metallicTarget, out SignFaceMetallicOptions options);
		SignFaceRenderer.RenderStandardFace(sign, target, emissionTarget, options, face, bg, fgOverride, isGlow, isBackFace, scheduleDeferredRefresh);
		ApplyFinish(sign, material, metallicTarget, spec, ref metallicApplied);
	}

	/// <summary>
	/// Resolves metallic state for a sign face, allocates or frees <paramref name="metallicTex"/> as needed,
	/// and returns the <see cref="SignFaceMetallicOptions"/> to pass into <see cref="SignTextureCompositor.RenderFace"/>.
	/// </summary>
	private static Spec PrepareFace(
		SignController sign,
		SignFaceState face,
		bool isBackFace,
		Texture2D referenceTex,
		ref Texture2D metallicTex,
		out SignFaceMetallicOptions options
	) {
		Spec spec = ResolveSpec(sign, face, isBackFace);
		SyncTexture(ref metallicTex, referenceTex, spec.Mode == MetallicFinishMode.Mapped);
		options = metallicTex != null
			? new SignFaceMetallicOptions(
				metallicTex,
				spec.BackgroundMetallic,
				spec.ForegroundMetallic,
				spec.BadgeMetallic,
				spec.BaseSmoothness
			)
			: default;
		return spec;
	}

	private static void ApplyFinish(
		SignController sign,
		Material mat,
		Texture2D metallicTex,
		in Spec spec,
		ref bool metallicApplied
	) {
		if (mat == null) return;
		if (spec.Mode == MetallicFinishMode.Mapped && metallicTex != null) {
			MetallicPaintHelper.ApplyMappedMetallicFinish(mat, metallicTex, spec.BaseSmoothness);
			metallicApplied = true;
			return;
		}
		if (spec.Mode == MetallicFinishMode.UniformMetallic) {
			MetallicPaintHelper.ApplyUniformMetallicFinish(mat);
			metallicApplied = true;
			return;
		}
		if (!sign.IsModularLabel || metallicApplied) {
			MetallicPaintHelper.ApplyMatteFinish(mat, spec.BaseSmoothness);
			metallicApplied = false;
		}
	}

	/// <summary>Clears any active metallic finish when a sign face switches to picture rendering.</summary>
	internal static void ResetForPicture(Material mat, ref Texture2D metallicTex, ref bool metallicApplied) {
		if (metallicTex != null) {
			Object.Destroy(metallicTex);
			metallicTex = null;
		}
		if (metallicApplied) {
			MetallicPaintHelper.ApplyMatteFinish(mat, MetallicPaintMath.SignFaceBaseSmoothness);
			metallicApplied = false;
		}
	}

	private static Spec ResolveSpec(SignController sign, SignFaceState face, bool isBackFace) {
		float baseSmoothness = sign.IsDecal ? MetallicPaintMath.DecalBaseSmoothness : MetallicPaintMath.SignFaceBaseSmoothness;
		SignFaceRenderer.ResolveFacePhosphors(sign, isBackFace, out PhosphorColorId p1, out PhosphorColorId p2);
		bool transparentBg = SignFaceRenderer.UsesTransparentBackground(sign, sign.IsModularLabel, p1);

		bool bgMetallic;
		bool fgMetallic;
		if (sign.IsDecal) {
			bgMetallic = false;
			int inkSwatch = PrefabTextureHelper.GetCustomColorIndex(sign.OwnerStructure);
			fgMetallic = MetallicPaintHelper.IsMetallicSwatch(inkSwatch, p2);
		} else {
			int bgSwatch = SignRuntime.ResolveFacePrimarySwatchIndex(sign, isBackFace);
			int fgSwatch = isBackFace && sign.IsFlagSign && sign.HasIndependentBackPaint
				? sign.BackSecondaryColorIndex
				: sign.SecondaryColorIndex;
			bgMetallic = !transparentBg && MetallicPaintHelper.IsMetallicSwatch(bgSwatch, p1);
			fgMetallic = MetallicPaintHelper.IsMetallicSwatch(fgSwatch, p2);
		}

		bool hasBadgeOrStation = face.Enabled && (face.HasLineBadge || sign.IsStationSign);
		bool badgeMetallic = hasBadgeOrStation
			&& p1 == PhosphorColorId.None
			&& p2 == PhosphorColorId.None
			&& MetallicPaintHelper.IsMetallicSwatch(face.BadgeColorIndex);
		bool hasForeground = face.Enabled
			&& (SignSerialization.HasVisibleFaceContent(face) || face.HasBorder || sign.IsStationSign);

		MetallicFinishMode mode = MetallicPaintMath.ResolveFaceFinishMode(
			transparentBg,
			bgMetallic,
			fgMetallic,
			badgeMetallic,
			hasForeground,
			hasBadgeOrStation
		);
		return new Spec(mode, bgMetallic, fgMetallic, badgeMetallic, baseSmoothness);
	}

	private static void SyncTexture(ref Texture2D metallicTex, Texture2D referenceTex, bool needed) {
		if (!needed || referenceTex == null) {
			if (metallicTex != null) {
				Object.Destroy(metallicTex);
				metallicTex = null;
			}
			return;
		}
		if (metallicTex != null && metallicTex.width == referenceTex.width && metallicTex.height == referenceTex.height) {
			return;
		}
		if (metallicTex != null) Object.Destroy(metallicTex);
		metallicTex = MetallicPaintHelper.CreateLinearMetallicMap(referenceTex.width, referenceTex.height, "SignageFaceMetallicMap");
	}
}
