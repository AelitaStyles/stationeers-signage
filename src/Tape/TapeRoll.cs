// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Prefabs;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Attached to tape roll kit items (ItemKitTape, ItemKitHazardTape, ItemKitChevronTape) so the roll
/// can be spray-painted and pass its colour and phosphor channels to every strip placed from it.
/// </summary>
public class TapeRoll : MonoBehaviour, ITapeColourChannels {
	public TapeStyle RollStyle = TapeStyle.Solid;
	public int SecondaryColorIndex { get; set; } = -1;
	public PhosphorColorId PrimaryPhosphor { get; set; } = PhosphorColorId.None;
	public PhosphorColorId SecondaryPhosphor { get; set; } = PhosphorColorId.None;

	public bool SupportsSecondary => RollStyle != TapeStyle.Solid;

	private Thing _owner;
	private readonly HashSet<Material> _ownedMaterials = new();

	internal static readonly Vector3 RollThumbViewDir = new(-0.45f, 0.78f, 0.44f);
	internal const float RollThumbRollDeg = -22f;

	/// <summary>
	/// Destroys cached dynamically rendered tape roll thumbnail sprites and textures on <see cref="Prefab.Clear"/> or teardown.
	/// </summary>
	internal static void ResetThumbnailCache() => TapeRollThumbnailCache.Reset();

	private void Awake() {
		_owner = GetComponent<Thing>();
		PrefabRegistryHelper.EnsureRendererPropertyDictionaries(_owner);
		RefreshColors();
	}

	private void OnDestroy() {
		foreach (Material mat in _ownedMaterials.Where(m => m != null)) {
			Destroy(mat);
		}
		_ownedMaterials.Clear();
	}

	/// <summary>
	/// Updates the 3D roll's surface/side materials and refreshes its inventory slot icon if visible.
	/// </summary>
	public void RefreshColors() {
		if (GameManager.IsBatchMode) return;
		if (_owner == null) _owner = GetComponent<Thing>();
		if (_owner == null) return;

		TapeRollAppearanceHelper.ApplyRollColors(this, _owner, _ownedMaterials);
		RefreshVisibleSlotThumbnail();
	}

	private void RefreshVisibleSlotThumbnail() {
		if (_owner is DynamicThing dt && dt.ParentSlot != null && dt.ParentSlot.Display != null && dt.ParentSlot.Display.DisplayImage != null) {
			Sprite thumb = GetOrCreateRollThumbnail();
			if (thumb != null) {
				dt.ParentSlot.Display.DisplayImage.sprite = thumb;
			}
		}
	}

	/// <summary>
	/// Returns a cached 3D-rendered sprite matching the roll's current painted and phosphor state.
	/// </summary>
	public Sprite GetOrCreateRollThumbnail() {
		if (GameManager.IsBatchMode) return _owner != null ? _owner.Thumbnail : null;
		if (_owner == null) _owner = GetComponent<Thing>();
		if (_owner == null) return null;

		int c1 = PrefabTextureHelper.GetCustomColorIndex(_owner);
		int c2 = SupportsSecondary ? SecondaryColorIndex : -1;
		PhosphorColorId p1 = PrimaryPhosphor;
		PhosphorColorId p2 = SupportsSecondary ? SecondaryPhosphor : PhosphorColorId.None;

		return TapeRollThumbnailCache.GetOrCreate(_owner, RollStyle, c1, c2, p1, p2);
	}
}

/// <summary>Resolves colour, phosphor, and metallic channels for a <see cref="TapeRoll"/> and applies its live materials.</summary>
internal static class TapeRollAppearanceHelper {
	internal static void ApplyRollColors(TapeRoll roll, Thing owner, HashSet<Material> ownedMaterials) {
		int colorIdx = PrefabTextureHelper.GetCustomColorIndex(owner);
		Color? painted = colorIdx >= 0 && GameManager.IsValidColor(colorIdx) ? GameManager.GetColorSwatch(colorIdx)?.Color : null;
		int secIdx = TapeStrip.ResolveSecondaryColor(roll.SecondaryColorIndex, out Color? secondary);
		PhosphorColorId p1 = roll.PrimaryPhosphor;
		PhosphorColorId p2 = roll.SupportsSecondary ? roll.SecondaryPhosphor : PhosphorColorId.None;

		ResolveSideColors(roll.SupportsSecondary, colorIdx, painted, secondary, p1, p2, out Color sideColor, out Color sideGlowColor, out bool sideMetallic);
		TapePatternAssets patternAssets = roll.SupportsSecondary
			? TapeMaterialCache.GetOrCreatePatternAssets(roll.RollStyle, colorIdx, painted, secIdx, secondary, p1, p2)
			: default;

		TapeRollModelLoader.ApplyRollMaterials(
			roll.gameObject,
			roll.SupportsSecondary,
			sideColor,
			sideGlowColor,
			p1,
			p2,
			patternAssets.Albedo,
			patternAssets.EmissionMask,
			ownedMaterials,
			sideMetallic,
			patternAssets.MetallicMode,
			patternAssets.MetallicMap
		);
	}

	private static void ResolveSideColors(
		bool supportsSecondary,
		int colorIdx,
		Color? painted,
		Color? secondary,
		PhosphorColorId p1,
		PhosphorColorId p2,
		out Color sideColor,
		out Color sideGlowColor,
		out bool sideMetallic
	) {
		sideGlowColor = Color.black;
		if (p1 != PhosphorColorId.None) {
			sideColor = PhosphorPalette.GetDaylightColor(p1);
			sideGlowColor = PhosphorPalette.GetGlowColor(p1);
			sideMetallic = false;
			return;
		}
		bool primaryMetallic = MetallicPaintHelper.IsMetallicSwatch(colorIdx);
		if (!supportsSecondary || secondary.HasValue || p2 != PhosphorColorId.None) {
			sideColor = painted ?? TapeStrip.DefaultDaylight;
			sideMetallic = painted.HasValue && primaryMetallic;
			return;
		}
		bool usePainted = painted.HasValue && PrefabTextureHelper.GetLuminance(painted.Value) > 0.52f;
		sideColor = usePainted ? painted.Value : TapeStrip.DefaultDaylight;
		sideMetallic = usePainted && primaryMetallic;
	}
}

/// <summary>
/// Caches dynamically rendered 3D inventory sprites for painted and phosphor-sprayed <see cref="TapeRoll"/> items.
/// </summary>
internal static class TapeRollThumbnailCache {
	private static readonly Dictionary<(TapeStyle style, int c1, int c2, PhosphorColorId p1, PhosphorColorId p2), Sprite> Cache = new();

	/// <summary>Destroys all cached tape roll thumbnail sprites and textures.</summary>
	internal static void Reset() => PrefabCacheCleanup.DestroyAndClear(Cache, destroyTextures: true);

	/// <summary>Returns a cached 3D-rendered sprite matching the roll's painted and phosphor channels.</summary>
	internal static Sprite GetOrCreate(Thing owner, TapeStyle style, int c1, int c2, PhosphorColorId p1, PhosphorColorId p2) {
		if (c1 < 0 && c2 < 0 && p1 == PhosphorColorId.None && p2 == PhosphorColorId.None) {
			return owner.Thumbnail;
		}

		var key = (style, c1, c2, p1, p2);
		if (Cache.TryGetValue(key, out Sprite cached) && cached != null) {
			return cached;
		}

		Sprite rendered = PrefabThumbnailRenderer.RenderSprite(
			owner,
			TapeRoll.RollThumbViewDir,
			cameraRollDeg: TapeRoll.RollThumbRollDeg,
			padRatio: 0.04f,
			renderSize: 256
		);
		if (rendered != null) {
			rendered.hideFlags = HideFlags.HideAndDontSave;
			if (rendered.texture != null) rendered.texture.hideFlags = HideFlags.HideAndDontSave;
			Cache[key] = rendered;
			return rendered;
		}
		return owner.Thumbnail;
	}
}
