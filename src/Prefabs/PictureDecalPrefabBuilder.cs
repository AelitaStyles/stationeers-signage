// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Signage.Pictures;
using Signage.Utilities;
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
	/// Builds and registers the Flush Wall Decal kit and its 1x1 and 2x1 variants.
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
			picKit.Constructables.Add(decal);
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
	}

	private static PictureFrame CreateFlushDecalPrefab(PictureFrame source, string prefabName, string displayName) {
		GameObject go = Object.Instantiate(source.gameObject, Prefab.PrefabsGameObject.transform);
		go.name = prefabName;

		PictureFrame pf = go.GetComponent<PictureFrame>();
		pf.PrefabName = prefabName;
		pf.PrefabHash = Animator.StringToHash(prefabName);
		pf.CustomName = displayName;
		pf.Orientation = FrameOrientation.Landscape;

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
				Bounds localBounds = PrefabUtility.TransformBounds(srcMr.transform, go.transform, srcMf.sharedMesh.bounds);
				facingNegZ = Mathf.Abs(localBounds.min.z) > Mathf.Abs(localBounds.max.z);
				float decalZ = facingNegZ ? -DecalSurfaceOffset : DecalSurfaceOffset;
				localCenter = new Vector3(localBounds.center.x, localBounds.center.y, decalZ);
			}
		}

		PrefabUtility.StripMeshComponents(go);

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
		PrefabUtility.ClearVanillaBuildStateVisuals(pf, quadMr);
		PrefabUtility.RebuildThingRenderers(pf, quadMr, backMr);

		Prefab.RegisterExisting(pf);
		PrefabUtility.RegisterSourcePrefab(pf);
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

	private static Material CreateCutoutDecalMaterial(Material sourcePicMat) {
		Material mat = sourcePicMat != null
			? new Material(sourcePicMat)
			: CreateStandardMaterial();
		if (mat == null) return null;

		mat.color = Color.white;
		mat.mainTexture = null;
		// Standard Cutout mode renders in the deferred G-buffer so decals receive room lighting while discarding transparent pixels
		mat.SetFloat("_Mode", 1f);
		mat.SetFloat("_Cutoff", 0.35f);
		mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
		mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
		mat.SetInt("_ZWrite", 1);
		mat.EnableKeyword("_ALPHATEST_ON");
		mat.DisableKeyword("_ALPHABLEND_ON");
		mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
		mat.renderQueue = 2450;
		mat.SetFloat("_Glossiness", 0.15f);
		mat.SetFloat("_Metallic", 0f);
		TextureUtility.ClearEmission(mat);
		return mat;
	}

	private static Material CreateStandardMaterial() {
		Shader shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
		return shader != null ? new Material(shader) : null;
	}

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
}
