// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Strips vanilla corner arrow buttons and arrow meshes from PictureFrame prefabs,
/// and builds flush decal quad geometry.
/// </summary>
internal static class PictureFrameCleaner {
	/// <summary>
	/// Removes vanilla Button1/Button2 corner interactables and disables their orphan colliders.
	/// </summary>
	public static void RemoveCornerButtons(PictureFrame pf) {
		if (pf == null) return;

		HashSet<Collider> removedColliders = new();
		StripCornerInteractables(pf.Interactables, removedColliders);
		StripBuildStateCornerButtons(pf.BuildStates, removedColliders);
		DisableRemovedColliders(pf.gameObject, removedColliders);
	}

	/// <summary>
	/// Replaces vanilla PictureFrame meshes (which have <c>isReadable == false</c>) with arrow-stripped
	/// versions from <see cref="SignageAssets"/> and switches off vanilla GPU batch DrawData so the
	/// cleaned mesh renders directly.
	/// </summary>
	public static void StripCornerArrowMeshes(PictureFrame pf) {
		if (pf == null || GameManager.IsBatchMode) return;

		foreach (MeshFilter mf in pf.GetComponentsInChildren<MeshFilter>(includeInactive: true)) {
			TryReplaceArrowMesh(pf, mf);
		}
	}

	/// <summary>Creates a unit quad mesh facing +Z or -Z with matching UVs.</summary>
	public static Mesh CreateQuad(float width, float height, bool flipNormal) {
		float hw = width * 0.5f;
		float hh = height * 0.5f;

		Mesh mesh = new Mesh {
			name = $"SignageQuad_{width:0.##}x{height:0.##}",
			hideFlags = HideFlags.HideAndDontSave,
			vertices = new[] {
				new Vector3(-hw, -hh, 0f),
				new Vector3( hw, -hh, 0f),
				new Vector3( hw,  hh, 0f),
				new Vector3(-hw,  hh, 0f)
			},
			normals = flipNormal
				? new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back }
				: new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward },
			uv = flipNormal
				? new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) }
				: new[] { new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) },
			triangles = flipNormal
				? new[] { 0, 2, 1, 0, 3, 2 }
				: new[] { 0, 1, 2, 0, 2, 3 }
		};
		mesh.RecalculateBounds();
		return PrefabRegistry.TrackGeneratedAsset(mesh);
	}

	private static void StripBuildStateCornerButtons(List<BuildState> buildStates, HashSet<Collider> removedColliders) {
		if (buildStates == null) return;
		foreach (BuildState bs in buildStates) {
			if (bs == null) continue;
			StripCornerInteractables(bs.Interactables, removedColliders);
			RemoveMatchingColliders(bs.Colliders, removedColliders);
		}
	}

	private static void RemoveMatchingColliders(List<Collider> colliders, HashSet<Collider> removed) {
		if (colliders == null || removed.Count == 0) return;
		for (int i = colliders.Count - 1; i >= 0; i--) {
			if (removed.Contains(colliders[i])) {
				colliders.RemoveAt(i);
			}
		}
	}

	private static void DisableRemovedColliders(GameObject root, HashSet<Collider> removedColliders) {
		foreach (Collider col in removedColliders) {
			if (col == null) continue;
			col.enabled = false;
			if (col.gameObject != root && col.GetComponent<MeshRenderer>() == null) {
				col.gameObject.SetActive(false);
			}
		}
	}

	private static void StripCornerInteractables(List<Interactable> list, HashSet<Collider> removedColliders) {
		if (list == null) return;
		for (int i = list.Count - 1; i >= 0; i--) {
			Interactable inter = list[i];
			if (inter != null && (inter.Action == InteractableType.Button1 || inter.Action == InteractableType.Button2)) {
				if (inter.Collider != null) removedColliders.Add(inter.Collider);
				list.RemoveAt(i);
			}
		}
	}

	private static void TryReplaceArrowMesh(PictureFrame pf, MeshFilter mf) {
		Mesh src = mf != null ? mf.sharedMesh : null;
		if (src == null || src.subMeshCount < 2) return;

		string baseName = !string.IsNullOrEmpty(src.name) ? src.name : pf.PrefabName;
		if (string.IsNullOrEmpty(baseName)) return;

		Mesh replacement = SignageAssets.LoadMesh(
			$"pictureframes/{baseName}_NoArrows",
			$"{baseName}_NoArrows"
		);
		if (replacement == null || replacement.subMeshCount < 2) return;

		mf.sharedMesh = replacement;
		MeshRenderer mr = mf.GetComponent<MeshRenderer>();
		if (mr == null) return;

		mr.enabled = true;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(
			pf,
			mr,
			preserveLinkedObjects: true,
			visualizerOnAllStates: true,
			clearBlueprint: false
		);
		PrefabRegistryHelper.RebuildThingRenderers(pf, mr);
		PrefabRegistryHelper.EnsureRendererPropertyDictionaries(pf);
	}
}
