using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Tape;
using Signage.Utilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Binds the custom 3-material TapeRoll model from signage.assets onto tape kit prefabs,
/// normalises circumference UVs, and updates live roll materials when painted.
/// </summary>
public static class TapeRollModelLoader {

	/// <summary>
	/// Replaces the placeholder kit mesh on tapeKit with the custom TapeRoll model from signage.assets.
	/// </summary>
	public static bool TryApplyModel(MultiConstructor tapeKit, TapeStyle rollStyle) {
		if (tapeKit == null) return false;

		AssetBundle bundle = SignageAssetBundle.Load();
		GameObject prefabAsset = SignageAssetBundle.FindAssetByNames(bundle, "TapeRoll", "ItemTapeRoll", "DuctTapeRoll", "Tape");
		if (prefabAsset == null) return false;

		PrefabUtils.StripMeshComponents(tapeKit.gameObject);

		GameObject modelRoot = Object.Instantiate(prefabAsset, tapeKit.transform, false);
		modelRoot.name = SignageAssetBundle.BundleRootName;
		PrefabUtils.SetLayerRecursively(modelRoot, tapeKit.gameObject.layer);

		Shader playerStandard = Shader.Find("Standard");
		bool isPatterned = rollStyle != TapeStyle.Solid;
		(Texture2D patternTex, _) = isPatterned
			? TapeStrip.GetOrCreatePatternTextures(rollStyle, -1, null, -1, null, PhosphorColorId.None, PhosphorColorId.None)
			: (null, null);

		MeshRenderer[] allRenderers = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
		foreach (MeshRenderer mr in allRenderers) {
			if (mr == null) continue;
			Material[] mats = mr.sharedMaterials;
			if (mats == null || mats.Length == 0) continue;

			int coreSlot = -1;
			int sidesSlot = -1;
			int surfaceSlot = -1;
			Material[] updated = new Material[mats.Length];
			for (int i = 0; i < mats.Length; i++) {
				Material src = mats[i];
				Material m = src != null ? new Material(src) : (playerStandard != null ? new Material(playerStandard) : null);
				if (m != null && playerStandard != null && (m.shader == null || m.shader.name == "Standard")) {
					m.shader = playerStandard;
				}
				if (m != null) {
					ClassifySlot(m.name, mr.gameObject.name, out bool isCore, out bool isSurface);
					if (isCore) {
						if (coreSlot < 0) coreSlot = i;
						if (m.mainTexture == null) m.color = new Color(0.56f, 0.43f, 0.29f, 1f);
						if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
						if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
						ClearEmission(m);
					} else {
						if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
						if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.22f);
						if (isSurface) {
							if (surfaceSlot < 0) surfaceSlot = i;
						} else if (sidesSlot < 0) {
							sidesSlot = i;
						}
						if (isSurface && isPatterned && patternTex != null) {
							m.mainTexture = patternTex;
							m.mainTextureScale = Vector2.one;
							m.mainTextureOffset = Vector2.zero;
							m.color = Color.white;
						} else {
							m.mainTexture = null;
							m.color = TapeStrip.DefaultDaylight;
						}
						ClearEmission(m);
					}
				}
				updated[i] = m;
			}
			mr.sharedMaterials = updated;
			ReplaceWithCylindricalRollMesh(mr, mats.Length, coreSlot, sidesSlot, surfaceSlot);
		}

		PrefabUtils.FitBoundsToModel(tapeKit, modelRoot);
		PrefabUtils.RebuildThingRenderers(tapeKit, allRenderers);
		return true;
	}

	/// <summary>
	/// Updates the live instanced materials on a painted or phosphor-sprayed TapeRoll GameObject.
	/// </summary>
	public static void ApplyRollMaterials(
		GameObject rollRoot,
		bool isPatterned,
		Color sideColor,
		Color sideGlowColor,
		PhosphorColorId p1,
		PhosphorColorId p2,
		Texture2D patternTex,
		Texture2D patternMask,
		HashSet<Material> ownedMaterials = null
	) {
		bool isGlow = p1 != PhosphorColorId.None || p2 != PhosphorColorId.None;
		HashSet<Material> activeNow = ownedMaterials != null ? new HashSet<Material>() : null;

		foreach (MeshRenderer mr in rollRoot.GetComponentsInChildren<MeshRenderer>(true)) {
			if (mr == null) continue;
			Material[] mats = mr.materials;
			if (mats == null || mats.Length == 0) continue;

			for (int i = 0; i < mats.Length; i++) {
				Material m = mats[i];
				if (m == null) continue;
				activeNow?.Add(m);

				ClassifySlot(m.name, mr.gameObject.name, out bool isCore, out bool isSurface);
				if (isCore) continue;

				if (isSurface && isPatterned && patternTex != null) {
					m.mainTexture = patternTex;
					m.color = Color.white;
				} else {
					m.mainTexture = null;
					m.color = sideColor;
				}

				if (isGlow && isSurface && isPatterned && patternMask != null) {
					m.EnableKeyword("_EMISSION");
					m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
					if (m.HasProperty(TextureUtility.EmissionMapId)) m.SetTexture(TextureUtility.EmissionMapId, patternMask);
					if (m.HasProperty(TextureUtility.EmissionColorId)) m.SetColor(TextureUtility.EmissionColorId, Color.white * 0.26f);
				} else if (p1 != PhosphorColorId.None) {
					m.EnableKeyword("_EMISSION");
					m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
					if (m.HasProperty(TextureUtility.EmissionMapId)) m.SetTexture(TextureUtility.EmissionMapId, null);
					if (m.HasProperty(TextureUtility.EmissionColorId)) m.SetColor(TextureUtility.EmissionColorId, sideGlowColor * 0.24f);
				} else {
					ClearEmission(m);
				}
			}
		}

		if (ownedMaterials != null) {
			foreach (Material old in ownedMaterials) {
				if (old != null && !activeNow.Contains(old)) {
					Object.Destroy(old);
				}
			}
			ownedMaterials.Clear();
			ownedMaterials.UnionWith(activeNow);
		}
	}

	private static void ClassifySlot(string matName, string goName, out bool isCore, out bool isSurface) {
		string m = matName ?? string.Empty;
		string g = goName ?? string.Empty;
		isCore = m.IndexOf("cardboard", StringComparison.OrdinalIgnoreCase) >= 0
			|| m.IndexOf("core", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("core", StringComparison.OrdinalIgnoreCase) >= 0;
		bool isSides = m.IndexOf("side", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("side", StringComparison.OrdinalIgnoreCase) >= 0;
		isSurface = m.IndexOf("surface", StringComparison.OrdinalIgnoreCase) >= 0
			|| m.IndexOf("band", StringComparison.OrdinalIgnoreCase) >= 0
			|| g.IndexOf("surface", StringComparison.OrdinalIgnoreCase) >= 0
			|| !isSides;
	}

	private static void ClearEmission(Material m) {
		m.DisableKeyword("_EMISSION");
		if (m.HasProperty(TextureUtility.EmissionColorId)) m.SetColor(TextureUtility.EmissionColorId, Color.black);
		if (m.HasProperty(TextureUtility.EmissionMapId)) m.SetTexture(TextureUtility.EmissionMapId, null);
	}

	private const int RollSegments = 32;
	private const float CoreOuterRadiusRatio = 8.6301f / 14.5743f;
	private const float CoreInnerRadiusRatio = 7.4241f / 14.5743f;

	/// <summary>
	/// Replaces the bundle tape roll mesh (which is non-readable and has distorted UVs) with a clean
	/// cylindrical mesh matching its exact local bounds and material slots, with 1:1 circumference UVs on TapeSurface.
	/// </summary>
	private static void ReplaceWithCylindricalRollMesh(
		MeshRenderer mr,
		int subMeshCount,
		int coreSlot,
		int sidesSlot,
		int surfaceSlot
	) {
		MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
		Mesh srcMesh = mf != null ? mf.sharedMesh : null;
		if (srcMesh == null || subMeshCount <= 0 || surfaceSlot < 0) return;

		Bounds b = srcMesh.bounds;
		int heightAxis = (b.size.y <= b.size.x && b.size.y <= b.size.z) ? 1
			: (b.size.x <= b.size.z ? 0 : 2);
		float halfH = Mathf.Max(0.001f, b.extents[heightAxis]);
		float outerR = heightAxis == 1
			? Mathf.Max(b.extents.x, b.extents.z)
			: (heightAxis == 0 ? Mathf.Max(b.extents.y, b.extents.z) : Mathf.Max(b.extents.x, b.extents.y));
		if (outerR <= 0.001f) return;

		float coreR = outerR * CoreOuterRadiusRatio;
		float innerR = outerR * CoreInnerRadiusRatio;
		float repeats = Mathf.Max(4f, Mathf.Round((2f * Mathf.PI * outerR) / (2f * halfH)));

		List<Vector3> verts = new();
		List<Vector3> normals = new();
		List<Vector2> uvs = new();
		List<int>[] subTris = new List<int>[subMeshCount];
		for (int s = 0; s < subMeshCount; s++) subTris[s] = new List<int>();

		// Outer tape band with seamless cylindrical UVs (U = circumference in tape-width units, V = across tape width)
		AddCylinderBand(verts, normals, uvs, subTris[surfaceSlot], b.center, heightAxis, outerR, halfH, outward: true, uRepeats: repeats);

		int resolvedSides = sidesSlot >= 0 ? sidesSlot : surfaceSlot;
		AddAnnularRing(verts, normals, uvs, subTris[resolvedSides], b.center, heightAxis, coreR, outerR, +halfH, facePositive: true);
		AddAnnularRing(verts, normals, uvs, subTris[resolvedSides], b.center, heightAxis, coreR, outerR, -halfH, facePositive: false);

		if (coreSlot >= 0) {
			AddCylinderBand(verts, normals, uvs, subTris[coreSlot], b.center, heightAxis, innerR, halfH, outward: false, uRepeats: 1f);
			AddAnnularRing(verts, normals, uvs, subTris[coreSlot], b.center, heightAxis, innerR, coreR, +halfH, facePositive: true);
			AddAnnularRing(verts, normals, uvs, subTris[coreSlot], b.center, heightAxis, innerR, coreR, -halfH, facePositive: false);
		}

		Mesh mesh = new Mesh {
			name = srcMesh.name + "_CylindricalUV",
			subMeshCount = subMeshCount
		};
		mesh.SetVertices(verts);
		mesh.SetNormals(normals);
		mesh.SetUVs(0, uvs);
		for (int s = 0; s < subMeshCount; s++) {
			mesh.SetTriangles(subTris[s], s);
		}
		mesh.RecalculateBounds();
		mf.sharedMesh = mesh;
	}

	private static Vector3 RollPoint(Vector3 center, int heightAxis, float x, float h, float z) {
		return heightAxis switch {
			0 => new Vector3(center.x + h, center.y + z, center.z + x),
			2 => new Vector3(center.x + z, center.y + x, center.z + h),
			_ => new Vector3(center.x + x, center.y + h, center.z + z)
		};
	}

	private static Vector3 RollVector(int heightAxis, float x, float h, float z) {
		return heightAxis switch {
			0 => new Vector3(h, z, x),
			2 => new Vector3(z, x, h),
			_ => new Vector3(x, h, z)
		};
	}

	private static void AddCylinderBand(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector3 center,
		int heightAxis,
		float radius,
		float halfH,
		bool outward,
		float uRepeats
	) {
		int baseIndex = verts.Count;
		float nSign = outward ? 1f : -1f;
		for (int i = 0; i <= RollSegments; i++) {
			float t = i / (float)RollSegments;
			float theta = t * Mathf.PI * 2f;
			float cx = Mathf.Cos(theta);
			float cz = Mathf.Sin(theta);
			Vector3 n = RollVector(heightAxis, cx * nSign, 0f, cz * nSign);

			verts.Add(RollPoint(center, heightAxis, cx * radius, -halfH, cz * radius));
			normals.Add(n);
			uvs.Add(new Vector2(t * uRepeats, 0f));

			verts.Add(RollPoint(center, heightAxis, cx * radius, +halfH, cz * radius));
			normals.Add(n);
			uvs.Add(new Vector2(t * uRepeats, 1f));
		}

		for (int i = 0; i < RollSegments; i++) {
			int b0 = baseIndex + i * 2;
			int t0 = b0 + 1;
			int b1 = b0 + 2;
			int t1 = b0 + 3;
			if (outward) {
				tris.Add(b0); tris.Add(t0); tris.Add(t1);
				tris.Add(b0); tris.Add(t1); tris.Add(b1);
			} else {
				tris.Add(b0); tris.Add(t1); tris.Add(t0);
				tris.Add(b0); tris.Add(b1); tris.Add(t1);
			}
		}
	}

	private static void AddAnnularRing(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector3 center,
		int heightAxis,
		float innerR,
		float outerR,
		float h,
		bool facePositive
	) {
		int baseIndex = verts.Count;
		Vector3 n = RollVector(heightAxis, 0f, facePositive ? 1f : -1f, 0f);
		for (int i = 0; i <= RollSegments; i++) {
			float t = i / (float)RollSegments;
			float theta = t * Mathf.PI * 2f;
			float cx = Mathf.Cos(theta);
			float cz = Mathf.Sin(theta);

			verts.Add(RollPoint(center, heightAxis, cx * innerR, h, cz * innerR));
			normals.Add(n);
			uvs.Add(new Vector2(0.5f + cx * 0.25f, 0.5f + cz * 0.25f));

			verts.Add(RollPoint(center, heightAxis, cx * outerR, h, cz * outerR));
			normals.Add(n);
			uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + cz * 0.5f));
		}

		for (int i = 0; i < RollSegments; i++) {
			int in0 = baseIndex + i * 2;
			int out0 = in0 + 1;
			int in1 = in0 + 2;
			int out1 = in0 + 3;
			if (facePositive) {
				tris.Add(in0); tris.Add(in1); tris.Add(out1);
				tris.Add(in0); tris.Add(out1); tris.Add(out0);
			} else {
				tris.Add(in0); tris.Add(out1); tris.Add(in1);
				tris.Add(in0); tris.Add(out0); tris.Add(out1);
			}
		}
	}
}
