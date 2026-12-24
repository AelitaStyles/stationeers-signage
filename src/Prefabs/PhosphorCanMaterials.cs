// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects.Items;
using Signage.Paint;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Generates recoloured albedo/emission textures and applies phosphor materials to cloned spray cans.
/// </summary>
internal static class PhosphorCanMaterials {
	/// <summary>
	/// Holds shared source spray can texture and material data reused across all phosphor can variants.
	/// </summary>
	internal sealed class SourceContext {
		public Shader Standard { get; set; }
		public Material OrigPaint { get; set; }
		public string OrigPaintName { get; set; }
		public Texture SourceMainTex { get; set; }
		public Texture2D ReadableTex { get; set; }
		public Color32[] SrcPixels { get; set; }
		public int TexWidth { get; set; }
		public int TexHeight { get; set; }

		/// <summary>Releases the temporary readable texture copy.</summary>
		public void Release() {
			if (ReadableTex != null) {
				Object.DestroyImmediate(ReadableTex);
			}
		}
	}

	/// <summary>Captures the shared source texture and paint material from the vanilla spray can.</summary>
	public static SourceContext CaptureSource(SprayCan sourceCan) {
		if (GameManager.IsBatchMode) return new SourceContext();
		Material origPaint = sourceCan.PaintMaterial;
		Texture mainTex = FindFirstMainTexture(sourceCan);
		Texture2D readable = mainTex != null ? PrefabTextureHelper.CopyToReadable(mainTex) : null;

		return new SourceContext {
			Standard = Shader.Find("Standard"),
			OrigPaint = origPaint,
			OrigPaintName = origPaint != null ? origPaint.name : null,
			SourceMainTex = mainTex,
			ReadableTex = readable,
			SrcPixels = readable != null ? readable.GetPixels32() : null,
			TexWidth = readable != null ? readable.width : 0,
			TexHeight = readable != null ? readable.height : 0
		};
	}

	/// <summary>Applies phosphor paint and recoloured can body/strip materials to a cloned spray can.</summary>
	public static void ApplyToCan(SprayCan can, SourceContext ctx, PhosphorSpec spec) {
		if (GameManager.IsBatchMode) return;
		Material paintMat = CreatePaintMaterial(ctx, spec);
		if (paintMat != null) {
			can.PaintMaterial = paintMat;
		}

		Texture2D canAlbedo = null;
		Texture2D canEmission = null;
		if (ctx.SrcPixels != null) {
			BuildRecoloredTextures(ctx.SrcPixels, ctx.TexWidth, ctx.TexHeight, spec, out canAlbedo, out canEmission);
		}

		foreach (MeshRenderer mr in can.gameObject.GetComponentsInChildren<MeshRenderer>(true)) {
			ReplaceRendererMaterials(mr, ctx, spec, canAlbedo, canEmission);
		}
	}

	private static Material CreatePaintMaterial(SourceContext ctx, PhosphorSpec spec) {
		Material paintMat = null;
		if (ctx.OrigPaint != null) {
			paintMat = new Material(ctx.OrigPaint);
		} else if (ctx.Standard != null) {
			paintMat = new Material(ctx.Standard);
		}

		if (paintMat != null) {
			paintMat.name = $"SignagePhosphorPaint_{spec.Id}";
			paintMat.color = spec.DaylightColor;
			paintMat.hideFlags = HideFlags.HideAndDontSave;
			PrefabRegistry.TrackGeneratedAsset(paintMat);
		}
		return paintMat;
	}

	private static void ReplaceRendererMaterials(
		MeshRenderer mr,
		SourceContext ctx,
		PhosphorSpec spec,
		Texture2D canAlbedo,
		Texture2D canEmission
	) {
		if (mr == null || mr.sharedMaterials == null) return;
		Material[] mats = mr.sharedMaterials;
		bool changed = false;

		for (int i = 0; i < mats.Length; i++) {
			Material replacement = TryBuildReplacement(mats[i], ctx, spec, canAlbedo, canEmission);
			if (replacement != null) {
				mats[i] = replacement;
				changed = true;
			}
		}

		if (changed) {
			mr.sharedMaterials = mats;
		}
	}

	private static Material TryBuildReplacement(
		Material current,
		SourceContext ctx,
		PhosphorSpec spec,
		Texture2D canAlbedo,
		Texture2D canEmission
	) {
		if (current == null) return null;

		if (canAlbedo != null && current.mainTexture == ctx.SourceMainTex) {
			Material m = CloneWithStandardShader(current, ctx.Standard, $"SignagePhosphorCanMat_{spec.Id}");
			m.color = Color.white;
			m.mainTexture = canAlbedo;
			PrefabTextureHelper.SetEmission(m, Color.white * 0.24f, canEmission);
			return m;
		}

		if (IsOriginalPaintMaterial(current, ctx)) {
			Material m = CloneWithStandardShader(current, ctx.Standard, $"SignagePhosphorStripMat_{spec.Id}");
			m.color = spec.DaylightColor;
			PrefabTextureHelper.SetEmission(m, spec.GlowColor * 0.24f, emissionMap: null);
			return m;
		}

		return null;
	}

	private static bool IsOriginalPaintMaterial(Material mat, SourceContext ctx) {
		if (ctx.OrigPaint == null) return false;
		return mat == ctx.OrigPaint
			|| (!string.IsNullOrEmpty(ctx.OrigPaintName) && mat.name == ctx.OrigPaintName);
	}

	private static Material CloneWithStandardShader(Material source, Shader standard, string name) {
		Material m = PrefabRegistry.TrackGeneratedAsset(new Material(source) { name = name, hideFlags = HideFlags.HideAndDontSave });
		if (standard != null && (m.shader == null || m.shader.name == "Standard")) {
			m.shader = standard;
		}
		return m;
	}

	private static Texture FindFirstMainTexture(SprayCan sourceCan) {
		foreach (MeshRenderer mr in sourceCan.GetComponentsInChildren<MeshRenderer>(true)) {
			if (mr == null || mr.sharedMaterials == null) continue;
			foreach (Material m in mr.sharedMaterials) {
				if (m != null && m.mainTexture != null) {
					return m.mainTexture;
				}
			}
		}
		return null;
	}

	private static void BuildRecoloredTextures(
		Color32[] srcPixels,
		int width,
		int height,
		PhosphorSpec spec,
		out Texture2D albedoTex,
		out Texture2D emissionTex
	) {
		int len = srcPixels.Length;
		Color32[] albedo = new Color32[len];
		Color32[] emission = new Color32[len];
		Color32 black = new(0, 0, 0, 255);
		Color daylight = spec.DaylightColor;
		Color glow = spec.GlowColor;

		for (int i = 0; i < len; i++) {
			RecolorPixel(srcPixels[i], daylight, glow, black, out albedo[i], out emission[i]);
		}

		albedoTex = CreateTexture($"SignagePhosphorCanAlbedo_{spec.Id}", width, height, albedo);
		emissionTex = CreateTexture($"SignagePhosphorCanEmission_{spec.Id}", width, height, emission);
	}

	private static void RecolorPixel(
		Color32 p,
		Color daylight,
		Color glow,
		Color32 black,
		out Color32 albedo,
		out Color32 emission
	) {
		float r = p.r / 255f;
		float maxGB = Mathf.Max(p.g, p.b) / 255f;
		if (r > 0.25f && (r - maxGB) > 0.14f) {
			float shade = Mathf.Clamp(r / 0.80f, 0.55f, 1.05f);
			albedo = new Color(
				Mathf.Clamp01(daylight.r * shade),
				Mathf.Clamp01(daylight.g * shade),
				Mathf.Clamp01(daylight.b * shade),
				1f
			);
			emission = new Color(glow.r, glow.g, glow.b, 1f);
		} else {
			albedo = p;
			emission = black;
		}
	}

	private static Texture2D CreateTexture(string name, int width, int height, Color32[] pixels) {
		Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true) {
			name = name,
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return PrefabRegistry.TrackGeneratedAsset(tex);
	}
}
