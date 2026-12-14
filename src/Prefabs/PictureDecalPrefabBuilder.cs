// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Pictures;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Enhances vanilla PictureFrame prefabs (attaching PictureFrameController and stripping corner buttons)
/// and registers the auto-sizing flush-mounted Picture Decal prefab.
/// </summary>
internal static class PictureDecalPrefabBuilder {
	// Wall outer cladding sits at +/-0.130 m from the BigGrid plane (matching TapePrefabBuilder.TapeSurfaceOffset = 0.131f).
	// Front quad sits at 0.1315 m (+1.5 mm) and backing quad 0.5 mm behind it at 0.1310 m (+1.0 mm).
	private const float DecalSurfaceOffset = 0.1315f;

	/// <summary>
	/// Enhances vanilla PictureFrame prefabs and registers the auto-sizing Picture Decal on <c>ItemKitPictureFrame</c>.
	/// </summary>
	public static void BuildAll() {
		MultiConstructor picKit = Prefab.Find<MultiConstructor>(PrefabRegistry.KitPictureFrame);
		if (picKit == null) {
			SignagePlugin.Log?.LogWarning("ItemKitPictureFrame not found; skipping picture decal setup.");
			return;
		}

		PictureFrame landscapeSmall = null;
		PictureFrame portraitSmall = null;
		HashSet<PictureFrame> processed = new();

		if (picKit.Constructables != null) {
			for (int i = 0; i < picKit.Constructables.Count; i++) {
				if (picKit.Constructables[i] is PictureFrame pf) {
					PictureFrame registered = Prefab.Find<PictureFrame>(pf.PrefabHash) ?? pf;
					EnhancePictureFrame(registered);
					picKit.Constructables[i] = registered;
					processed.Add(registered);

					if (landscapeSmall == null && registered.Orientation == FrameOrientation.Landscape) landscapeSmall = registered;
					if (portraitSmall == null && registered.Orientation == FrameOrientation.Portrait) portraitSmall = registered;
				}
			}
		}

		foreach (Thing t in Prefab.AllPrefabs) {
			if (t is PictureFrame pf && !processed.Contains(pf)) {
				EnhancePictureFrame(pf);
				processed.Add(pf);
			}
		}

		PictureFrame decalBase = landscapeSmall ?? portraitSmall;
		if (decalBase == null) return;

		PictureFrame decal = CreateFlushDecalPrefab(decalBase, "StructurePictureDecal", "Picture Decal");
		if (decal != null) {
			PrefabRegistryHelper.AttachConstructable(picKit, decal);
			processed.Add(decal);
		}

		BuiltinPictureRegistry.Initialize(processed);
		picKit.CustomName = "Kit (Picture Frame)";
	}

	private static void EnhancePictureFrame(PictureFrame pf) {
		if (pf.GetComponent<PictureFrameController>() == null) {
			pf.gameObject.AddComponent<PictureFrameController>();
		}
		RemoveCornerButtons(pf);
		StripCornerArrowMeshes(pf);
	}

	private static PictureFrame CreateFlushDecalPrefab(PictureFrame source, string prefabName, string displayName) {
		PictureFrame pf = PrefabCloneHelper.CloneDormant(source, prefabName, clone => {
			clone.CustomName = displayName;
			clone.Orientation = FrameOrientation.Landscape;
		});
		if (pf == null) return null;
		GameObject go = pf.gameObject;

		PictureFrameController controller = go.GetComponent<PictureFrameController>() ?? go.AddComponent<PictureFrameController>();
		controller.IsDecal = true;
		controller.DecalScale = 1f;

		Vector3 localCenter = new(0f, 0f, 0.128f);
		bool facingNegZ = false;
		Material sourcePicMat = null;

		MeshRenderer srcMr = go.GetComponentInChildren<MeshRenderer>(true);
		if (srcMr != null) {
			if (srcMr.sharedMaterials != null && srcMr.sharedMaterials.Length > 1 && srcMr.sharedMaterials[1] != null) {
				sourcePicMat = srcMr.sharedMaterials[1];
			}
			MeshFilter srcMf = srcMr.GetComponent<MeshFilter>();
			if (srcMf != null && srcMf.sharedMesh != null) {
				Bounds localBounds = PrefabRegistryHelper.TransformBounds(srcMr.transform, go.transform, srcMf.sharedMesh.bounds);
				facingNegZ = Mathf.Abs(localBounds.min.z) > Mathf.Abs(localBounds.max.z);
				float decalZ = facingNegZ ? -DecalSurfaceOffset : DecalSurfaceOffset;
				localCenter = new Vector3(localBounds.center.x, localBounds.center.y, decalZ);
			}
		}

		PrefabRegistryHelper.StripMeshComponents(go);

		GameObject quadGo = new GameObject("FlushDecalQuad");
		quadGo.layer = go.layer;
		quadGo.transform.SetParent(go.transform, false);
		quadGo.transform.localPosition = localCenter;
		quadGo.transform.localScale = new Vector3(DecalVisuals.BaseDecalSize, DecalVisuals.BaseDecalSize, 1f);
		quadGo.AddComponent<MeshFilter>().sharedMesh = CreateQuad(1f, 1f, flipNormal: facingNegZ);

		MeshRenderer quadMr = quadGo.AddComponent<MeshRenderer>();
		Material decalMat = CreateCutoutDecalMaterial(sourcePicMat);
		if (decalMat != null) {
			// Two slots satisfy vanilla PictureFrame.Awake's Renderers[0].Materials[1] lookup
			quadMr.sharedMaterials = new[] { decalMat, decalMat };
		}
		controller.DecalRenderer = quadMr;

		GameObject backGo = new GameObject("FlushDecalBack");
		backGo.layer = go.layer;
		backGo.transform.SetParent(quadGo.transform, false);
		backGo.transform.localPosition = new Vector3(0f, 0f, facingNegZ ? 0.0005f : -0.0005f);
		backGo.transform.localScale = Vector3.one;
		backGo.AddComponent<MeshFilter>().sharedMesh = CreateQuad(1f, 1f, flipNormal: !facingNegZ);
		MeshRenderer backMr = backGo.AddComponent<MeshRenderer>();
		Material backMat = CreateCutoutDecalMaterial(sourcePicMat);
		if (backMat != null) {
			backMat.name = "SignageDecalBacking";
			backMat.color = new Color(0.92f, 0.92f, 0.92f, 1f);
			backMr.sharedMaterial = backMat;
		}
		controller.DecalBackRenderer = backMr;
		RemoveCornerButtons(pf);

		Vector3 colSize = new(DecalVisuals.BaseDecalSize, DecalVisuals.BaseDecalSize, 0.02f);
		BoxCollider col = go.GetComponent<BoxCollider>() ?? go.GetComponentInChildren<BoxCollider>(true);
		if (col != null) {
			col.center = localCenter;
			col.size = colSize;
		}
		pf.Bounds = new Bounds(localCenter, colSize);

		pf.Blueprint = null;
		pf.PaintableMaterial = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(pf, quadMr);
		PrefabRegistryHelper.RebuildThingRenderers(pf, quadMr, backMr);

		PrefabRegistryHelper.RegisterStructurePrefab(pf);
		return pf;
	}

	private static Mesh CreateQuad(float width, float height, bool flipNormal) {
		float hw = width * 0.5f;
		float hh = height * 0.5f;

		Mesh mesh = new Mesh {
			name = $"SignageQuad_{width:0.##}x{height:0.##}",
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
		return mesh;
	}

	private static Material CreateCutoutDecalMaterial(Material sourcePicMat) =>
		Stationeers.PrefabKit.PrefabMaterialHelper.CreateCutoutDecalMaterial(sourcePicMat);

	private static void RemoveCornerButtons(PictureFrame pf) {
		if (pf == null) return;

		HashSet<Collider> removedColliders = new();
		StripCornerInteractables(pf.Interactables, removedColliders);

		if (pf.BuildStates != null) {
			foreach (BuildState bs in pf.BuildStates) {
				if (bs == null) continue;
				StripCornerInteractables(bs.Interactables, removedColliders);
				if (bs.Colliders != null && removedColliders.Count > 0) {
					for (int i = bs.Colliders.Count - 1; i >= 0; i--) {
						if (removedColliders.Contains(bs.Colliders[i])) {
							bs.Colliders.RemoveAt(i);
						}
					}
				}
			}
		}

		foreach (Collider col in removedColliders) {
			if (col == null) continue;
			col.enabled = false;
			if (col.gameObject != pf.gameObject && col.GetComponent<MeshRenderer>() == null) {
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

	/// <summary>
	/// Replaces vanilla PictureFrame meshes (which have <c>isReadable == false</c>) with arrow-stripped
	/// versions from <see cref="SignageAssetBundle"/> and switches off vanilla GPU batch DrawData so the
	/// cleaned mesh renders directly.
	/// </summary>
	private static void StripCornerArrowMeshes(PictureFrame pf) {
		if (pf == null || GameManager.IsBatchMode) return;

		AssetBundle bundle = SignageAssetBundle.Load();
		if (bundle == null) return;

		MeshFilter[] filters = pf.GetComponentsInChildren<MeshFilter>(includeInactive: true);
		for (int i = 0; i < filters.Length; i++) {
			MeshFilter mf = filters[i];
			Mesh src = mf != null ? mf.sharedMesh : null;
			if (src == null || src.subMeshCount < 2) continue;

			string baseName = !string.IsNullOrEmpty(src.name) ? src.name : pf.PrefabName;
			if (string.IsNullOrEmpty(baseName)) continue;

			string assetPath = $"assets/pictureframes/{baseName.ToLowerInvariant()}_noarrows.obj";
			Mesh replacement = bundle.LoadAsset<Mesh>(assetPath)
				?? bundle.LoadAsset<Mesh>($"{baseName}_NoArrows");
			if (replacement == null || replacement.subMeshCount < 2) continue;

			mf.sharedMesh = replacement;

			MeshRenderer mr = mf.GetComponent<MeshRenderer>();
			if (mr != null) {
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
	}
}
