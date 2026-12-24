// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Signage.TankLabels;

/// <summary>
/// Procedurally generates and caches 2-submesh curved tank label plates (Submesh 0: solid bevelled
/// metallic backing casing; Submesh 1: curved front strip-label face with Unity +Z front-face winding).
/// </summary>
internal static class TankLabelMeshBuilder {
	private const int ArcSegments = 16;

	/// <summary>Quantised millimetre cache key identifying a unique curved tank label arc mesh.</summary>
	private readonly struct MeshKey : IEquatable<MeshKey> {
		public readonly int InnerRadiusMm;
		public readonly int OuterRadiusMm;
		public readonly int ArcWidthMm;
		public readonly int HeightMm;
		public readonly int CenterZMm;
		public readonly int OffsetYMm;

		public MeshKey(float innerRadius, float outerRadius, float arcWidth, float height, float centerZ, float offsetY) {
			InnerRadiusMm = Mathf.RoundToInt(innerRadius * 1000f);
			OuterRadiusMm = Mathf.RoundToInt(outerRadius * 1000f);
			ArcWidthMm = Mathf.RoundToInt(arcWidth * 1000f);
			HeightMm = Mathf.RoundToInt(height * 1000f);
			CenterZMm = Mathf.RoundToInt(centerZ * 1000f);
			OffsetYMm = Mathf.RoundToInt(offsetY * 1000f);
		}

		/// <inheritdoc />
		public bool Equals(MeshKey other) =>
			InnerRadiusMm == other.InnerRadiusMm
			&& OuterRadiusMm == other.OuterRadiusMm
			&& ArcWidthMm == other.ArcWidthMm
			&& HeightMm == other.HeightMm
			&& CenterZMm == other.CenterZMm
			&& OffsetYMm == other.OffsetYMm;

		/// <inheritdoc />
		public override bool Equals(object obj) => obj is MeshKey other && Equals(other);

		/// <inheritdoc />
		public override int GetHashCode() {
			unchecked {
				int h = InnerRadiusMm * 397 ^ OuterRadiusMm;
				h = (h * 397) ^ ArcWidthMm;
				h = (h * 397) ^ HeightMm;
				h = (h * 397) ^ CenterZMm;
				return (h * 397) ^ OffsetYMm;
			}
		}
	}

	private static readonly Dictionary<MeshKey, Mesh> Cache = new();
	private static Mesh _kitPreviewMesh;

	/// <summary>
	/// Returns a cached curved 2-submesh label mesh hugging a tank cylinder of <paramref name="profile"/>
	/// whose axis sits at <c>z = centerZ</c> and whose clamped belly centre sits at <c>y = offsetY</c>
	/// in the TankLabel's local space.
	/// </summary>
	public static Mesh GetOrCreateCurvedMesh(TankProfile profile, float centerZ, float offsetY) {
		MeshKey key = new(profile.InnerRadius, profile.OuterRadius, profile.ArcWidth, profile.Height, centerZ, offsetY);
		if (Cache.TryGetValue(key, out Mesh existing) && existing != null) {
			return existing;
		}

		Mesh mesh = BuildCurvedMesh(profile.InnerRadius, profile.OuterRadius, profile.ArcWidth, profile.Height, centerZ, offsetY);
		Cache[key] = mesh;
		return mesh;
	}

	/// <summary>
	/// Returns a compact, origin-centred curved label mesh used for the held/inventory <c>ItemTankLabel</c> kit
	/// and fallback rendering when no host tank is present.
	/// </summary>
	public static Mesh GetOrCreateKitPreviewMesh() {
		if (_kitPreviewMesh != null) return _kitPreviewMesh;
		TankProfile p = TankLabelGeometry.SmallTank;
		_kitPreviewMesh = BuildCurvedMesh(p.InnerRadius, p.OuterRadius, p.ArcWidth, p.Height, centerZ: -p.InnerRadius, offsetY: 0f);
		_kitPreviewMesh.name = "TankLabelKitPreviewMesh";
		return _kitPreviewMesh;
	}

	/// <summary>
	/// Destroys all cached procedural tank label meshes on <see cref="Assets.Scripts.Objects.Prefab.Clear"/>.
	/// </summary>
	internal static void ResetCache() {
		foreach (Mesh m in Cache.Values.Where(mesh => mesh != null)) {
			UnityEngine.Object.Destroy(m);
		}
		Cache.Clear();
		if (_kitPreviewMesh != null) {
			UnityEngine.Object.Destroy(_kitPreviewMesh);
			_kitPreviewMesh = null;
		}
	}

	private static Mesh BuildCurvedMesh(float rInner, float rOuter, float arcWidth, float faceHeight, float centerZ, float offsetY) {
		float rFace = rOuter + TankLabelGeometry.FaceProudOffset;

		float bezelHalfAngle = TankLabelGeometry.ComputeHalfAngleRad(rOuter, arcWidth + TankLabelGeometry.BezelMargin * 2f);
		float faceHalfAngle = TankLabelGeometry.ComputeHalfAngleRad(rFace, arcWidth);

		float bezelHalfH = faceHeight * 0.5f + TankLabelGeometry.BezelMargin;
		float faceHalfH = faceHeight * 0.5f;

		List<Vector3> verts = new(256);
		List<Vector3> norms = new(256);
		List<Vector2> uvs = new(256);
		List<int> casingTris = new(384);
		List<int> faceTris = new(ArcSegments * 6);

		// --- Submesh 0: Curved metallic backing plate ---
		// Outer curved surface (facing +Z outward)
		AddCurvedStrip(verts, norms, uvs, casingTris, rOuter, bezelHalfAngle, offsetY - bezelHalfH, offsetY + bezelHalfH, centerZ, inward: false);
		// Inner curved surface (facing -Z towards tank)
		AddCurvedStrip(verts, norms, uvs, casingTris, rInner, bezelHalfAngle, offsetY - bezelHalfH, offsetY + bezelHalfH, centerZ, inward: true);
		// Top & bottom curved rims
		AddHorizontalCap(verts, norms, uvs, casingTris, rInner, rOuter, bezelHalfAngle, offsetY + bezelHalfH, centerZ, isTop: true);
		AddHorizontalCap(verts, norms, uvs, casingTris, rInner, rOuter, bezelHalfAngle, offsetY - bezelHalfH, centerZ, isTop: false);
		// Left (+angle) & right (-angle) side end caps
		AddSideCap(verts, norms, uvs, casingTris, rInner, rOuter, +bezelHalfAngle, offsetY - bezelHalfH, offsetY + bezelHalfH, centerZ, isPositiveSide: true);
		AddSideCap(verts, norms, uvs, casingTris, rInner, rOuter, -bezelHalfAngle, offsetY - bezelHalfH, offsetY + bezelHalfH, centerZ, isPositiveSide: false);

		// --- Submesh 1: Curved front label face (proud of backing by 1.5 mm) ---
		AddCurvedStrip(verts, norms, uvs, faceTris, rFace, faceHalfAngle, offsetY - faceHalfH, offsetY + faceHalfH, centerZ, inward: false);

		Mesh mesh = new() {
			name = $"TankLabelMesh_r{Mathf.RoundToInt(rOuter * 1000f)}",
			subMeshCount = 2,
			hideFlags = HideFlags.HideAndDontSave
		};
		mesh.SetVertices(verts);
		mesh.SetNormals(norms);
		mesh.SetUVs(0, uvs);
		mesh.SetTriangles(casingTris, 0);
		mesh.SetTriangles(faceTris, 1);
		mesh.RecalculateBounds();
		return mesh;
	}

	private static void AddCurvedStrip(
		List<Vector3> verts,
		List<Vector3> norms,
		List<Vector2> uvs,
		List<int> tris,
		float radius,
		float halfAngle,
		float yBottom,
		float yTop,
		float centerZ,
		bool inward
	) {
		int baseIndex = verts.Count;
		for (int i = 0; i <= ArcSegments; i++) {
			float t = (float)i / ArcSegments;
			// Sweep angle from -halfAngle (viewer's right, u = 1) to +halfAngle (viewer's left, u = 0)
			// matching Signage's +Z front-face UV convention so text reads left-to-right.
			float angle = Mathf.Lerp(-halfAngle, halfAngle, t);
			TankLabelGeometry.EvaluateCylinderPoint(radius, angle, centerZ, out float x, out float z, out float nx, out float nz);

			Vector3 n = inward ? new Vector3(-nx, 0f, -nz) : new Vector3(nx, 0f, nz);
			float u = inward ? t : (1f - t);

			verts.Add(new Vector3(x, yBottom, z));
			norms.Add(n);
			uvs.Add(new Vector2(u, 0f));

			verts.Add(new Vector3(x, yTop, z));
			norms.Add(n);
			uvs.Add(new Vector2(u, 1f));
		}

		for (int i = 0; i < ArcSegments; i++) {
			int b0 = baseIndex + i * 2;
			int t0 = b0 + 1;
			int b1 = b0 + 2;
			int t1 = b0 + 3;

			if (!inward) {
				// Outward (+Z) clockwise winding when viewed from +Z
				tris.Add(b0);
				tris.Add(b1);
				tris.Add(t1);
				tris.Add(b0);
				tris.Add(t1);
				tris.Add(t0);
			} else {
				tris.Add(b0);
				tris.Add(t1);
				tris.Add(b1);
				tris.Add(b0);
				tris.Add(t0);
				tris.Add(t1);
			}
		}
	}

	private static void AddHorizontalCap(
		List<Vector3> verts,
		List<Vector3> norms,
		List<Vector2> uvs,
		List<int> tris,
		float rInner,
		float rOuter,
		float halfAngle,
		float y,
		float centerZ,
		bool isTop
	) {
		int baseIndex = verts.Count;
		Vector3 n = isTop ? Vector3.up : Vector3.down;

		for (int i = 0; i <= ArcSegments; i++) {
			float t = (float)i / ArcSegments;
			float angle = Mathf.Lerp(-halfAngle, halfAngle, t);
			TankLabelGeometry.EvaluateCylinderPoint(rInner, angle, centerZ, out float ix, out float iz, out _, out _);
			TankLabelGeometry.EvaluateCylinderPoint(rOuter, angle, centerZ, out float ox, out float oz, out _, out _);

			verts.Add(new Vector3(ix, y, iz));
			norms.Add(n);
			uvs.Add(new Vector2(t, 0f));

			verts.Add(new Vector3(ox, y, oz));
			norms.Add(n);
			uvs.Add(new Vector2(t, 1f));
		}

		for (int i = 0; i < ArcSegments; i++) {
			int in0 = baseIndex + i * 2;
			int out0 = in0 + 1;
			int in1 = in0 + 2;
			int out1 = in0 + 3;

			if (isTop) {
				tris.Add(in0);
				tris.Add(out0);
				tris.Add(out1);
				tris.Add(in0);
				tris.Add(out1);
				tris.Add(in1);
			} else {
				tris.Add(in0);
				tris.Add(out1);
				tris.Add(out0);
				tris.Add(in0);
				tris.Add(in1);
				tris.Add(out1);
			}
		}
	}

	private static void AddSideCap(
		List<Vector3> verts,
		List<Vector3> norms,
		List<Vector2> uvs,
		List<int> tris,
		float rInner,
		float rOuter,
		float angle,
		float yBottom,
		float yTop,
		float centerZ,
		bool isPositiveSide
	) {
		TankLabelGeometry.EvaluateCylinderPoint(rInner, angle, centerZ, out float ix, out float iz, out float nx, out float nz);
		TankLabelGeometry.EvaluateCylinderPoint(rOuter, angle, centerZ, out float ox, out float oz, out _, out _);

		// Tangent normal along the arc edge
		Vector3 n = isPositiveSide ? new Vector3(nz, 0f, -nx) : new Vector3(-nz, 0f, nx);
		int b = verts.Count;

		verts.Add(new Vector3(ix, yBottom, iz));
		verts.Add(new Vector3(ox, yBottom, oz));
		verts.Add(new Vector3(ox, yTop, oz));
		verts.Add(new Vector3(ix, yTop, iz));

		for (int i = 0; i < 4; i++) norms.Add(n);
		uvs.Add(new Vector2(0f, 0f));
		uvs.Add(new Vector2(1f, 0f));
		uvs.Add(new Vector2(1f, 1f));
		uvs.Add(new Vector2(0f, 1f));

		if (isPositiveSide) {
			tris.Add(b);
			tris.Add(b + 2);
			tris.Add(b + 1);
			tris.Add(b);
			tris.Add(b + 3);
			tris.Add(b + 2);
		} else {
			tris.Add(b);
			tris.Add(b + 1);
			tris.Add(b + 2);
			tris.Add(b);
			tris.Add(b + 2);
			tris.Add(b + 3);
		}
	}
}
