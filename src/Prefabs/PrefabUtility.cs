// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Reflection;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Reagents;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Thin facade delegating prefab cloning, registration, mesh/bounds helpers, and embedded resource reads
/// to <see cref="Stationeers.PrefabKit"/>.
/// </summary>
internal static class PrefabUtility {
	public static MultiConstructor CloneKit(MultiConstructor source, string prefabName, string displayName) =>
		PrefabRegistryHelper.CloneKit(source, prefabName, displayName);

	public static void RegisterCraftableDynamicThing(DynamicThing prefab, MachineTier tier) =>
		PrefabRegistryHelper.RegisterCraftableDynamicThing(prefab, tier);

	public static void EnsureInputPrefabsEntry(DynamicThing prefab) =>
		PrefabRegistryHelper.EnsureInputPrefabsEntry(prefab);

	public static void RegisterSourcePrefab(Thing prefab) =>
		PrefabRegistryHelper.RegisterSourcePrefab(prefab);

	public static void StripMeshComponents(GameObject root) =>
		PrefabRegistryHelper.StripMeshComponents(root);

	public static void ClearVanillaBuildStateVisuals(Structure structure, MeshRenderer primaryVisualizer) =>
		PrefabRegistryHelper.ClearVanillaBuildStateVisuals(structure, primaryVisualizer);

	public static void RebuildThingRenderers(Thing thing, params MeshRenderer[] renderers) =>
		PrefabRegistryHelper.RebuildThingRenderers(thing, renderers);

	public static void SetLayerRecursively(GameObject root, int layer) =>
		PrefabRegistryHelper.SetLayerRecursively(root, layer);

	public static Bounds TransformBounds(Transform source, Transform targetSpace, Bounds localBounds) =>
		PrefabRegistryHelper.TransformBounds(source, targetSpace, localBounds);

	public static void FitBoundsToModel(Thing target, GameObject modelRoot) =>
		PrefabRegistryHelper.FitBoundsToModel(target, modelRoot);

	public static byte[] ReadEmbeddedResource(Assembly assembly, string resourceName) =>
		EmbeddedBundleLoader.ReadEmbeddedResource(assembly, resourceName);
}
