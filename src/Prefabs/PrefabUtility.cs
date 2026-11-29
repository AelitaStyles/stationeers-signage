// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Assets.Scripts.UI;
using Reagents;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Signage.Prefabs;

/// <summary>
/// Shared helpers for cloning kits, registering craftable prefabs, stripping old meshes,
/// and fitting colliders to custom bundle models.
/// </summary>
internal static class PrefabUtility {
	/// <summary>
	/// Clones a vanilla MultiConstructor kit prefab with a new name, hash, and empty constructable list.
	/// </summary>
	public static MultiConstructor CloneKit(MultiConstructor source, string prefabName, string displayName) {
		GameObject go = Object.Instantiate(source.gameObject, Prefab.PrefabsGameObject.transform);
		go.name = prefabName;

		MultiConstructor kit = go.GetComponent<MultiConstructor>();
		kit.PrefabName = prefabName;
		kit.PrefabHash = Animator.StringToHash(prefabName);
		kit.CustomName = displayName;
		kit.Constructables = new List<Structure>();
		return kit;
	}

	/// <summary>
	/// Registers a cloned DynamicThing with Prefab, SourcePrefabs, DynamicThingPrefabs, and InputPrefabs
	/// so fabricators and Stationpedia can craft and display it.
	/// </summary>
	public static void RegisterCraftableDynamicThing(DynamicThing prefab, MachineTier tier) {
		if (prefab == null) return;
		prefab._originalPrefab = prefab;
		prefab.RecipeTier = tier;
		Prefab.RegisterExisting(prefab);
		RegisterSourcePrefab(prefab);

		if (DynamicThing.DynamicThingPrefabs is { } dynamicPrefabs) {
			if (!dynamicPrefabs.Contains(prefab)) {
				dynamicPrefabs.Add(prefab);
			}
			dynamicPrefabs.Sort((x, y) => x.CompareTo(y));
		}

		EnsureInputPrefabsEntry(prefab);
	}

	/// <summary>
	/// Ensures a craftable DynamicThing has a PrefabReference entry in InputPrefabs if the UI list already built.
	/// </summary>
	public static void EnsureInputPrefabsEntry(DynamicThing prefab) {
		if (prefab == null || InputPrefabs.Instance == null || InputPrefabs.PrefabReferences == null || InputPrefabs.PrefabReferences.Count == 0) {
			return;
		}
		if (InputPrefabs.PrefabReferences.ContainsKey(prefab.PrefabHash)) {
			return;
		}
		if (!InputPrefabs.Instance._transformLookup.TryGetValue(prefab.SortingClass, out RectTransform parent) || parent == null) {
			return;
		}

		PrefabReference prefabRef = Object.Instantiate(InputPrefabs.Instance.PrefabReference, parent);
		prefabRef.SetPrefab(prefab, InputPrefabs.Fabricator?.GetRecipeSafe(prefab) ?? Recipe.INVALID);
		prefabRef.SetVisible(false);
		InputPrefabs.PrefabReferences.Add(prefabRef.PrefabHash, prefabRef);
	}

	/// <summary>
	/// Adds a prefab to WorldManager.SourcePrefabs if not already present.
	/// </summary>
	public static void RegisterSourcePrefab(Thing prefab) {
		if (prefab == null || WorldManager.Instance?.SourcePrefabs == null) return;
		if (!WorldManager.Instance.SourcePrefabs.Contains(prefab)) {
			WorldManager.Instance.SourcePrefabs.Add(prefab);
		}
	}

	/// <summary>
	/// Removes all MeshRenderer and MeshFilter components beneath root.
	/// </summary>
	public static void StripMeshComponents(GameObject root) {
		if (root == null) return;
		foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true)) {
			MeshFilter mf = mr.GetComponent<MeshFilter>();
			Object.DestroyImmediate(mr);
			if (mf != null) {
				Object.DestroyImmediate(mf);
			}
		}
	}

	/// <summary>
	/// Clears vanilla Structure BuildState meshes and links so custom renderers are never overwritten.
	/// </summary>
	public static void ClearVanillaBuildStateVisuals(Structure structure, MeshRenderer primaryVisualizer) {
		if (structure == null) return;
		structure.structureRenderMode = StructureRenderMode.Standard;

		if (structure.BuildStates == null) return;
		for (int i = 0; i < structure.BuildStates.Count; i++) {
			BuildState bs = structure.BuildStates[i];
			if (bs == null) continue;
			bs.initialDrawData = new Rendering.DrawData {
				mesh = null,
				materials = Array.Empty<Material>()
			};
			bs.RendererInstance = null;
			bs.Visualizer = i == 0 ? primaryVisualizer : null;
			bs.StateMeshes?.Clear();
			bs.LinkedGameObjects?.Clear();
		}
	}

	/// <summary>
	/// Rebuilds Thing.Renderers from the given MeshRenderers.
	/// </summary>
	public static void RebuildThingRenderers(Thing thing, params MeshRenderer[] renderers) {
		thing.Renderers = new List<ThingRenderer>(renderers.Length);
		foreach (MeshRenderer mr in renderers) {
			if (mr == null) continue;
			thing.Renderers.Add(new ThingRenderer(thing, mr));
		}
	}

	/// <summary>
	/// Sets the Unity layer recursively on root and all descendants.
	/// </summary>
	public static void SetLayerRecursively(GameObject root, int layer) {
		root.layer = layer;
		foreach (Transform child in root.transform) {
			SetLayerRecursively(child.gameObject, layer);
		}
	}

	/// <summary>
	/// Transforms localBounds from source's local space into targetSpace's local space.
	/// </summary>
	public static Bounds TransformBounds(Transform source, Transform targetSpace, Bounds localBounds) {
		Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue);
		Vector3 max = new(float.MinValue, float.MinValue, float.MinValue);
		for (int ix = 0; ix < 2; ix++) {
			for (int iy = 0; iy < 2; iy++) {
				for (int iz = 0; iz < 2; iz++) {
					Vector3 corner = new(
						ix == 0 ? localBounds.min.x : localBounds.max.x,
						iy == 0 ? localBounds.min.y : localBounds.max.y,
						iz == 0 ? localBounds.min.z : localBounds.max.z
					);
					Vector3 pt = targetSpace.InverseTransformPoint(source.TransformPoint(corner));
					min = Vector3.Min(min, pt);
					max = Vector3.Max(max, pt);
				}
			}
		}
		Bounds result = new();
		result.SetMinMax(min, max);
		return result;
	}

	/// <summary>
	/// Computes combined local bounds for all MeshFilters under modelRoot and fits target's BoxCollider and Bounds.
	/// </summary>
	public static void FitBoundsToModel(Thing target, GameObject modelRoot) {
		Bounds combined = default;
		bool hasBounds = false;
		foreach (MeshFilter mf in modelRoot.GetComponentsInChildren<MeshFilter>(true)) {
			if (mf == null || mf.sharedMesh == null) continue;
			Bounds b = TransformBounds(mf.transform, target.transform, mf.sharedMesh.bounds);
			if (!hasBounds) {
				combined = b;
				hasBounds = true;
			} else {
				combined.Encapsulate(b);
			}
		}

		if (!hasBounds) return;

		BoxCollider col = target.GetComponent<BoxCollider>() ?? target.GetComponentInChildren<BoxCollider>(true);
		if (col != null) {
			col.center = col.transform == target.transform
				? combined.center
				: col.transform.InverseTransformPoint(target.transform.TransformPoint(combined.center));
			col.size = combined.size;
		}
		target.Bounds = combined;
	}

	/// <summary>
	/// Reads an embedded manifest resource from <paramref name="assembly"/> into a byte array,
	/// or returns null if the resource does not exist.
	/// </summary>
	public static byte[] ReadEmbeddedResource(Assembly assembly, string resourceName) {
		if (assembly == null || string.IsNullOrEmpty(resourceName)) return null;
		using Stream stream = assembly.GetManifestResourceStream(resourceName);
		if (stream == null) return null;

		byte[] buffer = new byte[stream.Length];
		int offset = 0;
		while (offset < buffer.Length) {
			int read = stream.Read(buffer, offset, buffer.Length - offset);
			if (read <= 0) break;
			offset += read;
		}
		return buffer;
	}
}
