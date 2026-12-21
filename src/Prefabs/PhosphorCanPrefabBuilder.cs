// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Reagents;
using Signage.Paint;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Prefabs;

/// <summary>
/// Clones and registers the 6 Photoluminescent Spray Can prefabs, recolouring only the coloured
/// side strips of ItemSprayCanRed while preserving the matte black body and white nozzle.
/// </summary>
internal static class PhosphorCanPrefabBuilder {
	/// <summary>
	/// Builds and registers all glow-in-the-dark phosphor spray can prefabs.
	/// </summary>
	public static void BuildAll() {
		SprayCan sourceCan = FindSourceSprayCan();
		if (sourceCan == null) {
			SignagePlugin.Log?.LogWarning("Could not find vanilla SprayCan prefab; skipping phosphor spray cans.");
			return;
		}

		PhosphorCanMaterials.SourceContext ctx = PhosphorCanMaterials.CaptureSource(sourceCan);
		try {
			foreach (PhosphorSpec spec in PhosphorPalette.All) {
				BuildSingleCan(sourceCan, ctx, spec);
			}
		} finally {
			ctx.Release();
		}
	}

	private static readonly string[] SourceCanNames = {
		"ItemSprayCanRed", "ItemSprayCanOrange", "ItemSprayCanYellow", "ItemSprayCanBlue"
	};

	private static SprayCan FindSourceSprayCan() {
		for (int i = 0; i < SourceCanNames.Length; i++) {
			SprayCan can = Prefab.Find<SprayCan>(SourceCanNames[i]);
			if (can != null) return can;
		}

		foreach (Thing t in Prefab.AllPrefabs) {
			if (t is SprayCan sc) return sc;
		}
		return null;
	}

	private static void BuildSingleCan(
		SprayCan sourceCan,
		PhosphorCanMaterials.SourceContext ctx,
		PhosphorSpec spec
	) {
		SprayCan can = PrefabCloneHelper.CloneDormant(sourceCan, spec.PrefabName, clone => {
			clone.CustomName = spec.DisplayName;
			PhosphorSprayCan phosphor = ComponentLookup.GetOrAdd<PhosphorSprayCan>(clone.gameObject);
			phosphor.PhosphorId = spec.Id;
		});
		if (can == null) return;

		PhosphorCanMaterials.ApplyToCan(can, ctx, spec);

		if (!GameManager.IsBatchMode) {
			PrefabThumbnailRenderer.AssignRenderedThumbnail(
				can,
				new Vector3(-0.36f, 0.52f, 0.78f),
				cameraRollDeg: -42f,
				padRatio: 0.03f
			);
		}
		PrefabLocalization.RegisterThing(can.PrefabHash, spec.DisplayName, spec.Description);
		PrefabRegistryHelper.RegisterCraftableDynamicThing(can, MachineTier.TierOne);
	}
}
