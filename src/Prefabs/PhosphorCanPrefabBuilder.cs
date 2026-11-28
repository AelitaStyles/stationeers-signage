using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Reagents;
using Signage.Paint;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Clones and registers the 6 Photoluminescent Spray Can prefabs, recolouring only the coloured
/// side strips of ItemSprayCanRed while preserving the matte black body and white nozzle.
/// </summary>
internal static class PhosphorCanPrefabBuilder {
	public static void BuildAll() {
		SprayCan sourceCan = FindSourceSprayCan();
		if (sourceCan == null) {
			SignagePlugin.Log?.LogWarning("Could not find vanilla SprayCan prefab; skipping phosphor spray cans.");
			return;
		}

		Shader standard = Shader.Find("Standard");
		Material origPaint = sourceCan.PaintMaterial;
		string origPaintName = origPaint != null ? origPaint.name : null;

		Texture sourceCanMainTex = FindFirstMainTexture(sourceCan);
		Texture2D readableTex = sourceCanMainTex != null ? TextureUtility.CopyToReadable(sourceCanMainTex) : null;
		Color32[] srcPixels = readableTex != null ? readableTex.GetPixels32() : null;
		int texW = readableTex != null ? readableTex.width : 0;
		int texH = readableTex != null ? readableTex.height : 0;

		try {
			foreach (PhosphorSpec spec in PhosphorPalette.All) {
				BuildSingleCan(sourceCan, standard, origPaint, origPaintName, sourceCanMainTex, srcPixels, texW, texH, spec);
			}
		} finally {
			if (readableTex != null) {
				Object.DestroyImmediate(readableTex);
			}
		}
	}

	private static SprayCan FindSourceSprayCan() {
		SprayCan can = Prefab.Find<SprayCan>("ItemSprayCanRed")
			?? Prefab.Find<SprayCan>("ItemSprayCanOrange")
			?? Prefab.Find<SprayCan>("ItemSprayCanYellow")
			?? Prefab.Find<SprayCan>("ItemSprayCanBlue");
		if (can != null) return can;

		foreach (Thing t in Prefab.AllPrefabs) {
			if (t is SprayCan sc) return sc;
		}
		return null;
	}

	private static Texture FindFirstMainTexture(SprayCan sourceCan) {
		foreach (MeshRenderer mr in sourceCan.GetComponentsInChildren<MeshRenderer>(true)) {
			if (mr?.sharedMaterials == null) continue;
			foreach (Material m in mr.sharedMaterials) {
				if (m != null && m.mainTexture != null) {
					return m.mainTexture;
				}
			}
		}
		return null;
	}

	private static void BuildSingleCan(
		SprayCan sourceCan,
		Shader standard,
		Material origPaint,
		string origPaintName,
		Texture sourceCanMainTex,
		Color32[] srcPixels,
		int texW,
		int texH,
		PhosphorSpec spec
	) {
		GameObject go = Object.Instantiate(sourceCan.gameObject, Prefab.PrefabsGameObject.transform);
		go.name = spec.PrefabName;

		SprayCan can = go.GetComponent<SprayCan>();
		can.PrefabName = spec.PrefabName;
		can.PrefabHash = Animator.StringToHash(spec.PrefabName);
		can.CustomName = spec.DisplayName;

		PhosphorSprayCan phosphor = go.GetComponent<PhosphorSprayCan>() ?? go.AddComponent<PhosphorSprayCan>();
		phosphor.PhosphorId = spec.Id;

		Material paintMat = origPaint != null
			? new Material(origPaint)
			: (standard != null ? new Material(standard) : null);
		if (paintMat != null) {
			paintMat.name = $"SignagePhosphorPaint_{spec.Id}";
			paintMat.color = spec.DaylightColor;
			can.PaintMaterial = paintMat;
		}

		Texture2D canAlbedo = null;
		Texture2D canEmission = null;
		if (srcPixels != null) {
			BuildRecoloredTextures(srcPixels, texW, texH, spec, out canAlbedo, out canEmission);
		}

		foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true)) {
			if (mr?.sharedMaterials == null) continue;
			Material[] mats = mr.sharedMaterials;
			bool changed = false;

			for (int i = 0; i < mats.Length; i++) {
				if (mats[i] == null) continue;

				if (canAlbedo != null && mats[i].mainTexture == sourceCanMainTex) {
					Material m = new Material(mats[i]);
					if (standard != null && (m.shader == null || m.shader.name == "Standard")) m.shader = standard;
					m.name = $"SignagePhosphorCanMat_{spec.Id}";
					m.color = Color.white;
					m.mainTexture = canAlbedo;
					m.EnableKeyword("_EMISSION");
					m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
					if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", canEmission);
					if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.white * 0.24f);
					mats[i] = m;
					changed = true;
				} else if (origPaint != null && (mats[i] == origPaint || (!string.IsNullOrEmpty(origPaintName) && mats[i].name == origPaintName))) {
					Material m = new Material(mats[i]);
					if (standard != null && (m.shader == null || m.shader.name == "Standard")) m.shader = standard;
					m.name = $"SignagePhosphorStripMat_{spec.Id}";
					m.color = spec.DaylightColor;
					m.EnableKeyword("_EMISSION");
					m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
					if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", null);
					if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", spec.GlowColor * 0.24f);
					mats[i] = m;
					changed = true;
				}
			}

			if (changed) {
				mr.sharedMaterials = mats;
			}
		}

		PrefabThumbnailRenderer.AssignRenderedThumbnail(
			can,
			new Vector3(-0.36f, 0.52f, 0.78f),
			cameraRollDeg: -42f,
			padRatio: 0.03f
		);
		PrefabUtils.RegisterCraftableDynamicThing(can, MachineTier.TierOne);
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
			Color32 p = srcPixels[i];
			float r = p.r / 255f;
			float maxGB = Mathf.Max(p.g, p.b) / 255f;
			if (r > 0.25f && (r - maxGB) > 0.14f) {
				float shade = Mathf.Clamp(r / 0.80f, 0.55f, 1.05f);
				albedo[i] = new Color(
					Mathf.Clamp01(daylight.r * shade),
					Mathf.Clamp01(daylight.g * shade),
					Mathf.Clamp01(daylight.b * shade),
					1f
				);
				emission[i] = new Color(glow.r, glow.g, glow.b, 1f);
			} else {
				albedo[i] = p;
				emission[i] = black;
			}
		}

		albedoTex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignagePhosphorCanAlbedo_{spec.Id}",
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4
		};
		albedoTex.SetPixels32(albedo);
		albedoTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

		emissionTex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true) {
			name = $"SignagePhosphorCanEmission_{spec.Id}",
			filterMode = FilterMode.Trilinear,
			anisoLevel = 4
		};
		emissionTex.SetPixels32(emission);
		emissionTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
	}
}
