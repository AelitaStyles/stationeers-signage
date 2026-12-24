// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Geometry variants for SmallGrid marking, hazard, and chevron tape pieces.
/// </summary>
public enum TapeShape {
	Straight = 0,
	Corner = 1,
	TJunction = 2,
	Cross = 3,
	Arrow = 4,
	InnerBend = 5,
	End = 6,
	OuterBend = 7,
	CornerRight = 8,
	TJunctionMergeRight = 9,
	TJunctionToFork = 10,
	Start = 11
}

/// <summary>
/// Surface pattern style for tape rolls and strips.
/// </summary>
public enum TapeStyle {
	Solid = 0,
	HazardStripe = 1,
	Chevron = 2
}

/// <summary>
/// Builds thin double-sided 3D ribbon meshes for SmallGrid (0.5 m) tape pieces.
/// U coordinates scale by length / TapeWidth so 45-degree hazard stripes and chevrons
/// tile cleanly across adjacent pieces.
/// </summary>
public static class TapeMeshBuilder {
	public const float CellSize = 0.50f;
	public const float HalfCell = CellSize * 0.5f;
	// 0.0625 m divides 0.50 m into exactly 8 pattern repeats for continuous tiling across grid edges
	public const float TapeWidth = 0.0625f;
	public const float HalfWidth = TapeWidth * 0.5f;
	public const float TapeThickness = 0.002f;

	/// <summary>
	/// Generates a double-sided tape mesh for <paramref name="shape"/> positioned at local offset
	/// <paramref name="surfaceZ"/> and spanning <paramref name="lengthCells"/> SmallGrid cells (straight pieces only).
	/// When <paramref name="planarHazardUvs"/> is true, planar XY pieces use direct (x/W, y/W) UVs so
	/// world-aligned 45-degree hazard stripes run continuously across straight, corner, T, and cross joins.
	/// </summary>
	public static Mesh CreateTapeMesh(TapeShape shape, float surfaceZ, int lengthCells = 1, bool planarHazardUvs = false) {
		var verts = new List<Vector3>();
		var normals = new List<Vector3>();
		var uvs = new List<Vector2>();
		var tris = new List<int>();

		AddShapeGeometry(shape, surfaceZ, Mathf.Max(1, lengthCells), verts, normals, uvs, tris);

		if (planarHazardUvs && shape is not TapeShape.InnerBend and not TapeShape.OuterBend) {
			for (int i = 0; i < verts.Count; i++) {
				uvs[i] = new Vector2(verts[i].x / TapeWidth, verts[i].y / TapeWidth);
			}
		}

		return BuildMeshAsset($"SignageTape_{shape}", verts, normals, uvs, tris);
	}

	private static void AddShapeGeometry(
		TapeShape shape,
		float surfaceZ,
		int cells,
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris
	) {
		switch (shape) {
			case TapeShape.Straight:
				AddStraightGeometry(cells, surfaceZ, verts, normals, uvs, tris);
				break;
			case TapeShape.Corner:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfCell, 0f), new Vector2(HalfWidth, 0f), TapeWidth, surfaceZ, exactUvPitch: true);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfWidth), new Vector2(0f, HalfCell), TapeWidth, surfaceZ);
				break;
			case TapeShape.CornerRight:
				// Chevron right turn (+Y -> -X), non-overlapping butt joint at x=-HalfWidth
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfCell), new Vector2(0f, -HalfWidth), TapeWidth, surfaceZ, exactUvPitch: true);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfWidth, 0f), new Vector2(-HalfCell, 0f), TapeWidth, surfaceZ);
				break;
			case TapeShape.Arrow:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfCell, 0f), new Vector2(0.03f, 0f), TapeWidth, surfaceZ, exactUvPitch: true);
				AddXYTrianglePrism(verts, normals, uvs, tris, new Vector2(0.03f, -0.105f), new Vector2(0.22f, 0f), new Vector2(0.03f, 0.105f), surfaceZ);
				break;
			case TapeShape.End:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfWidth, 0f), new Vector2(HalfCell, 0f), TapeWidth, surfaceZ);
				break;
			case TapeShape.Start:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfCell, 0f), new Vector2(HalfWidth, 0f), TapeWidth, surfaceZ);
				break;
			default:
				AddJunctionOrBendGeometry(shape, surfaceZ, verts, normals, uvs, tris);
				break;
		}
	}

	private static void AddStraightGeometry(
		int cells,
		float surfaceZ,
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris
	) {
		// Odd cell counts (1, 3, 5) centre at x=0; even counts (10) shift +0.25 m so ends land on cell edges.
		float totalLen = cells * CellSize;
		float startX = -totalLen * 0.5f + ((cells % 2 == 0) ? HalfCell : 0f);
		AddXYStrip(verts, normals, uvs, tris, new Vector2(startX, 0f), new Vector2(startX + totalLen, 0f), TapeWidth, surfaceZ);
	}

	private static void AddJunctionOrBendGeometry(
		TapeShape shape,
		float surfaceZ,
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris
	) {
		switch (shape) {
			case TapeShape.TJunction:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfCell, 0f), new Vector2(HalfCell, 0f), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfWidth), new Vector2(0f, HalfCell), TapeWidth, surfaceZ);
				break;
			case TapeShape.TJunctionMergeRight:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(HalfCell, 0f), new Vector2(-HalfCell, 0f), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfWidth), new Vector2(0f, HalfCell), TapeWidth, surfaceZ);
				break;
			case TapeShape.TJunctionToFork:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfWidth, 0f), new Vector2(-HalfCell, 0f), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(HalfWidth, 0f), new Vector2(HalfCell, 0f), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfCell), new Vector2(0f, -HalfWidth), TapeWidth, surfaceZ, exactUvPitch: true);
				break;
			case TapeShape.Cross:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(-HalfCell, 0f), new Vector2(HalfCell, 0f), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, -HalfWidth), new Vector2(0f, -HalfCell), TapeWidth, surfaceZ);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, HalfWidth), new Vector2(0f, HalfCell), TapeWidth, surfaceZ);
				break;
			case TapeShape.InnerBend:
				AddXZStrip(verts, normals, uvs, tris, new Vector2(0f, HalfCell), new Vector2(0f, surfaceZ), TapeWidth, surfaceZ, exactUvPitch: true);
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, surfaceZ), new Vector2(0f, HalfCell), TapeWidth, surfaceZ, exactUvPitch: true);
				break;
			case TapeShape.OuterBend:
				AddXYStrip(verts, normals, uvs, tris, new Vector2(0f, -HalfCell), new Vector2(0f, surfaceZ), TapeWidth, surfaceZ, exactUvPitch: true);
				AddXZStrip(verts, normals, uvs, tris, new Vector2(0f, surfaceZ), new Vector2(0f, -HalfCell), TapeWidth, surfaceZ, exactUvPitch: true);
				break;
		}
	}

	private static Mesh BuildMeshAsset(
		string meshName,
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris
	) {
		Color[] colors = new Color[verts.Count];
		for (int i = 0; i < colors.Length; i++) {
			colors[i] = Color.white;
		}

		Mesh mesh = new() { name = meshName, hideFlags = HideFlags.HideAndDontSave };
		mesh.SetVertices(verts);
		mesh.SetNormals(normals);
		mesh.SetColors(colors);
		mesh.SetUVs(0, uvs);
		mesh.SetTriangles(tris, 0);
		mesh.RecalculateBounds();
		mesh.RecalculateTangents();
		return mesh;
	}

	private static bool TryComputeStrip2D(
		Vector2 start,
		Vector2 end,
		float width,
		bool exactUvPitch,
		out Vector2 p0,
		out Vector2 p1,
		out Vector2 p2,
		out Vector2 p3,
		out float uMax
	) {
		Vector2 dir = end - start;
		float len = dir.magnitude;
		if (len < 0.001f) {
			p0 = p1 = p2 = p3 = Vector2.zero;
			uMax = 0f;
			return false;
		}
		dir /= len;
		float perpX = -dir.y;
		float perpY = dir.x;
		Vector2 perp = new Vector2(perpX, perpY) * (width * 0.5f);

		p0 = start - perp;
		p1 = end - perp;
		p2 = end + perp;
		p3 = start + perp;

		float rawRepeats = len / Mathf.Max(0.01f, width);
		uMax = exactUvPitch ? Mathf.Max(0.5f, rawRepeats) : Mathf.Max(1f, Mathf.Round(rawRepeats));
		return true;
	}

	private static void AddXYStrip(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector2 start,
		Vector2 end,
		float width,
		float surfaceZ,
		bool exactUvPitch = false
	) {
		if (!TryComputeStrip2D(start, end, width, exactUvPitch, out Vector2 p0, out Vector2 p1, out Vector2 p2, out Vector2 p3, out float uMax)) {
			return;
		}

		float zFront = surfaceZ + TapeThickness * 0.5f;
		float zBack = surfaceZ - TapeThickness * 0.5f;

		AddQuad(
			verts, normals, uvs, tris,
			new Vector3(p0.x, p0.y, zFront),
			new Vector3(p1.x, p1.y, zFront),
			new Vector3(p2.x, p2.y, zFront),
			new Vector3(p3.x, p3.y, zFront),
			Vector3.forward,
			uMax
		);
		AddQuad(
			verts, normals, uvs, tris,
			new Vector3(p1.x, p1.y, zBack),
			new Vector3(p0.x, p0.y, zBack),
			new Vector3(p3.x, p3.y, zBack),
			new Vector3(p2.x, p2.y, zBack),
			Vector3.back,
			uMax
		);
	}

	private static void AddXZStrip(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector2 startXZ,
		Vector2 endXZ,
		float width,
		float surfaceY,
		bool exactUvPitch = false
	) {
		if (!TryComputeStrip2D(startXZ, endXZ, width, exactUvPitch, out Vector2 p0, out Vector2 p1, out Vector2 p2, out Vector2 p3, out float uMax)) {
			return;
		}

		float yTop = surfaceY + TapeThickness * 0.5f;
		float yBot = surfaceY - TapeThickness * 0.5f;

		// Unity is left-handed: Cross(dir3D, perp3D) points along -Y (down), so reverse quad winding
		// on yTop so the front face normal points +Y (up) and on yBot so it points -Y (down).
		AddQuad(
			verts, normals, uvs, tris,
			new Vector3(p3.x, yTop, p3.y),
			new Vector3(p2.x, yTop, p2.y),
			new Vector3(p1.x, yTop, p1.y),
			new Vector3(p0.x, yTop, p0.y),
			Vector3.up,
			uMax
		);
		AddQuad(
			verts, normals, uvs, tris,
			new Vector3(p0.x, yBot, p0.y),
			new Vector3(p1.x, yBot, p1.y),
			new Vector3(p2.x, yBot, p2.y),
			new Vector3(p3.x, yBot, p3.y),
			Vector3.down,
			uMax
		);
	}

	private static void AddXYTrianglePrism(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector2 a,
		Vector2 b,
		Vector2 c,
		float surfaceZ
	) {
		float zFront = surfaceZ + TapeThickness * 0.5f;
		float zBack = surfaceZ - TapeThickness * 0.5f;

		int f = verts.Count;
		verts.Add(new Vector3(a.x, a.y, zFront));
		verts.Add(new Vector3(b.x, b.y, zFront));
		verts.Add(new Vector3(c.x, c.y, zFront));
		normals.Add(Vector3.forward);
		normals.Add(Vector3.forward);
		normals.Add(Vector3.forward);
		uvs.Add(new Vector2(0f, 0f));
		uvs.Add(new Vector2(1f, 0.5f));
		uvs.Add(new Vector2(0f, 1f));
		tris.Add(f + 0);
		tris.Add(f + 1);
		tris.Add(f + 2);

		int k = verts.Count;
		verts.Add(new Vector3(a.x, a.y, zBack));
		verts.Add(new Vector3(c.x, c.y, zBack));
		verts.Add(new Vector3(b.x, b.y, zBack));
		normals.Add(Vector3.back);
		normals.Add(Vector3.back);
		normals.Add(Vector3.back);
		uvs.Add(new Vector2(0f, 0f));
		uvs.Add(new Vector2(0f, 1f));
		uvs.Add(new Vector2(1f, 0.5f));
		tris.Add(k + 0);
		tris.Add(k + 1);
		tris.Add(k + 2);
	}

	private static void AddQuad(
		List<Vector3> verts,
		List<Vector3> normals,
		List<Vector2> uvs,
		List<int> tris,
		Vector3 v0,
		Vector3 v1,
		Vector3 v2,
		Vector3 v3,
		Vector3 normal,
		float uMax
	) {
		int i = verts.Count;
		verts.Add(v0);
		verts.Add(v1);
		verts.Add(v2);
		verts.Add(v3);
		normals.Add(normal);
		normals.Add(normal);
		normals.Add(normal);
		normals.Add(normal);
		uvs.Add(new Vector2(0f, 0f));
		uvs.Add(new Vector2(uMax, 0f));
		uvs.Add(new Vector2(uMax, 1f));
		uvs.Add(new Vector2(0f, 1f));
		tris.Add(i + 0);
		tris.Add(i + 1);
		tris.Add(i + 2);
		tris.Add(i + 0);
		tris.Add(i + 2);
		tris.Add(i + 3);
	}
}
