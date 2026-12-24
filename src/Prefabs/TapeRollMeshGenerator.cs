// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Generates a clean cylindrical mesh for tape roll kits with 1:1 circumference UVs on the outer
/// tape band, matching the bundle mesh's exact local bounds and material slot layout.
/// </summary>
internal static class TapeRollMeshGenerator {
	private const int RollSegments = 32;
	private const float CoreOuterRadiusRatio = 8.6301f / 14.5743f;
	private const float CoreInnerRadiusRatio = 7.4241f / 14.5743f;

	/// <summary>
	/// Replaces the bundle tape roll mesh on <paramref name="mr"/> with a procedural cylindrical mesh.
	/// </summary>
	public static void ReplaceWithCylindricalRollMesh(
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
		int heightAxis = ResolveHeightAxis(b.size);
		float halfH = Mathf.Max(0.001f, b.extents[heightAxis]);
		float outerR = ResolveOuterRadius(b.extents, heightAxis);
		if (outerR <= 0.001f) return;

		mf.sharedMesh = BuildRollMesh(
			srcMesh.name + "_CylindricalUV",
			b.center,
			heightAxis,
			halfH,
			outerR,
			subMeshCount,
			coreSlot,
			sidesSlot,
			surfaceSlot
		);
	}

	private static int ResolveHeightAxis(Vector3 size) {
		if (size.y <= size.x && size.y <= size.z) return 1;
		return size.x <= size.z ? 0 : 2;
	}

	private static float ResolveOuterRadius(Vector3 extents, int heightAxis) => heightAxis switch {
		0 => Mathf.Max(extents.y, extents.z),
		1 => Mathf.Max(extents.x, extents.z),
		_ => Mathf.Max(extents.x, extents.y)
	};

	private static Mesh BuildRollMesh(
		string meshName,
		Vector3 center,
		int heightAxis,
		float halfH,
		float outerR,
		int subMeshCount,
		int coreSlot,
		int sidesSlot,
		int surfaceSlot
	) {
		float coreR = outerR * CoreOuterRadiusRatio;
		float innerR = outerR * CoreInnerRadiusRatio;
		float repeats = Mathf.Max(4f, Mathf.Round((2f * Mathf.PI * outerR) / (2f * halfH)));

		List<Vector3> verts = new();
		List<Vector3> normals = new();
		List<Vector2> uvs = new();
		List<int>[] subTris = new List<int>[subMeshCount];
		for (int s = 0; s < subMeshCount; s++) subTris[s] = new List<int>();

		// Outer tape band with seamless cylindrical UVs (U = circumference in tape-width units, V = across tape width)
		AddCylinderBand(verts, normals, uvs, subTris[surfaceSlot], center, heightAxis, outerR, halfH, outward: true, uRepeats: repeats);

		int resolvedSides = sidesSlot >= 0 ? sidesSlot : surfaceSlot;
		AddAnnularRing(verts, normals, uvs, subTris[resolvedSides], center, heightAxis, coreR, outerR, +halfH, facePositive: true);
		AddAnnularRing(verts, normals, uvs, subTris[resolvedSides], center, heightAxis, coreR, outerR, -halfH, facePositive: false);

		if (coreSlot >= 0) {
			AddCylinderBand(verts, normals, uvs, subTris[coreSlot], center, heightAxis, innerR, halfH, outward: false, uRepeats: 1f);
			AddAnnularRing(verts, normals, uvs, subTris[coreSlot], center, heightAxis, innerR, coreR, +halfH, facePositive: true);
			AddAnnularRing(verts, normals, uvs, subTris[coreSlot], center, heightAxis, innerR, coreR, -halfH, facePositive: false);
		}

		Mesh mesh = new Mesh { name = meshName, subMeshCount = subMeshCount, hideFlags = HideFlags.HideAndDontSave };
		mesh.SetVertices(verts);
		mesh.SetNormals(normals);
		mesh.SetUVs(0, uvs);
		for (int s = 0; s < subMeshCount; s++) {
			mesh.SetTriangles(subTris[s], s);
		}
		mesh.RecalculateBounds();
		return PrefabRegistry.TrackGeneratedAsset(mesh);
	}

	private static Vector3 RollPoint(Vector3 center, int heightAxis, float radialX, float axial, float radialZ) => heightAxis switch {
		0 => new Vector3(center.x + axial, center.y + radialZ, center.z + radialX),
		2 => new Vector3(center.x + radialZ, center.y + radialX, center.z + axial),
		_ => new Vector3(center.x + radialX, center.y + axial, center.z + radialZ)
	};

	private static Vector3 RollVector(int heightAxis, float radialX, float axial, float radialZ) => heightAxis switch {
		0 => new Vector3(axial, radialZ, radialX),
		2 => new Vector3(radialZ, radialX, axial),
		_ => new Vector3(radialX, axial, radialZ)
	};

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
