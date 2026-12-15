// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Signs;
using Signage.TankLabels;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Builds and registers the standalone <c>ItemTankLabel</c> kit and <c>StructureTankLabel</c>
/// curved strip-label structure for cylindrical Stationeers tanks.
/// </summary>
internal static class TankLabelPrefabBuilder {
	public const string StructureName = "StructureTankLabel";

	private static Material _casingMaterial;
	private static Material _kitLabelMaterial;
	private static Texture2D _kitPreviewTexture;

	/// <summary>
	/// Destroys cached Tank Label materials and preview texture on <see cref="Prefab.Clear"/>.
	/// </summary>
	internal static void Reset() {
		if (_casingMaterial != null) {
			Object.Destroy(_casingMaterial);
			_casingMaterial = null;
		}
		if (_kitLabelMaterial != null) {
			Object.Destroy(_kitLabelMaterial);
			_kitLabelMaterial = null;
		}
		if (_kitPreviewTexture != null) {
			Object.Destroy(_kitPreviewTexture);
			_kitPreviewTexture = null;
		}
	}

	/// <summary>
	/// Clones <c>ItemPipeLabel</c> and <c>StructureSign1x1</c> to register <c>ItemTankLabel</c>
	/// and <c>StructureTankLabel</c> with Signage's strip-label controller and procedural curved mesh.
	/// </summary>
	public static void BuildAll() {
		Constructor basePipeLabelKit = Prefab.Find<Constructor>("ItemPipeLabel");
		Sign baseSign1x1 = Prefab.Find<Sign>("StructureSign1x1");
		if (basePipeLabelKit == null || baseSign1x1 == null) {
			SignagePlugin.Log?.LogWarning("ItemPipeLabel or StructureSign1x1 not found; skipping Tank Label registration.");
			return;
		}

		// Extract label face material from StructureSign1x1; build a clean gunmetal metallic casing material
		// (StructureSign1x1's casing uses the colours.png swatch atlas, which does not suit [0..1] UVs).
		Material[] sourceMats = baseSign1x1.MeshRenderer != null ? baseSign1x1.MeshRenderer.sharedMaterials : null;
		if (sourceMats == null || sourceMats.Length == 0) {
			SignagePlugin.Log?.LogWarning("StructureSign1x1 has no materials; skipping Tank Label registration.");
			return;
		}
		int labelIdx = baseSign1x1.materialLabelIndex >= 0 && baseSign1x1.materialLabelIndex < sourceMats.Length
			? baseSign1x1.materialLabelIndex
			: 0;

		Shader std = Shader.Find("Standard") ?? sourceMats[labelIdx].shader;
		_casingMaterial = new Material(std) {
			name = "TankLabelCasingMat",
			color = new Color(0.24f, 0.26f, 0.29f, 1f)
		};
		_casingMaterial.SetFloat("_Metallic", 0.55f);
		_casingMaterial.SetFloat("_Glossiness", 0.45f);

		_kitLabelMaterial = new Material(sourceMats[labelIdx]) {
			name = "TankLabelPreviewMat",
			color = Color.white
		};
		if (!GameManager.IsBatchMode) {
			_kitPreviewTexture = BuildKitPreviewTexture();
			_kitLabelMaterial.mainTexture = _kitPreviewTexture;
		}

		Material[] tankLabelMats = { _casingMaterial, _kitLabelMaterial };

		Constructor kit = PrefabCloneHelper.CloneDormant(basePipeLabelKit, PrefabRegistry.KitTankLabel, clone => {
			clone.CustomName = "Tank Label";
			clone.MaxQuantity = 20;
		});
		if (kit == null) return;

		Mesh previewMesh = TankLabelMeshBuilder.GetOrCreateKitPreviewMesh();

		// Dress kit item mesh with the curved label preview
		PrefabRegistryHelper.StripMeshComponents(kit.gameObject);
		GameObject kitVisual = new("TankLabelKitMesh");
		kitVisual.transform.SetParent(kit.transform, false);
		kitVisual.transform.localScale = Vector3.one * 0.45f;
		kitVisual.AddComponent<MeshFilter>().sharedMesh = previewMesh;
		MeshRenderer kitMr = kitVisual.AddComponent<MeshRenderer>();
		kitMr.sharedMaterials = tankLabelMats;
		PrefabRegistryHelper.RebuildThingRenderers(kit, kitMr);

		BoxCollider kitCol = kit.GetComponent<BoxCollider>();
		if (kitCol != null) {
			Bounds kb = previewMesh.bounds;
			kitCol.center = kb.center * 0.45f;
			kitCol.size = kb.size * 0.45f + Vector3.one * 0.02f;
		}

		if (!GameManager.IsBatchMode) {
			PrefabThumbnailRenderer.AssignRenderedThumbnail(
				kit,
				new Vector3(0.45f, 0.30f, 0.85f).normalized,
				padRatio: 0.12f
			);
		}

		SmallGrid cableRef = Prefab.Find<SmallGrid>("StructureCableStraight");
		int nonBlockingLayer = cableRef != null ? cableRef.gameObject.layer : baseSign1x1.gameObject.layer;

		Sign structure = PrefabCloneHelper.CloneDormant(baseSign1x1, StructureName, clone => {
			clone.gameObject.layer = nonBlockingLayer;
			SignController inherited = clone.GetComponent<SignController>();
			if (inherited != null) {
				Object.DestroyImmediate(inherited);
			}
			clone.CustomName = "Tank Label";
			clone.SmallCollisionType = 0; // Non-blocking on SmallGrid so labels sit snugly around tank perimeters
			clone.PlacementType = PlacementSnap.Grid;
			clone.RotationAxis = RotationAxis.All;
			clone.AllowedRotations = AllowedRotations.All;
			clone.textTextureWidth = 1;
			clone.textTextureHeight = 1;
			if (clone.BuildStates != null && clone.BuildStates.Count > 0 && clone.BuildStates[0]?.Tool != null) {
				clone.BuildStates[0].Tool.ToolEntry = kit;
				clone.BuildStates[0].Tool.EntryQuantity = 1;
			}
		});
		if (structure == null) return;

		GameObject go = structure.gameObject;
		PrefabRegistryHelper.StripMeshComponents(go);

		GameObject visualRoot = new("TankLabelVisual");
		visualRoot.layer = nonBlockingLayer;
		visualRoot.transform.SetParent(go.transform, false);
		MeshFilter mf = visualRoot.AddComponent<MeshFilter>();
		mf.sharedMesh = previewMesh;
		MeshRenderer mr = visualRoot.AddComponent<MeshRenderer>();
		mr.sharedMaterials = tankLabelMats;

		structure.MeshRenderer = mr;
		structure.materialLabelIndex = 1;

		Bounds meshBounds = previewMesh.bounds;
		Vector3 colSize = new(
			Mathf.Max(meshBounds.size.x, 0.16f),
			Mathf.Max(meshBounds.size.y, 0.12f),
			Mathf.Max(meshBounds.size.z, 0.04f)
		);
		BoxCollider col = go.GetComponent<BoxCollider>() ?? go.GetComponentInChildren<BoxCollider>(true);
		if (col != null) {
			col.gameObject.layer = nonBlockingLayer;
			col.center = meshBounds.center;
			col.size = colSize;
			col.isTrigger = true;
		}
		structure.Bounds = new Bounds(meshBounds.center, colSize);

		TankLabel tankLabel = go.AddComponent<TankLabel>();
		tankLabel.VisualRoot = visualRoot.transform;
		tankLabel.LabelFilter = mf;
		tankLabel.LabelRenderer = mr;

		SignController controller = go.AddComponent<SignController>();
		controller.LayoutMode = SignLayoutMode.StripLabel;
		controller.MountMode = SignMountMode.Flat;
		controller.LightingMode = SignLightingMode.Standard;

		structure.Blueprint = null;
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(structure, mr);
		PrefabRegistryHelper.RebuildThingRenderers(structure, mr);

		if (kit.Thumbnail != null) {
			structure.Thumbnail = kit.Thumbnail;
		}

		kit.BuildStructure = structure;
		PrefabRegistryHelper.RegisterStructurePrefab(structure);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(kit, MachineTier.TierOne, kit.Thumbnail);
	}

	/// <summary>
	/// Renders a clean light-slate strip-label preview texture with an industrial orange header band
	/// for the held <c>ItemTankLabel</c> kit and its Stationpedia/inventory thumbnail.
	/// </summary>
	private static Texture2D BuildKitPreviewTexture() {
		const int w = 256;
		const int h = 104;
		Texture2D tex = new(w, h, TextureFormat.RGBA32, mipChain: false) {
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};

		Color32 bg = new(226, 230, 235, 255);
		Color32 stripe = new(235, 118, 28, 255);
		Color32 bar = new(34, 38, 44, 255);
		Color32[] px = new Color32[w * h];

		for (int y = 0; y < h; y++) {
			for (int x = 0; x < w; x++) {
				Color32 c = bg;
				// Subtle top and bottom industrial orange trim bands
				if (y < 10 || y >= h - 10) {
					c = stripe;
				} else if (x >= 26 && x < 76 && y >= 28 && y < h - 28) {
					// Left icon block silhouette
					c = bar;
				} else if (x >= 96 && x < w - 26 && y >= 54 && y < 70) {
					// Top label text bar silhouette
					c = bar;
				} else if (x >= 96 && x < w - 64 && y >= 32 && y < 44) {
					// Sub-label text bar silhouette
					c = bar;
				}
				px[y * w + x] = c;
			}
		}

		tex.SetPixels32(px);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return tex;
	}
}
