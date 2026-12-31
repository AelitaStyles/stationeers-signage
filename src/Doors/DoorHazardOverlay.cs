// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Signage.Networking;
using Signage.Paint;
using Stationeers.PrefabKit;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Signage.Doors;

/// <summary>
/// Manages conformed hazard-stripe overlays parented directly to supported door leaves
/// so they slide with the door animation, match its silhouette, and inherit Hazard Tape colours.
/// </summary>
public sealed class DoorHazardOverlay : MonoBehaviour {
	private const string FrontChildName = "DoorHazardFront";
	private const string BackChildName = "DoorHazardBack";

	/// <summary>Door leaf mesh names and stripe pitch configuration for one supported door prefab.</summary>
	internal readonly struct DoorHazardProfile {
		public readonly string[] LeafNames;
		public readonly float StripePitchMeters;

		public DoorHazardProfile(string[] leafNames, float stripePitchMeters) {
			LeafNames = leafNames;
			StripePitchMeters = stripePitchMeters;
		}
	}

	private static readonly Dictionary<string, DoorHazardProfile> Profiles = new(StringComparer.Ordinal) {
		["StructureCompositeDoor"] = new(new[] { "InteriorDoor1" }, 0.24f),
		["StructureCompositeDoorWindowless"] = new(new[] { "InteriorDoor2" }, 0.24f),
		["StructureGlassDoor"] = new(new[] { "InteriorDoor1", "InteriorDoor2" }, 0.24f),
		["StructureInteriorDoorPadded"] = new(new[] { "Door1", "Door2" }, 0.24f),
		["StructureInteriorDoorPaddedThin"] = new(new[] { "Door1", "Door2" }, 0.24f),
		["StructureInteriorDoorGlass"] = new(new[] { "Door1", "Door2" }, 0.24f),
		["StructureInteriorDoorTriangle"] = new(new[] { "Door1", "Door2" }, 0.24f),
		["StructureAirlock"] = new(new[] { "Door1", "Door2" }, 0.28f),
		["StructureAirlockWide"] = new(new[] { "Door1", "Door2" }, 0.30f),
		["StructureBlastDoor"] = new(new[] { "Door1", "Door2" }, 0.32f),
		["StructureAirlockGate"] = new(new[] { "AirlockGateDoorA", "AirlockGateDoorB" }, 0.32f),
		["StructureManualHatch"] = new(new[] { "Hatch_Door" }, 0.26f),
		["StructureManualFloorHatch"] = new(new[] { "Hatch_Door" }, 0.26f),
		["StructureMediumHangerDoor"] = new(new[] { "Door1", "Door2", "Door3", "Door4" }, 0.36f),
		["StructureLargeHangerDoor"] = new(new[] { "Door1", "Door2", "Door3", "Door4", "Door5", "Door6" }, 0.40f),
		["StructureFuselageDoorsDual"] = new(new[] { "Door1", "Door2", "Door003", "Door004" }, 0.30f),
		["StructureRobotArmDoor"] = new(new[] { "Door1", "Door2" }, 0.30f)
	};

	private DoorHazardState _state = DoorHazardState.None;
	private readonly List<GameObject> _overlays = new();
	private readonly List<Mesh> _ownedMeshes = new();
	private readonly List<Material> _ownedMaterials = new();

	/// <summary>Returns <c>true</c> if <paramref name="door"/> supports Signage hazard tape overlays.</summary>
	public static bool IsSupported(Door door) =>
		door != null && !string.IsNullOrEmpty(door.PrefabName) && Profiles.ContainsKey(door.PrefabName);

	/// <summary>Returns the current hazard tape state for <paramref name="door"/>.</summary>
	public static DoorHazardState Get(Door door) =>
		door != null && door.TryGetComponent(out DoorHazardOverlay overlay) ? overlay._state : DoorHazardState.None;

	/// <summary>Updates the hazard tape state on <paramref name="door"/>, rebuilds overlays, and optionally broadcasts.</summary>
	public static void Set(Door door, DoorHazardState state, bool broadcast) {
		if (!IsSupported(door)) return;

		if (!door.TryGetComponent(out DoorHazardOverlay overlay)) {
			if (state.IsEmpty) return;
			overlay = door.gameObject.AddComponent<DoorHazardOverlay>();
		}

		overlay._state = state;
		overlay.RebuildVisuals(door);
		if (broadcast) {
			SignageNetwork.SendDoorHazard(door);
		}
	}

	private void OnDestroy() => ClearOverlays();

	private void RebuildVisuals(Door door) {
		ClearOverlays();
		if (PrefabRegistryHelper.IsHeadless || door == null || _state.IsEmpty) return;
		if (!Profiles.TryGetValue(door.PrefabName, out DoorHazardProfile profile)) return;

		for (int i = 0; i < profile.LeafNames.Length; i++) {
			Transform leaf = PrefabRegistryHelper.FindChildByNames(door.transform, profile.LeafNames[i]);
			if (leaf == null) continue;
			BuildLeafOverlays(door, leaf, profile);
		}
	}

	private void BuildLeafOverlays(Door door, Transform leaf, DoorHazardProfile profile) {
		Mesh readableMesh = DoorHazardMeshBuilder.ResolveReadableLeafMesh(door, leaf);
		if (readableMesh == null) return;

		if (_state.Front.Enabled) {
			SpawnOverlay(door, leaf, readableMesh, FrontChildName, profile, _state.Front, isBackSide: false);
		}
		if (_state.Back.Enabled) {
			SpawnOverlay(door, leaf, readableMesh, BackChildName, profile, _state.Back, isBackSide: true);
		}
	}

	private void SpawnOverlay(
		Door door,
		Transform leaf,
		Mesh sourceMesh,
		string childName,
		DoorHazardProfile profile,
		DoorHazardSideState sideState,
		bool isBackSide
	) {
		Mesh mesh = DoorHazardMeshBuilder.BuildConformedSideMesh(door, leaf, sourceMesh, isBackSide, profile.StripePitchMeters);
		if (mesh == null) return;

		Material mat = DoorHazardMaterialBuilder.Build(sideState);
		if (mat == null) {
			Object.Destroy(mesh);
			return;
		}

		var go = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer));
		go.transform.SetParent(leaf, worldPositionStays: false);
		go.layer = leaf.gameObject.layer;

		go.GetComponent<MeshFilter>().sharedMesh = mesh;
		MeshRenderer mr = go.GetComponent<MeshRenderer>();
		mr.sharedMaterial = mat;
		mr.shadowCastingMode = ShadowCastingMode.Off;

		_overlays.Add(go);
		_ownedMeshes.Add(mesh);
		_ownedMaterials.Add(mat);
	}

	private void ClearOverlays() {
		for (int i = 0; i < _overlays.Count; i++) {
			if (_overlays[i] != null) Object.Destroy(_overlays[i]);
		}
		for (int i = 0; i < _ownedMeshes.Count; i++) {
			if (_ownedMeshes[i] != null) Object.Destroy(_ownedMeshes[i]);
		}
		for (int i = 0; i < _ownedMaterials.Count; i++) {
			if (_ownedMaterials[i] != null) Object.Destroy(_ownedMaterials[i]);
		}
		_overlays.Clear();
		_ownedMeshes.Clear();
		_ownedMaterials.Clear();
	}
}

/// <summary>
/// Builds anti-aliased alpha-blended stencil stripe textures and materials for <see cref="DoorHazardOverlay"/>.
/// </summary>
internal static class DoorHazardMaterialBuilder {
	private const int StripeTexWidth = 256;
	private const int StripeTexHeight = 4;
	private const int HazardRenderQueue = 2990;

	private static readonly Color DefaultCharcoal = new(0.08f, 0.085f, 0.095f, 1f);

	private static readonly Dictionary<(int c1, int c2, PhosphorColorId p1, PhosphorColorId p2), Texture2D> TextureCache = new();

	/// <summary>Destroys cached stencil stripe textures on <c>Prefab.Clear</c> or shutdown.</summary>
	internal static void Reset() => PrefabCacheCleanup.DestroyAndClear(TextureCache);

	/// <summary>Creates a subtle alpha-blended hazard stripe material, or <c>null</c> on headless.</summary>
	internal static Material Build(DoorHazardSideState side) {
		if (PrefabRegistryHelper.IsHeadless) return null;

		Shader shader = Shader.Find("Standard");
		if (shader == null) return null;

		Texture2D tex = GetOrCreateStripeTexture(side);
		var mat = new Material(shader) {
			name = "SignageDoorHazardMat",
			hideFlags = HideFlags.HideAndDontSave,
			mainTexture = tex,
			color = Color.white
		};

		PrefabMaterialHelper.ConfigureStandardBlendMode(mat, StandardBlendMode.Fade);
		bool isMetallic = MetallicPaintHelper.IsMetallicSwatch(side.PrimaryColor, side.PrimaryPhosphor)
			|| MetallicPaintHelper.IsMetallicSwatch(side.SecondaryColor, side.SecondaryPhosphor);
		if (isMetallic) {
			MetallicPaintHelper.ApplyUniformMetallicFinish(mat);
		} else {
			mat.SetFloat("_Metallic", 0.06f);
			mat.SetFloat("_Glossiness", 0.24f);
		}
		mat.renderQueue = HazardRenderQueue;

		if (side.PrimaryPhosphor != PhosphorColorId.None || side.SecondaryPhosphor != PhosphorColorId.None) {
			Color glow = side.PrimaryPhosphor != PhosphorColorId.None
				? PhosphorPalette.GetGlowColor(side.PrimaryPhosphor)
				: PhosphorPalette.GetGlowColor(side.SecondaryPhosphor);
			PrefabTextureHelper.SetEmission(mat, glow * 0.28f, tex);
		}

		return mat;
	}

	private static Texture2D GetOrCreateStripeTexture(DoorHazardSideState side) {
		var key = (side.PrimaryColor, side.SecondaryColor, side.PrimaryPhosphor, side.SecondaryPhosphor);
		if (TextureCache.TryGetValue(key, out Texture2D cached) && cached != null) {
			return cached;
		}

		ResolveStripeBands(side, out Color bandA, out Color bandB);
		Texture2D tex = CreateStripeTexture(bandA, bandB);
		TextureCache[key] = tex;
		return tex;
	}

	private static void ResolveStripeBands(DoorHazardSideState side, out Color bandA, out Color bandB) {
		Color? primary = ResolveChannelColor(side.PrimaryColor, side.PrimaryPhosphor);
		Color? secondary = ResolveChannelColor(side.SecondaryColor, side.SecondaryPhosphor);

		// Subtle tone-on-tone diagonal stencil: lets the door's own paint show through cleanly.
		Color stripe = primary ?? DefaultCharcoal;
		bandA = new Color(stripe.r, stripe.g, stripe.b, primary.HasValue ? 0.34f : 0.24f);
		bandB = secondary.HasValue
			? new Color(secondary.Value.r, secondary.Value.g, secondary.Value.b, 0.20f)
			: new Color(stripe.r, stripe.g, stripe.b, 0f);
	}

	private static Color? ResolveChannelColor(int swatchIndex, PhosphorColorId phosphor) {
		if (phosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(phosphor);
		}
		if (swatchIndex >= 0 && GameManager.IsValidColor(swatchIndex)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(swatchIndex);
			if (swatch != null && swatch.IsSet) return swatch.Color;
		}
		return null;
	}

	private static Texture2D CreateStripeTexture(Color bandA, Color bandB) {
		var tex = new Texture2D(StripeTexWidth, StripeTexHeight, TextureFormat.RGBA32, mipChain: true) {
			name = "SignageDoorHazardStripeTex",
			hideFlags = HideFlags.HideAndDontSave,
			wrapMode = TextureWrapMode.Repeat,
			filterMode = FilterMode.Bilinear,
			anisoLevel = 8
		};

		var pixels = new Color[StripeTexWidth * StripeTexHeight];
		const float edgeSoftness = 0.025f;
		for (int x = 0; x < StripeTexWidth; x++) {
			float u = (x + 0.5f) / StripeTexWidth;
			float blend = ComputeStripeBlend(u, edgeSoftness);
			Color c = Color.Lerp(bandA, bandB, blend);
			for (int y = 0; y < StripeTexHeight; y++) {
				pixels[y * StripeTexWidth + x] = c;
			}
		}

		tex.SetPixels(pixels);
		tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
		return tex;
	}

	private static float ComputeStripeBlend(float u, float edge) {
		if (u < edge) return 0.5f - Mathf.SmoothStep(0f, 0.5f, u / edge);
		if (u < 0.5f - edge) return 0f;
		if (u < 0.5f + edge) return Mathf.SmoothStep(0f, 1f, (u - (0.5f - edge)) / (2f * edge));
		if (u < 1f - edge) return 1f;
		return 1f - Mathf.SmoothStep(0f, 0.5f, (u - (1f - edge)) / edge);
	}
}
