// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Signs;
using Signage.Utilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Binds custom Flag and Backlit sign 3D models from signage.assets onto cloned Sign prefabs
/// and normalises sign label face materials onto the player-build Standard shader.
/// </summary>
public static class SignModelLoader {
	private static readonly ConcurrentDictionary<(Mesh Mesh, int Submesh), float> SubmeshAspectCache = new();

	/// <summary>
	/// Clears cached submesh aspect ratios on <see cref="Assets.Scripts.Objects.Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() => SubmeshAspectCache.Clear();

	/// <summary>
	/// Measures the physical UV aspect ratio (|dP/du| / |dP/dv|) of a readable label submesh,
	/// returning <paramref name="defaultAspect"/> if the mesh is unreadable or degenerate.
	/// </summary>
	internal static float MeasureSubmeshUvAspect(
		MeshRenderer renderer,
		int submeshIndex,
		float minAspect,
		float maxAspect,
		float defaultAspect
	) {
		if (renderer == null || submeshIndex < 0) return defaultAspect;
		MeshFilter mf = renderer.GetComponent<MeshFilter>();
		Mesh mesh = mf != null ? mf.sharedMesh : null;
		if (mesh == null || !mesh.isReadable || submeshIndex >= mesh.subMeshCount) return defaultAspect;

		var key = (mesh, submeshIndex);
		if (SubmeshAspectCache.TryGetValue(key, out float cached)) return cached;

		Vector3[] verts = mesh.vertices;
		Vector2[] uvs = mesh.uv;
		int[] tris = mesh.GetTriangles(submeshIndex);
		if (verts == null || uvs == null || uvs.Length != verts.Length || tris == null || tris.Length < 3) {
			SubmeshAspectCache[key] = defaultAspect;
			return defaultAspect;
		}

		double sumDu = 0.0;
		double sumDv = 0.0;
		double totalWeight = 0.0;
		for (int i = 0; i + 2 < tris.Length; i += 3) {
			int i0 = tris[i];
			int i1 = tris[i + 1];
			int i2 = tris[i + 2];
			Vector3 dp1 = verts[i1] - verts[i0];
			Vector3 dp2 = verts[i2] - verts[i0];
			Vector2 duv1 = uvs[i1] - uvs[i0];
			Vector2 duv2 = uvs[i2] - uvs[i0];
			float det = duv1.x * duv2.y - duv2.x * duv1.y;
			float absDet = Mathf.Abs(det);
			if (absDet < 1e-7f) continue;

			float invDet = 1f / det;
			Vector3 dPdu = (dp1 * duv2.y - dp2 * duv1.y) * invDet;
			Vector3 dPdv = (dp2 * duv1.x - dp1 * duv2.x) * invDet;
			sumDu += dPdu.magnitude * absDet;
			sumDv += dPdv.magnitude * absDet;
			totalWeight += absDet;
		}

		float aspect = (totalWeight > 1e-7 && sumDv > 1e-7)
			? Mathf.Clamp((float)(sumDu / sumDv), minAspect, maxAspect)
			: defaultAspect;
		SubmeshAspectCache[key] = aspect;
		return aspect;
	}

	/// <summary>
	/// Replaces the vanilla flat Sign mesh with the matching Flag or Backlit model from signage.assets.
	/// </summary>
	public static bool TryApplyBundleModel(
		Sign sign,
		SignController controller,
		SignLayoutMode layout,
		SignMountMode mount,
		SignLightingMode lighting,
		out Transform powerPortTransform
	) {
		powerPortTransform = null;

		AssetBundle bundle = SignageAssetBundle.Load();
		if (bundle == null) return false;

		bool isWide = layout is SignLayoutMode.Text2x1 or SignLayoutMode.IconArrow2x1 or SignLayoutMode.Picture2x1 or SignLayoutMode.Station2x1;
		bool isFlag = mount == SignMountMode.Flag;
		bool isBacklit = lighting == SignLightingMode.Backlit;

		string[] candidates = (isFlag, isBacklit, isWide) switch {
			(false, true,  false) => new[] { "Backlit1x1", "BacklitSign1x1" },
			(false, true,  true)  => new[] { "Backlit1x2", "Backlit2x1", "BacklitSign1x2", "BacklitSign2x1" },
			(true,  false, false) => new[] { "FlagSign1x1", "Flag1x1" },
			(true,  false, true)  => new[] { "FlagSign1x2", "FlagSign2x1", "Flag1x2", "Flag2x1" },
			(true,  true,  false) => new[] { "BacklitFlagSign1x1", "BacklitFlag1x1" },
			(true,  true,  true)  => new[] { "BacklitFlagSign1x2", "BacklitFlagSign2x1", "BacklitFlag1x2", "BacklitFlag2x1" },
			_                     => Array.Empty<string>()
		};

		GameObject prefabAsset = SignageAssetBundle.FindAssetByNames(bundle, candidates);
		if (prefabAsset == null) return false;

		if (sign.MeshRenderer != null) {
			MeshFilter oldMf = sign.MeshRenderer.GetComponent<MeshFilter>();
			Object.DestroyImmediate(sign.MeshRenderer);
			if (oldMf != null) Object.DestroyImmediate(oldMf);
		}

		GameObject modelRoot = Object.Instantiate(prefabAsset, sign.transform, false);
		modelRoot.name = SignageAssetBundle.BundleRootName;
		PrefabUtility.SetLayerRecursively(modelRoot, sign.gameObject.layer);

		powerPortTransform = FindChildByNames(modelRoot.transform, "PowerPort", "Connection_Power", "PowerConnectorPort");

		MeshRenderer[] allRenderers = modelRoot.GetComponentsInChildren<MeshRenderer>(true);
		MeshRenderer frontMr = FindRendererByChildNames(modelRoot.transform, "FrontFace", "SignFront", "FrontLabel", "LabelFront", "FaceFront");
		MeshRenderer backMr = FindRendererByChildNames(modelRoot.transform, "BackFace", "SignBack", "BackLabel", "LabelBack", "FaceBack");
		int frontMatIdx = 0;
		int backMatIdx = 0;
		bool foundCasingAtlas = false;

		foreach (MeshRenderer mr in allRenderers) {
			if (mr == null) continue;
			Material[] mats = mr.sharedMaterials;
			if (mats == null) continue;

			for (int i = 0; i < mats.Length; i++) {
				Material mat = mats[i];
				if (mat == null) continue;

				if (IsLabelSlotName(mat.name) || IsLabelSlotName(mat.mainTexture?.name)) {
					if (frontMr == null) {
						frontMr = mr;
						frontMatIdx = i;
					} else if (isFlag && backMr == null && (mr != frontMr || i != frontMatIdx)) {
						backMr = mr;
						backMatIdx = i;
					}
					continue;
				}

				if (mr != frontMr && mr != backMr && SignCasingAtlas.IsCasingAtlasMaterial(mat)) {
					SignCasingAtlas.RegisterBaseMaterial(mat);
					foundCasingAtlas = true;
				}
			}
		}

		bool frontUvFixed = false;
		if (frontMr != null) {
			EnsureLabelMaterialSlot(frontMr, frontMatIdx);
			if (isFlag) {
				frontUvFixed = NormalizeLabelFaceUvs(frontMr, frontMatIdx, sign.transform, out bool frontMountOnLeft);
				if (frontUvFixed) {
					controller.FlagFrontMountOnLeft = frontMountOnLeft;
				}
			}
			sign.MeshRenderer = frontMr;
			sign.materialLabelIndex = frontMatIdx;
		}
		if (isFlag && backMr != null) {
			EnsureLabelMaterialSlot(backMr, backMatIdx);
			if (NormalizeLabelFaceUvs(backMr, backMatIdx, sign.transform, out bool backMountOnLeft)) {
				controller.FlagBackMountOnLeft = backMountOnLeft;
			}
			controller.BackFaceRenderer = backMr;
			controller.BackMaterialIndex = backMatIdx;
		}
		// FlagSign1x1 / BacklitFlagSign1x1 bundle meshes have UVs rotated 90 deg CCW;
		// if the mesh isn't CPU-readable in the AssetBundle, rotate the composited texture 90 deg CW instead.
		controller.RotateFaceTexture90CW = isFlag && !isWide && !frontUvFixed;

		PrefabUtility.FitBoundsToModel(sign, modelRoot);

		controller.UsesCustomAtlas = foundCasingAtlas;
		MeshRenderer primaryVisualizer = allRenderers.Length > 0 ? allRenderers[0] : null;
		sign.Blueprint = null;
		PrefabUtility.ClearVanillaBuildStateVisuals(sign, primaryVisualizer);
		PrefabUtility.RebuildThingRenderers(sign, allRenderers);

		SignCasingAtlas.ApplyCasingMaterial(controller);
		return true;
	}

	/// <summary>
	/// Normalises a sign label material onto the player-build Standard shader with uniform matte-satin
	/// properties so dynamic _EMISSION keywords are never stripped by an AssetBundle.
	/// </summary>
	internal static void NormalizeLabelMaterial(Material mat) {
		if (mat == null) return;

		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard != null && mat.shader != playerStandard) {
			Texture preservedMain = mat.mainTexture;
			mat.shader = playerStandard;
			mat.mainTexture = preservedMain;
		}

		mat.color = Color.white;
		if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
		if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.22f);
		if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0.22f);
		if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", null);
		if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
		if (mat.HasProperty("_SpecGlossMap")) mat.SetTexture("_SpecGlossMap", null);
		TextureUtility.ClearEmission(mat);
		mat.DisableKeyword("_NORMALMAP");
		mat.DisableKeyword("_METALLICGLOSSMAP");
	}

	private static void EnsureLabelMaterialSlot(MeshRenderer mr, int slotIndex) {
		Material[] mats = mr.sharedMaterials;
		if (mats == null || slotIndex < 0 || slotIndex >= mats.Length) return;

		Shader playerStandard = Shader.Find("Standard");
		if (playerStandard == null) return;

		Material labelMat = new Material(playerStandard) {
			name = "SignageLabelFace"
		};
		NormalizeLabelMaterial(labelMat);
		labelMat.mainTexture = null;

		mats[slotIndex] = labelMat;
		mr.sharedMaterials = mats;
	}

	/// <summary>
	/// Reprojects a flag sign label submesh's UVs directly from its 3D vertex positions and outward normal
	/// in sign-root space so text and icons are always upright and unmirrored on both 1x1 and 2x1 flag models.
	/// </summary>
	private static bool NormalizeLabelFaceUvs(MeshRenderer mr, int submeshIndex, Transform signRoot, out bool mountOnLeft) {
		mountOnLeft = false;
		MeshFilter mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
		Mesh srcMesh = mf != null ? mf.sharedMesh : null;
		if (srcMesh == null || !srcMesh.isReadable || submeshIndex < 0 || submeshIndex >= srcMesh.subMeshCount) {
			return false;
		}

		Vector3[] verts = srcMesh.vertices;
		int[] tris = srcMesh.GetTriangles(submeshIndex);
		if (verts == null || tris == null || tris.Length < 3) {
			return false;
		}

		Transform meshTf = mf.transform;
		Vector3 normalSum = Vector3.zero;
		HashSet<int> faceVerts = new();
		for (int t = 0; t + 2 < tris.Length; t += 3) {
			int i0 = tris[t];
			int i1 = tris[t + 1];
			int i2 = tris[t + 2];
			if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length) continue;
			faceVerts.Add(i0);
			faceVerts.Add(i1);
			faceVerts.Add(i2);

			Vector3 p0 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i0]));
			Vector3 p1 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i1]));
			Vector3 p2 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i2]));
			normalSum += Vector3.Cross(p1 - p0, p2 - p0);
		}

		if (faceVerts.Count < 3 || normalSum.sqrMagnitude < 1e-6f) {
			return false;
		}

		Vector3 n = normalSum.normalized;
		Vector3 up = Vector3.up;
		Vector3 right = Vector3.Cross(n, up);
		if (right.sqrMagnitude < 1e-4f) {
			return false;
		}
		right.Normalize();

		float rMin = float.MaxValue, rMax = float.MinValue;
		float yMin = float.MaxValue, yMax = float.MinValue;
		foreach (int idx in faceVerts) {
			Vector3 p = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[idx]));
			float r = Vector3.Dot(p, right);
			float y = Vector3.Dot(p, up);
			if (r < rMin) rMin = r;
			if (r > rMax) rMax = r;
			if (y < yMin) yMin = y;
			if (y > yMax) yMax = y;
		}

		float rSpan = rMax - rMin;
		float ySpan = yMax - yMin;
		if (rSpan < 1e-4f || ySpan < 1e-4f) {
			return false;
		}
		// The flat wall-mount flange sits on the opposite UV edge from the rounded tip.
		mountOnLeft = Mathf.Abs(rMin) > Mathf.Abs(rMax);

		// Clone once if this is still the original bundle asset; reuse if front face already cloned it.
		Mesh targetMesh = srcMesh.name.EndsWith("_UprightUV", StringComparison.Ordinal)
			? srcMesh
			: Object.Instantiate(srcMesh);
		if (!targetMesh.name.EndsWith("_UprightUV", StringComparison.Ordinal)) {
			targetMesh.name = srcMesh.name + "_UprightUV";
		}

		Vector2[] uvs = targetMesh.uv;
		if (uvs == null || uvs.Length != verts.Length) {
			uvs = new Vector2[verts.Length];
		}

		foreach (int idx in faceVerts) {
			Vector3 p = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[idx]));
			float u = (Vector3.Dot(p, right) - rMin) / rSpan;
			float v = (Vector3.Dot(p, up) - yMin) / ySpan;
			uvs[idx] = new Vector2(u, v);
		}

		targetMesh.uv = uvs;
		mf.sharedMesh = targetMesh;
		return true;
	}

	private static bool IsLabelSlotName(string name) {
		if (string.IsNullOrEmpty(name)) return false;
		return name.IndexOf("sign_sample", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("label", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("screen", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	private static MeshRenderer FindRendererByChildNames(Transform root, params string[] names) {
		Transform tf = FindChildByNames(root, names);
		return tf != null ? (tf.GetComponent<MeshRenderer>() ?? tf.GetComponentInChildren<MeshRenderer>(true)) : null;
	}

	private static Transform FindChildByNames(Transform root, params string[] names) {
		foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) {
			if (t == root) continue;
			for (int i = 0; i < names.Length; i++) {
				if (string.Equals(t.name, names[i], StringComparison.OrdinalIgnoreCase)) {
					return t;
				}
			}
		}
		return null;
	}
}
