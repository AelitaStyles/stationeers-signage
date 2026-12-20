// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.TankLabels;

/// <summary>
/// Sibling component attached to <c>StructureTankLabel</c> that detects the host cylindrical tank,
/// fits the procedural curved arc plate to hug the tank's outer shell, and keeps collider/selection bounds aligned.
/// </summary>
public sealed class TankLabel : MonoBehaviour {
	private const float MaxTankSearchDistance = 2.6f;

	/// <summary>Child transform holding the curved label MeshFilter and MeshRenderer.</summary>
	public Transform VisualRoot;

	/// <summary>MeshFilter receiving the fitted curved arc mesh.</summary>
	public MeshFilter LabelFilter;

	/// <summary>MeshRenderer displaying Submesh 0 (metallic backing) and Submesh 1 (strip-label face).</summary>
	public MeshRenderer LabelRenderer;

	private BoxCollider _boxCollider;
	private Sign _ownerSign;
	private bool _fittedOnce;

	/// <summary>
	/// Returns true when <paramref name="structure"/> is a supported cylindrical storage or inline tank.
	/// </summary>
	public static bool IsSupportedTank(Structure structure) {
		if (structure == null || structure.IsCursor || structure.BeingDestroyed) return false;
		if (structure is Tank || structure is StructureInLineTank) return true;
		return false;
	}

	/// <summary>
	/// Snaps a world-space radial vector to the nearest horizontal cardinal direction relative to
	/// <paramref name="tankUp"/> so Tank Labels align cleanly to the 4 cardinal sides (N/S/E/W).
	/// </summary>
	public static Vector3 SnapCardinalOutward(Transform tankTransform, Vector3 worldPoint) {
		if (tankTransform == null) return Vector3.forward;
		Vector3 local = tankTransform.InverseTransformPoint(worldPoint);
		float ax = Mathf.Abs(local.x);
		float az = Mathf.Abs(local.z);
		Vector3 localDir;
		if (ax >= az) {
			localDir = local.x >= 0f ? Vector3.right : Vector3.left;
		} else {
			localDir = local.z >= 0f ? Vector3.forward : Vector3.back;
		}
		return tankTransform.TransformDirection(localDir).normalized;
	}

	/// <summary>
	/// Searches behind <paramref name="labelTransform"/> (along <c>-forward</c>) for an adjacent supported tank.
	/// </summary>
	public static Structure TryFindHostTank(Transform labelTransform) {
		if (labelTransform == null) return null;

		Vector3 pos = labelTransform.position;
		Vector3 forward = labelTransform.forward;
		Vector3 back = -forward;

		Structure hit = TryFindTankBySphereCast(pos, forward, back);
		return hit != null ? hit : TryFindTankByOverlap(labelTransform, pos, back);
	}

	private static Structure TryFindTankBySphereCast(Vector3 pos, Vector3 forward, Vector3 back) {
		// Primary: short sphere-cast backwards from just in front of the label cell
		Vector3 rayOrigin = pos + forward * 0.25f;
		RaycastHit[] hits = Physics.SphereCastAll(rayOrigin, 0.22f, back, 1.35f, ~0, QueryTriggerInteraction.Collide);
		Structure best = null;
		float bestDist = float.MaxValue;
		for (int i = 0; i < hits.Length; i++) {
			Structure candidate = hits[i].collider != null ? hits[i].collider.GetComponentInParent<Structure>() : null;
			if (!IsSupportedTank(candidate) || hits[i].distance >= bestDist) continue;
			bestDist = hits[i].distance;
			best = candidate;
		}
		return best;
	}

	private static Structure TryFindTankByOverlap(Transform labelTransform, Vector3 pos, Vector3 back) {
		// Fallback: overlap check behind the label (covers load-time and recessed colliders)
		Vector3 probeCenter = pos + back * 0.9f;
		Collider[] overlaps = Physics.OverlapSphere(probeCenter, 1.25f, ~0, QueryTriggerInteraction.Collide);
		Structure best = null;
		float bestScore = float.MaxValue;
		for (int i = 0; i < overlaps.Length; i++) {
			Structure candidate = overlaps[i] != null ? overlaps[i].GetComponentInParent<Structure>() : null;
			if (!IsSupportedTank(candidate)) continue;

			if (TryScoreOverlapCandidate(labelTransform, pos, back, candidate, out float dist) && dist < bestScore) {
				bestScore = dist;
				best = candidate;
			}
		}
		return best;
	}

	private static bool TryScoreOverlapCandidate(Transform labelTransform, Vector3 pos, Vector3 back, Structure candidate, out float dist) {
		dist = float.MaxValue;
		Transform tankTf = candidate.ThingTransform != null ? candidate.ThingTransform : candidate.transform;
		Vector3 toTank = tankTf.position - pos;
		// Tank must lie behind the label and be roughly upright relative to the label
		if (Vector3.Dot(toTank, back) <= 0.05f) return false;
		if (Mathf.Abs(Vector3.Dot(tankTf.up, labelTransform.up)) < 0.85f) return false;

		dist = toTank.magnitude;
		return dist <= MaxTankSearchDistance;
	}

	private void Awake() {
		_ownerSign = GetComponent<Sign>();
		_boxCollider = ComponentLookup.FindBoxCollider(this);
	}

	private void Start() {
		if (!_fittedOnce && _ownerSign != null && !_ownerSign.IsCursor) {
			FitToTank(null);
		}
	}

	/// <summary>
	/// Fits this TankLabel's curved arc mesh and collider to <paramref name="hostTank"/>
	/// (or discovers the adjacent tank automatically when <paramref name="hostTank"/> is null).
	/// Falls back gracefully to the default Small Tank curvature if no tank is present.
	/// </summary>
	public bool FitToTank(Structure hostTank) {
		EnsureComponents();

		Structure tank = IsSupportedTank(hostTank) ? hostTank : TryFindHostTank(transform);
		if (tank == null) {
			ApplyFallbackMesh();
			return false;
		}

		Transform tankTf = tank.ThingTransform != null ? tank.ThingTransform : tank.transform;
		TankProfile profile = ResolveTankProfile(tank);

		Vector3 localInTank = tankTf.InverseTransformPoint(transform.position);
		float clampedBellyY = TankLabelGeometry.ClampBellyY(localInTank.y, profile);
		Vector3 axisPointWorld = tankTf.TransformPoint(new Vector3(0f, clampedBellyY, 0f));
		Vector3 axisInLabel = transform.InverseTransformPoint(axisPointWorld);

		SetVisualRootOffset(new Vector3(axisInLabel.x, 0f, 0f));
		Mesh curved = TankLabelMeshBuilder.GetOrCreateCurvedMesh(profile, axisInLabel.z, axisInLabel.y);
		ApplyFittedMesh(curved, VisualRoot != null ? VisualRoot.localPosition : Vector3.zero);
		_fittedOnce = true;
		return true;
	}

	private void EnsureComponents() {
		if (_ownerSign == null) _ownerSign = GetComponent<Sign>();
		if (_boxCollider == null) _boxCollider = ComponentLookup.FindBoxCollider(this);
	}

	private void SetVisualRootOffset(Vector3 localPos) {
		if (VisualRoot == null) return;
		VisualRoot.localPosition = localPos;
		VisualRoot.localRotation = Quaternion.identity;
		VisualRoot.localScale = Vector3.one;
	}

	private void ApplyFittedMesh(Mesh mesh, Vector3 visualOffset) {
		if (LabelFilter != null) {
			LabelFilter.sharedMesh = mesh;
		}
		UpdateBoundsAndCollider(mesh, visualOffset);
	}

	private void ApplyFallbackMesh() {
		SetVisualRootOffset(Vector3.zero);
		ApplyFittedMesh(TankLabelMeshBuilder.GetOrCreateKitPreviewMesh(), Vector3.zero);
	}

	private void UpdateBoundsAndCollider(Mesh mesh, Vector3 visualOffset) {
		if (mesh == null) return;
		Bounds b = mesh.bounds;
		Vector3 center = b.center + visualOffset;
		Vector3 size = new(
			Mathf.Max(b.size.x, 0.16f),
			Mathf.Max(b.size.y, 0.12f),
			Mathf.Max(b.size.z, 0.04f)
		);

		if (_boxCollider != null) {
			_boxCollider.center = center;
			_boxCollider.size = size;
		}
		if (_ownerSign != null) {
			_ownerSign.Bounds = new Bounds(center, size);
		}
	}

	private static TankProfile ResolveTankProfile(Structure tank) {
		// Fast path: known vanilla tank prefabs use exact measured cylinder profiles
		string name = tank.PrefabName;
		if (IsKnownVanillaTankName(name)) {
			return TankLabelGeometry.ResolveProfile(name);
		}

		MeasureTankBounds(tank, out float maxR, out float minY, out float maxY);
		return TankLabelGeometry.ResolveProfile(
			name,
			measuredRadius: maxR,
			measuredMinY: minY < maxY ? minY : 0f,
			measuredMaxY: minY < maxY ? maxY : 0f
		);
	}

	private static bool IsKnownVanillaTankName(string name) =>
		!string.IsNullOrEmpty(name)
		&& name.IndexOf("Tank", System.StringComparison.OrdinalIgnoreCase) >= 0
		&& (name.IndexOf("Small", System.StringComparison.OrdinalIgnoreCase) >= 0
			|| name.IndexOf("Big", System.StringComparison.OrdinalIgnoreCase) >= 0);

	private static void MeasureTankBounds(Structure tank, out float maxR, out float minY, out float maxY) {
		Transform tankTf = tank.ThingTransform != null ? tank.ThingTransform : tank.transform;
		maxR = 0f;
		minY = float.MaxValue;
		maxY = float.MinValue;

		MeshFilter[] filters = tank.GetComponentsInChildren<MeshFilter>(includeInactive: false);
		for (int i = 0; i < filters.Length; i++) {
			MeshFilter mf = filters[i];
			if (mf == null || mf.sharedMesh == null || mf.GetComponent<Renderer>() == null) continue;
			AccumulateFilterBounds(mf, tankTf, ref maxR, ref minY, ref maxY);
		}
	}

	private static void AccumulateFilterBounds(MeshFilter mf, Transform tankTf, ref float maxR, ref float minY, ref float maxY) {
		Bounds mb = mf.sharedMesh.bounds;
		for (int corner = 0; corner < 8; corner++) {
			Vector3 sign = new(
				(corner & 1) != 0 ? 1f : -1f,
				(corner & 2) != 0 ? 1f : -1f,
				(corner & 4) != 0 ? 1f : -1f
			);
			Vector3 inTank = tankTf.InverseTransformPoint(mf.transform.TransformPoint(mb.center + Vector3.Scale(mb.extents, sign)));
			float r = Mathf.Max(Mathf.Abs(inTank.x), Mathf.Abs(inTank.z));
			if (r > maxR) maxR = r;
			if (inTank.y < minY) minY = inTank.y;
			if (inTank.y > maxY) maxY = inTank.y;
		}
	}
}
