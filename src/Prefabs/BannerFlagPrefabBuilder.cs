// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Marker component attached to Signage's customisable freestanding banner flags
/// (<c>StructureSignageFlag4m/6m/8m/10m</c>) storing the inner cloth bounds and lazily
/// instantiating the flush double-sided banner canvas on placed instances.
/// </summary>
public sealed class BannerFlagSurface : MonoBehaviour {
	private const string CanvasChildName = "SignageBannerCanvas";

	/// <summary>Height variant key (e.g. <c>"4m"</c>, <c>"6m"</c>, <c>"8m"</c>, <c>"10m"</c>).</summary>
	public string VariantKey = "4m";

	/// <summary>Inner banner cloth width-to-height aspect ratio.</summary>
	public float BannerAspect = 0.4447f;

	/// <summary>Lazily created flush double-sided banner canvas renderer (null on cursors and headless servers).</summary>
	public MeshRenderer EnsureRenderer(Structure owner) {
		if (owner == null || owner.IsCursor || GameManager.IsBatchMode) {
			return null;
		}
		return OdaBannerMeshHelper.EnsureBannerRenderer(transform, CanvasChildName, VariantKey);
	}
}

/// <summary>
/// Renames vanilla <c>ItemKitFlagODA</c> to <c>Kit (Flag)</c>, renames the four vanilla ODA flag
/// variants to <c>Flag {4m,6m,8m,10m} (ODA)</c>, and adds customisable Signage banner variants
/// <c>Flag {4m,6m,8m,10m}</c> onto the same kit.
/// </summary>
internal static class BannerFlagPrefabBuilder {
	private const string KitFlagName = "ItemKitFlagODA";
	private const string KitFlagDescription =
		"Freestanding flags (4 m to 10 m) with customisable banners and ODA variants.";
	private const string SignageFlagDescription =
		"Customisable banner flag. Edit with a Labeller or paint with a Spray Can.";

	private static readonly (string VariantKey, string SourceName, string SignagePrefabName, string SignageDisplay, string OdaDisplay)[] FlagSpecs = {
		("4m", "Flag_ODA_4m", "StructureSignageFlag4m", "Flag 4m", "Flag 4m (ODA)"),
		("6m", "Flag_ODA_6m", "StructureSignageFlag6m", "Flag 6m", "Flag 6m (ODA)"),
		("8m", "Flag_ODA_8m", "StructureSignageFlag8m", "Flag 8m", "Flag 8m (ODA)"),
		("10m", "Flag_ODA_10m", "StructureSignageFlag10m", "Flag 10m", "Flag 10m (ODA)")
	};

	/// <summary>Builds Signage's customisable banner flag variants and reorders <c>Kit (Flag)</c>.</summary>
	public static void BuildAll() {
		MultiConstructor flagKit = Prefab.Find<MultiConstructor>(KitFlagName);
		if (flagKit == null) {
			SignagePlugin.Log?.LogWarning("Could not find vanilla ItemKitFlagODA for Signage Banner Flags.");
			return;
		}

		flagKit.CustomName = "Kit (Flag)";
		PrefabLocalization.RegisterThing(flagKit.PrefabHash, "Kit (Flag)", KitFlagDescription);

		List<Structure> signageVariants = new(FlagSpecs.Length);
		List<Structure> odaVariants = new(FlagSpecs.Length);

		for (int i = 0; i < FlagSpecs.Length; i++) {
			var spec = FlagSpecs[i];
			Structure odaFlag = Prefab.Find<Structure>(spec.SourceName);
			if (odaFlag == null) {
				continue;
			}

			odaFlag.CustomName = spec.OdaDisplay;
			PrefabLocalization.RenameThing(odaFlag.PrefabHash, spec.OdaDisplay);
			odaVariants.Add(odaFlag);

			Structure signageFlag = BuildSignageVariant(odaFlag, flagKit, spec.VariantKey, spec.SignagePrefabName, spec.SignageDisplay);
			if (signageFlag != null) {
				signageVariants.Add(signageFlag);
			}
		}

		RebuildKitConstructables(flagKit, signageVariants, odaVariants);
	}

	/// <summary>Releases cached banner meshes and materials on prefab teardown.</summary>
	public static void Reset() => OdaBannerMeshHelper.Reset();

	private static Structure BuildSignageVariant(
		Structure sourceOdaFlag,
		MultiConstructor owningKit,
		string variantKey,
		string prefabName,
		string displayName
	) {
		Structure existing = Prefab.Find<Structure>(prefabName);
		if (existing != null) {
			return existing;
		}

		Structure clone = PrefabCloneHelper.CloneDormant(sourceOdaFlag, prefabName, c => {
			c.CustomName = displayName;
			c.PlacementType = PlacementSnap.Grid;
			c.RotationAxis = RotationAxis.Y;
			c.AllowedRotations = AllowedRotations.Wall;
			if (c.BuildStates != null && c.BuildStates.Count > 0 && c.BuildStates[0]?.Tool != null) {
				c.BuildStates[0].Tool.ToolEntry = owningKit;
			}
		});
		if (clone == null) {
			return null;
		}

		BannerFlagSurface surface = ComponentLookup.GetOrAdd<BannerFlagSurface>(clone.gameObject);
		surface.VariantKey = variantKey;
		surface.BannerAspect = OdaBannerMeshHelper.ComputeAspect(variantKey);

		SignController controller = ComponentLookup.GetOrAdd<SignController>(clone.gameObject);
		controller.LayoutMode = SignLayoutMode.Banner;
		controller.MountMode = SignMountMode.Flat;
		controller.LightingMode = SignLightingMode.Standard;
		controller.FrontPicture = SignController.NoPictureState;

		PrefabLocalization.RegisterThing(clone.PrefabHash, displayName, SignageFlagDescription);
		PrefabRegistryHelper.RegisterStructurePrefab(clone);
		return clone;
	}

	private static void RebuildKitConstructables(
		MultiConstructor flagKit,
		List<Structure> signageVariants,
		List<Structure> odaVariants
	) {
		List<Structure> existing = flagKit.Constructables ?? new List<Structure>();
		List<Structure> ordered = new(signageVariants.Count + odaVariants.Count);
		ordered.AddRange(signageVariants);
		ordered.AddRange(odaVariants);

		for (int i = 0; i < existing.Count; i++) {
			Structure extra = existing[i];
			if (extra != null && !ordered.Contains(extra)) {
				ordered.Add(extra);
			}
		}

		flagKit.Constructables = ordered;
		flagKit.LastSelectedIndex = 0;
	}
}
