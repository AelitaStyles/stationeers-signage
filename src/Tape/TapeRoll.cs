// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Signage.Paint;
using Signage.Prefabs;
using Signage.Utilities;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Tape;

/// <summary>
/// Attached to tape roll kit items (ItemKitTape, ItemKitHazardTape, ItemKitChevronTape) so the roll
/// can be spray-painted and pass its colour and phosphor channels to every strip placed from it.
/// </summary>
public class TapeRoll : MonoBehaviour, ITapeColorChannels {
	public TapeStyle RollStyle = TapeStyle.Solid;
	public int SecondaryColorIndex { get; set; } = -1;
	public PhosphorColorId PrimaryPhosphor { get; set; } = PhosphorColorId.None;
	public PhosphorColorId SecondaryPhosphor { get; set; } = PhosphorColorId.None;

	public bool SupportsSecondary => RollStyle != TapeStyle.Solid;

	private Thing _owner;
	private readonly HashSet<Material> _ownedMaterials = new();

	internal static readonly Vector3 RollThumbViewDir = new(-0.45f, 0.78f, 0.44f);
	internal const float RollThumbRollDeg = -22f;
	private static readonly Dictionary<(TapeStyle style, int c1, int c2, PhosphorColorId p1, PhosphorColorId p2), Sprite> RollThumbnailCache = new();

	/// <summary>
	/// Destroys cached dynamically rendered tape roll thumbnail sprites and textures on <see cref="Prefab.Clear"/> or teardown.
	/// </summary>
	internal static void ResetThumbnailCache() {
		foreach (Sprite sprite in RollThumbnailCache.Values) {
			if (sprite == null) continue;
			Texture2D tex = sprite.texture;
			Destroy(sprite);
			if (tex != null) Destroy(tex);
		}
		RollThumbnailCache.Clear();
	}

	private void Awake() {
		_owner = GetComponent<Thing>();
		TextureUtility.EnsureRendererPropertyDictionaries(_owner);
		RefreshColors();
	}

	private void OnDestroy() {
		foreach (Material mat in _ownedMaterials) {
			if (mat != null) {
				Destroy(mat);
			}
		}
		_ownedMaterials.Clear();
	}

	/// <summary>
	/// Updates the 3D roll's surface/side materials and refreshes its inventory slot icon if visible.
	/// </summary>
	public void RefreshColors() {
		if (GameManager.IsBatchMode) return;
		_owner ??= GetComponent<Thing>();
		if (_owner == null) return;

		int colorIdx = TextureUtility.GetCustomColorIndex(_owner);
		Color? painted = colorIdx >= 0 ? GameManager.GetColorSwatch(colorIdx)?.Color : null;
		int secIdx = TapeStrip.ResolveSecondaryColor(SecondaryColorIndex, out Color? secondary);
		PhosphorColorId p1 = PrimaryPhosphor;
		PhosphorColorId p2 = SupportsSecondary ? SecondaryPhosphor : PhosphorColorId.None;

		Color sideColor;
		Color sideGlowColor = Color.black;
		if (p1 != PhosphorColorId.None) {
			sideColor = PhosphorPalette.GetDaylightColor(p1);
			sideGlowColor = PhosphorPalette.GetGlowColor(p1);
		} else if (SupportsSecondary) {
			if (secondary.HasValue || p2 != PhosphorColorId.None) {
				sideColor = painted ?? TapeStrip.DefaultDaylight;
			} else if (painted.HasValue) {
				sideColor = TextureUtility.GetLuminance(painted.Value) > 0.52f ? painted.Value : TapeStrip.DefaultDaylight;
			} else {
				sideColor = TapeStrip.DefaultDaylight;
			}
		} else {
			sideColor = painted ?? TapeStrip.DefaultDaylight;
		}

		(Texture2D patternTex, Texture2D patternMask) = SupportsSecondary
			? TapeStrip.GetOrCreatePatternTextures(RollStyle, colorIdx, painted, secIdx, secondary, p1, p2)
			: (null, null);

		TapeRollModelLoader.ApplyRollMaterials(gameObject, SupportsSecondary, sideColor, sideGlowColor, p1, p2, patternTex, patternMask, _ownedMaterials);

		if (_owner is DynamicThing dt && dt.ParentSlot?.Display?.DisplayImage != null) {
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
		if (GameManager.IsBatchMode) return _owner?.Thumbnail;
		_owner ??= GetComponent<Thing>();
		if (_owner == null) return null;

		int c1 = TextureUtility.GetCustomColorIndex(_owner);
		int c2 = SupportsSecondary ? SecondaryColorIndex : -1;
		PhosphorColorId p1 = PrimaryPhosphor;
		PhosphorColorId p2 = SupportsSecondary ? SecondaryPhosphor : PhosphorColorId.None;

		if (c1 < 0 && c2 < 0 && p1 == PhosphorColorId.None && p2 == PhosphorColorId.None) {
			return _owner.Thumbnail;
		}

		var key = (RollStyle, c1, c2, p1, p2);
		if (RollThumbnailCache.TryGetValue(key, out Sprite cached) && cached != null) {
			return cached;
		}

		Sprite rendered = PrefabThumbnailRenderer.RenderSprite(_owner, RollThumbViewDir, cameraRollDeg: RollThumbRollDeg, padRatio: 0.04f, renderSize: 256);
		if (rendered != null) {
			RollThumbnailCache[key] = rendered;
			return rendered;
		}
		return _owner.Thumbnail;
	}
}
