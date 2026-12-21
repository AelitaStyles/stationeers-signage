// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts.Objects.Structures;
using Signage.Prefabs;
using Stationeers.PrefabKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace Signage.Doors;

/// <summary>
/// Builds conformed hazard-stripe overlay meshes directly from a door leaf's outward-facing triangles
/// so stripes follow chamfers, diagonal seams, rounded corners, and window cutouts seamlessly.
/// </summary>
internal static class DoorHazardMeshBuilder {
	private const float SurfaceOffsetMeters = 0.0008f;
	private const float MinFaceNormalDot = 0.72f;
	private const float MinSideDepthMeters = 0.001f;

	/// <summary>
	/// Resolves a readable mesh for <paramref name="leaf"/>, falling back to Signage's embedded
	/// readable door leaf bundles when the vanilla mesh has <c>isReadable == false</c>.
	/// </summary>
	internal static Mesh ResolveReadableLeafMesh(Door door, Transform leaf) {
		MeshFilter mf = leaf != null ? leaf.GetComponent<MeshFilter>() : null;
		if (mf == null || mf.sharedMesh == null) return null;
		if (mf.sharedMesh.isReadable) return mf.sharedMesh;

		GameObject fallbackRoot = SignageAssets.LoadModel("Doors/" + door.PrefabName);
		if (fallbackRoot == null) return null;

		Transform fallbackLeaf = PrefabRegistryHelper.FindChildByNames(fallbackRoot.transform, leaf.name);
		MeshFilter fallbackMf = fallbackLeaf != null ? fallbackLeaf.GetComponent<MeshFilter>() : null;
		return fallbackMf != null && fallbackMf.sharedMesh != null && fallbackMf.sharedMesh.isReadable
			? fallbackMf.sharedMesh
			: null;
	}

	/// <summary>
	/// Extracts all outward-facing panel triangles on the front (<c>+Z</c>) or back (<c>-Z</c>) side
	/// of <paramref name="leaf"/> in door root space, offsets them slightly to avoid z-fighting,
	/// and projects seamless 45-degree door-aligned stripe UVs.
	/// </summary>
	internal static Mesh BuildConformedSideMesh(
		Door door,
		Transform leaf,
		Mesh sourceMesh,
		bool isBackSide,
		float stripePitchMeters
	) {
		if (!IsValidSource(door, leaf, sourceMesh)) return null;

		Vector3[] srcVerts = sourceMesh.vertices;
		Vector3[] srcNormals = sourceMesh.normals;
		Vector2[] srcUvs = sourceMesh.uv;
		if (srcVerts == null || srcVerts.Length == 0) return null;

		Matrix4x4 leafToDoor = door.transform.worldToLocalMatrix * leaf.localToWorldMatrix;
		float sideSign = isBackSide ? -1f : 1f;
		float leafCenterZ = leafToDoor.MultiplyPoint3x4(sourceMesh.bounds.center).z;
		Vector3 localOffset = leafToDoor.inverse.MultiplyVector(new Vector3(0f, 0f, sideSign * SurfaceOffsetMeters));
		float invPitch = 1f / Mathf.Max(0.05f, stripePitchMeters);

		var outVerts = new List<Vector3>();
		var outNormals = new List<Vector3>();
		var outUvs = new List<Vector2>();
		var outTris = new List<int>();
		var vertMap = new Dictionary<int, int>();

		bool hasSrcNormals = HasMatchingLength(srcNormals, srcVerts.Length);
		bool hasSrcUvs = HasMatchingLength(srcUvs, srcVerts.Length);
		Material[] leafMats = leaf.GetComponent<MeshRenderer>()?.sharedMaterials;
		for (int sm = 0; sm < sourceMesh.subMeshCount; sm++) {
			if (IsNonPaintableSubmesh(leafMats, sm)) continue;
			int[] tris = sourceMesh.GetTriangles(sm);
			CollectSideTriangles(
				tris, srcVerts, srcNormals, hasSrcNormals, srcUvs, hasSrcUvs, leafToDoor, sideSign, leafCenterZ,
				localOffset, invPitch, vertMap, outVerts, outNormals, outUvs, outTris
			);
		}

		if (outTris.Count == 0) return null;
		return CreateMeshFromBuffers(outVerts, outNormals, outUvs, outTris);
	}

	private static bool HasMatchingLength<T>(T[] array, int expected) =>
		array != null && array.Length == expected;

	private static bool IsNonPaintableSubmesh(Material[] mats, int submeshIndex) {
		if (mats == null || submeshIndex < 0 || submeshIndex >= mats.Length) return false;
		Material mat = mats[submeshIndex];
		if (mat == null || string.IsNullOrEmpty(mat.name)) return false;
		string name = mat.name;
		return name.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("spaceships", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("Hazard", StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("nonpaintable", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	private static bool IsPaintableAtlasTriangle(Vector2 uv0, Vector2 uv1, Vector2 uv2) {
		// Stationeers' colour atlas places paintable swatches in the top half (v >= 0.5)
		// and fixed grey/dark metal trim, bolts, and bezels in the bottom half (v < 0.5).
		return (uv0.y + uv1.y + uv2.y) * (1f / 3f) >= 0.49f;
	}

	private static bool IsValidSource(Door door, Transform leaf, Mesh sourceMesh) =>
		door != null && leaf != null && sourceMesh != null && sourceMesh.isReadable;

	private static Mesh CreateMeshFromBuffers(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris
	) {
		var mesh = new Mesh {
			name = "SignageDoorHazardConformed",
			hideFlags = HideFlags.HideAndDontSave,
			indexFormat = verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
		};
		mesh.SetVertices(verts);
		mesh.SetNormals(normals);
		mesh.SetUVs(0, uvs);
		mesh.SetTriangles(tris, 0);
		mesh.RecalculateBounds();
		return mesh;
	}

	private static void CollectSideTriangles(
		int[] tris,
		Vector3[] srcVerts,
		Vector3[] srcNormals,
		bool hasSrcNormals,
		Vector2[] srcUvs,
		bool hasSrcUvs,
		Matrix4x4 leafToDoor,
		float sideSign,
		float leafCenterZ,
		Vector3 localOffset,
		float invPitch,
		Dictionary<int, int> vertMap,
		List<Vector3> outVerts,
		List<Vector3> outNormals,
		List<Vector2> outUvs,
		List<int> outTris
	) {
		for (int i = 0; i + 2 < tris.Length; i += 3) {
			int i0 = tris[i];
			int i1 = tris[i + 1];
			int i2 = tris[i + 2];

			if (hasSrcUvs && !IsPaintableAtlasTriangle(srcUvs[i0], srcUvs[i1], srcUvs[i2])) continue;

			Vector3 d0 = leafToDoor.MultiplyPoint3x4(srcVerts[i0]);
			Vector3 d1 = leafToDoor.MultiplyPoint3x4(srcVerts[i1]);
			Vector3 d2 = leafToDoor.MultiplyPoint3x4(srcVerts[i2]);

			float avgZ = (d0.z + d1.z + d2.z) * (1f / 3f);
			if ((avgZ - leafCenterZ) * sideSign < -MinSideDepthMeters) continue;

			Vector3 faceNormal = Vector3.Cross(d1 - d0, d2 - d0).normalized;
			if (faceNormal.z * sideSign < MinFaceNormalDot) continue;

			outTris.Add(GetOrAddVertex(i0, d0, srcVerts, srcNormals, hasSrcNormals, localOffset, invPitch, vertMap, outVerts, outNormals, outUvs));
			outTris.Add(GetOrAddVertex(i1, d1, srcVerts, srcNormals, hasSrcNormals, localOffset, invPitch, vertMap, outVerts, outNormals, outUvs));
			outTris.Add(GetOrAddVertex(i2, d2, srcVerts, srcNormals, hasSrcNormals, localOffset, invPitch, vertMap, outVerts, outNormals, outUvs));
		}
	}

	private static int GetOrAddVertex(
		int srcIdx,
		Vector3 doorPos,
		Vector3[] srcVerts,
		Vector3[] srcNormals,
		bool hasSrcNormals,
		Vector3 localOffset,
		float invPitch,
		Dictionary<int, int> vertMap,
		List<Vector3> outVerts,
		List<Vector3> outNormals,
		List<Vector2> outUvs
	) {
		if (vertMap.TryGetValue(srcIdx, out int existing)) {
			return existing;
		}

		int idx = outVerts.Count;
		outVerts.Add(srcVerts[srcIdx] + localOffset);
		outNormals.Add(hasSrcNormals ? srcNormals[srcIdx] : Vector3.forward);
		outUvs.Add(new Vector2((doorPos.x + doorPos.y) * invPitch, 0.5f));
		vertMap[srcIdx] = idx;
		return idx;
	}
}
