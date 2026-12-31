// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Signage.Compat;
using Signage.Icons;
using Signage.Networking;
using Signage.Paint;
using Signage.Pictures;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Provides default sign content, face/frame colour resolution, lifecycle bridges, and device-to-controller lookup.
/// </summary>
internal static class SignRuntime {
	/// <summary>Populates default sample content on a newly created sign or strip label when blank.</summary>
	internal static void ApplyInitialDefaults(SignController sign, Structure owner) {
		if (SignSerialization.HasVisibleFaceContent(sign.FrontFace)) return;

		if (sign.IsStationSign) {
			ApplyStationDefault(sign);
		} else if (sign.IsBanner) {
			sign.FrontPicture = SignController.NoPictureState;
		} else if (sign.IsDecal) {
			SignDecalRuntime.ApplyInitialDefaults(sign);
		} else if (sign.IsIconSign) {
			sign.FrontFace.IconKey = IconRegistry.IsoW001Key;
			sign.FrontFace.Arrow = sign.LayoutMode == SignLayoutMode.IconArrow2x1 ? ArrowDirection.Right : ArrowDirection.None;
			sign.BackFace = sign.FrontFace.Mirrored();
		} else if (sign.IsStripLabel) {
			sign.FrontFace.Text = SignSurfaceResolver.ResolveDefaultStripText(owner);
		}
	}

	private static void ApplyStationDefault(SignController sign) {
		SignFaceState sample = new() {
			Enabled = true,
			IconKey = string.Empty,
			Arrow = ArrowDirection.None,
			Text = "STATION",
			BadgeColorIndex = TransitPalette.DefaultIndex,
			BadgeCode = "LINE 1"
		};
		sign.FrontFace = sample;
		sign.BackFace = sample;
	}

	/// <summary>Returns the painted or phosphor background colour for <paramref name="sign"/>'s front or back face.</summary>
	internal static Color ResolveBackgroundColor(SignController sign, bool isBackFace = false) {
		PhosphorColorId phosphor = isBackFace && sign.IsFlagSign
			? sign.ResolveBackPrimaryPhosphor()
			: sign.PrimaryPhosphor;
		if (phosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(phosphor);
		}
		int swatchIdx = ResolveFacePrimarySwatchIndex(sign, isBackFace);
		if (swatchIdx >= 0 && GameManager.IsValidColor(swatchIdx)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(swatchIdx);
			if (swatch != null) return swatch.Color;
		}
		return new Color(0.14f, 0.17f, 0.21f, 1f);
	}

	/// <summary>Returns the swatch index for the front or back face (<c>-1</c> when unpainted).</summary>
	internal static int ResolveFacePrimarySwatchIndex(SignController sign, bool isBackFace) {
		if (isBackFace && sign.IsFlagSign && sign.HasIndependentBackPaint) {
			return sign.BackPrimaryColorIndex;
		}
		return PrefabTextureHelper.GetCustomColorIndex(sign.OwnerStructure);
	}

	/// <summary>Returns the effective swatch index for the sign's outer casing/frame (<c>-1</c> when unpainted).</summary>
	internal static int ResolveFrameColorIndex(SignController sign) {
		if (sign.FrameColorIndex != SignController.InheritColorIndex) {
			return sign.FrameColorIndex;
		}
		return PrefabTextureHelper.GetCustomColorIndex(sign.OwnerStructure);
	}

	/// <summary>Returns the optional foreground paint or secondary phosphor override colour, or <c>null</c> for auto contrast.</summary>
	internal static Color? ResolveForegroundOverrideColor(SignController sign, bool isBackFace = false) {
		PhosphorColorId phosphor = isBackFace && sign.IsFlagSign
			? sign.ResolveBackSecondaryPhosphor()
			: sign.SecondaryPhosphor;
		if (phosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(phosphor);
		}
		int secIdx = isBackFace && sign.IsFlagSign && sign.HasIndependentBackPaint
			? sign.BackSecondaryColorIndex
			: sign.SecondaryColorIndex;
		if (secIdx >= 0 && GameManager.IsValidColor(secIdx)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(secIdx);
			if (swatch != null) return swatch.Color;
		}
		return null;
	}

	/// <summary>Resolves the owner's front label surface and ensures ThingRenderer property dictionaries are initialised.</summary>
	internal static void PrepareOwnerSurface(SignController sign, Structure owner, out MeshRenderer mr, out int matIdx) {
		SignSurfaceResolver.ResolveFrontSurface(owner, out mr, out matIdx);
		PrefabRegistryHelper.EnsureRendererPropertyDictionaries(owner);
	}

	/// <summary>Returns <c>true</c> while the game world is actively running.</summary>
	internal static bool IsWorldRunning() => GameManager.GameState == Assets.Scripts.GridSystem.GameState.Running;

	/// <summary>Registers a Picture Sign or Banner with <see cref="PictureStreamManager"/> for proximity streaming.</summary>
	internal static void RegisterPictureIfNeeded(SignController sign) {
		if (sign.IsPictureSign || sign.IsBanner) PictureStreamManager.RegisterSign(sign);
	}

	/// <summary>Unregisters a Picture Sign or Banner from <see cref="PictureStreamManager"/> on destruction.</summary>
	internal static void UnregisterPictureIfNeeded(SignController sign) {
		if (sign.IsPictureSign || sign.IsBanner) PictureStreamManager.UnregisterSign(sign);
	}

	/// <summary>Synchronises the server-side Powered interactable on a backlit sign.</summary>
	internal static void SyncPoweredInteractable(Device owner, bool powered) =>
		SignFaceRenderer.SyncPoweredInteractable(owner, powered);

	/// <summary>Resizes a flush-mounted sign decal's quad and selection collider.</summary>
	internal static void UpdateDecalDimensions(SignController sign) =>
		SignDecalRuntime.UpdateDimensions(sign);

	/// <summary>Updates the custom casing atlas material and battery LED state on <paramref name="sign"/>.</summary>
	internal static void ApplyCasingMaterial(SignController sign) =>
		SignFaceRenderer.ApplyCasingMaterial(sign);

	/// <summary>Returns <c>true</c> when <paramref name="owner"/> is a Modular Consoles label plate.</summary>
	internal static bool IsModularLabel(Structure owner) =>
		SignSurfaceResolver.IsModularLabel(owner);

	/// <summary>Returns <c>true</c> when <paramref name="owner"/> is alive and not being destroyed.</summary>
	internal static bool IsOwnerAlive(Structure owner) =>
		ThingLifetime.IsAlive(owner);

	/// <summary>Broadcasts <paramref name="sign"/>'s configuration to connected multiplayer peers.</summary>
	internal static void BroadcastConfig(SignController sign) =>
		SignageNetwork.SendSignConfig(sign);

	/// <summary>Returns <c>true</c> if <paramref name="sign"/> permits directional signage arrows.</summary>
	internal static bool AllowsArrows(SignController sign) =>
		sign != null && !sign.IsStationSign && LabelSurfaceRegistry.AllowsArrows(sign.OwnerStructure);

	/// <summary>Clears any directional arrow from <paramref name="sign"/> when its structure disables arrows.</summary>
	internal static void SanitizeArrowsIfDisallowed(SignController sign) {
		if (sign != null && !AllowsArrows(sign)) {
			sign.FrontFace.Arrow = ArrowDirection.None;
			sign.BackFace.Arrow = ArrowDirection.None;
		}
	}

	/// <summary>Notifies any third-party design-change listener registered for <paramref name="sign"/>'s structure.</summary>
	internal static void NotifyDesignChanged(SignController sign) {
		if (sign?.OwnerStructure != null) {
			LabelSurfaceRegistry.NotifyDesignChanged(sign.OwnerStructure);
		}
	}

	private static readonly ConcurrentDictionary<Device, SignController> ControllersByDevice = new();

	/// <summary>Clears the thread-safe device-to-controller lookup table on world unload.</summary>
	internal static void ClearControllerLookup() => ControllersByDevice.Clear();

	/// <summary>Registers <paramref name="sign"/> for thread-safe lookup by its owning <see cref="Device"/>.</summary>
	internal static void RegisterController(Device owner, SignController sign) => ControllersByDevice[owner] = sign;

	/// <summary>Removes <paramref name="owner"/> from the device-to-controller lookup table.</summary>
	internal static void UnregisterController(Device owner) => ControllersByDevice.TryRemove(owner, out _);

	/// <summary>Thread-safely retrieves the <see cref="SignController"/> attached to <paramref name="owner"/>.</summary>
	internal static bool TryGetController(Device owner, out SignController sign) {
		if (owner == null) {
			sign = null;
			return false;
		}
		return ControllersByDevice.TryGetValue(owner, out sign);
	}
}

/// <summary>
/// Runtime defaults, ink colour resolution, and quad/collider scaling helpers for flush-mounted sign decals.
/// </summary>
internal static class SignDecalRuntime {
	/// <summary>Returns the width-to-height multiplier (1, 2, or 3) for <paramref name="aspect"/>.</summary>
	internal static int GetAspectWidthFactor(SignDecalAspect aspect) => aspect switch {
		SignDecalAspect.Ratio1x1 => 1,
		SignDecalAspect.Ratio1x3 => 3,
		_ => 2
	};

	/// <summary>Populates default visible content on a newly placed sign decal.</summary>
	internal static void ApplyInitialDefaults(SignController sign) {
		sign.FrontFace.Text = "DECAL";
		sign.FrontFace.IconKey = string.Empty;
		sign.FrontFace.Arrow = ArrowDirection.None;
	}

	/// <summary>Returns the painted or phosphor ink colour for a transparent flush-mounted sign decal.</summary>
	internal static Color ResolveInkColor(SignController sign) {
		if (sign.PrimaryPhosphor != PhosphorColorId.None) {
			return PhosphorPalette.GetDaylightColor(sign.PrimaryPhosphor);
		}
		int swatchIdx = PrefabTextureHelper.GetCustomColorIndex(sign.OwnerStructure);
		if (swatchIdx >= 0 && GameManager.IsValidColor(swatchIdx)) {
			ColorSwatch swatch = GameManager.GetColorSwatch(swatchIdx);
			if (swatch != null) return swatch.Color;
		}
		return new Color(0.96f, 0.97f, 0.98f, 1f);
	}

	/// <summary>Resizes a flush-mounted sign decal's quad transform and selection collider to match scale and aspect ratio.</summary>
	internal static void UpdateDimensions(SignController sign) {
		if (sign == null || !sign.IsDecal) return;
		float scale = SignSerialization.ClampDecalScale(sign.DecalScale);
		sign.DecalScale = scale;
		SignDecalAspect aspect = sign.DecalAspect;

		float height = SignController.BaseDecalHeight * scale;
		float width = height * GetAspectWidthFactor(aspect);
		float centerX = aspect == SignDecalAspect.Ratio1x2 ? sign.DecalOffset1x2X : 0f;

		Transform quad = sign.FrontFaceRenderer != null
			? sign.FrontFaceRenderer.transform
			: sign.transform.Find("FlushDecalQuad");
		if (quad != null) {
			Vector3 pos = quad.localPosition;
			quad.localPosition = new Vector3(centerX, pos.y, pos.z);
			quad.localScale = new Vector3(width, height, 1f);
		}

		BoxCollider col = ComponentLookup.FindBoxCollider(sign);
		if (col != null) {
			Vector3 center = col.center;
			col.center = new Vector3(centerX, center.y, center.z);
			col.size = new Vector3(width, height, 0.02f);
			if (sign.OwnerStructure != null) {
				sign.OwnerStructure.Bounds = new Bounds(col.center, col.size);
			}
		}
	}
}
