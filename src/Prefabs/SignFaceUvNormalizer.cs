// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Reprojects flag sign label submesh UVs directly from 3D vertex positions and outward normals
/// in sign-root space so text and icons render upright and unmirrored on both 1x1 and 2x1 flag models.
/// </summary>
internal static class SignFaceUvNormalizer {
	/// <summary>
	/// Reprojects UVs on <paramref name="mr"/>'s <paramref name="submeshIndex"/> if the mesh is CPU-readable.
	/// </summary>
	public static bool NormalizeLabelFaceUvs(
		MeshRenderer mr,
		int submeshIndex,
		Transform signRoot,
		out bool mountOnLeft
	) {
		mountOnLeft = false;
		if (!TryGetReadableSubmesh(mr, submeshIndex, out MeshFilter mf, out Mesh srcMesh, out Vector3[] verts, out int[] tris)) {
			return false;
		}

		if (!CollectFaceVerticesAndNormal(verts, tris, mf.transform, signRoot, out HashSet<int> faceVerts, out Vector3 normal)) {
			return false;
		}

		Vector3 up = Vector3.up;
		Vector3 right = Vector3.Cross(normal, up);
		if (right.sqrMagnitude < 1e-4f) return false;
		right.Normalize();

		if (!ComputeProjectedSpan(verts, faceVerts, mf.transform, signRoot, right, up, out float rMin, out float rMax, out float yMin, out float yMax)) {
			return false;
		}

		// The flat wall-mount flange sits on the opposite UV edge from the rounded tip.
		mountOnLeft = Mathf.Abs(rMin) > Mathf.Abs(rMax);

		Mesh targetMesh = GetOrCloneUprightMesh(srcMesh);
		ApplyProjectedUvs(targetMesh, verts, faceVerts, mf.transform, signRoot, right, up, rMin, rMax - rMin, yMin, yMax - yMin);
		mf.sharedMesh = targetMesh;
		return true;
	}

	private static bool TryGetReadableSubmesh(
		MeshRenderer mr,
		int submeshIndex,
		out MeshFilter mf,
		out Mesh srcMesh,
		out Vector3[] verts,
		out int[] tris
	) {
		mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
		srcMesh = mf != null ? mf.sharedMesh : null;
		verts = null;
		tris = null;

		if (srcMesh == null || !srcMesh.isReadable || submeshIndex < 0 || submeshIndex >= srcMesh.subMeshCount) {
			return false;
		}

		verts = srcMesh.vertices;
		tris = srcMesh.GetTriangles(submeshIndex);
		return verts != null && tris != null && tris.Length >= 3;
	}

	private static bool CollectFaceVerticesAndNormal(
		Vector3[] verts,
		int[] tris,
		Transform meshTf,
		Transform signRoot,
		out HashSet<int> faceVerts,
		out Vector3 normal
	) {
		Vector3 normalSum = Vector3.zero;
		faceVerts = new HashSet<int>();
		for (int t = 0; t + 2 < tris.Length; t += 3) {
			int i0 = tris[t];
			int i1 = tris[t + 1];
			int i2 = tris[t + 2];
			if (!IsValidIndex(i0, verts.Length) || !IsValidIndex(i1, verts.Length) || !IsValidIndex(i2, verts.Length)) {
				continue;
			}

			faceVerts.Add(i0);
			faceVerts.Add(i1);
			faceVerts.Add(i2);

			Vector3 p0 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i0]));
			Vector3 p1 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i1]));
			Vector3 p2 = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[i2]));
			normalSum += Vector3.Cross(p1 - p0, p2 - p0);
		}

		if (faceVerts.Count < 3 || normalSum.sqrMagnitude < 1e-6f) {
			normal = Vector3.zero;
			return false;
		}

		normal = normalSum.normalized;
		return true;
	}

	private static bool IsValidIndex(int idx, int length) => idx >= 0 && idx < length;

	private static bool ComputeProjectedSpan(
		Vector3[] verts,
		HashSet<int> faceVerts,
		Transform meshTf,
		Transform signRoot,
		Vector3 right,
		Vector3 up,
		out float rMin,
		out float rMax,
		out float yMin,
		out float yMax
	) {
		rMin = float.MaxValue;
		rMax = float.MinValue;
		yMin = float.MaxValue;
		yMax = float.MinValue;

		foreach (int idx in faceVerts) {
			Vector3 p = signRoot.InverseTransformPoint(meshTf.TransformPoint(verts[idx]));
			float r = Vector3.Dot(p, right);
			float y = Vector3.Dot(p, up);
			rMin = Mathf.Min(rMin, r);
			rMax = Mathf.Max(rMax, r);
			yMin = Mathf.Min(yMin, y);
			yMax = Mathf.Max(yMax, y);
		}

		return (rMax - rMin) >= 1e-4f && (yMax - yMin) >= 1e-4f;
	}

	private static Mesh GetOrCloneUprightMesh(Mesh srcMesh) {
		// Clone once if this is still the original bundle asset; reuse if front face already cloned it.
		if (srcMesh.name.EndsWith("_UprightUV", StringComparison.Ordinal)) {
			return srcMesh;
		}
		Mesh clone = Object.Instantiate(srcMesh);
		clone.name = srcMesh.name + "_UprightUV";
		clone.hideFlags = HideFlags.HideAndDontSave;
		return PrefabRegistry.TrackGeneratedAsset(clone);
	}

	private static void ApplyProjectedUvs(
		Mesh targetMesh,
		Vector3[] verts,
		HashSet<int> faceVerts,
		Transform meshTf,
		Transform signRoot,
		Vector3 right,
		Vector3 up,
		float rMin,
		float rSpan,
		float yMin,
		float ySpan
	) {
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
	}
}
