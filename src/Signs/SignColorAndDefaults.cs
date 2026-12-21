// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Signage.Icons;
using Signage.Networking;
using Signage.Paint;
using Signage.Pictures;
using Signage.Utilities;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Resolves sign default face content, background/foreground paint colours, and picture/LED lifecycle hooks.
/// </summary>
internal static class SignColorAndDefaults {
	/// <summary>Populates default sample content on a newly created sign or strip label when blank.</summary>
	internal static void ApplyInitialDefaults(SignController sign, Structure owner) {
		if (sign.FrontFace.HasIcon || sign.FrontFace.Arrow != ArrowDirection.None || !string.IsNullOrEmpty(sign.FrontFace.Text) || sign.FrontFace.HasLineBadge) {
			return;
		}

		if (sign.IsStationSign) {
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
		} else if (sign.IsIconSign) {
			sign.FrontFace.IconKey = IconRegistry.IsoW001Key;
			sign.FrontFace.Arrow = sign.LayoutMode == SignLayoutMode.IconArrow2x1 ? ArrowDirection.Right : ArrowDirection.None;
			sign.BackFace = sign.FrontFace.Mirrored();
		} else if (sign.IsStripLabel) {
			sign.FrontFace.Text = SignSurfaceResolver.ResolveDefaultStripText(owner);
		}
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
		if (swatchIdx >= 0) {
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
		return TextureUtility.GetCustomColorIndex(sign.OwnerStructure);
	}

	/// <summary>Returns the effective swatch index for the sign's outer casing/frame (<c>-1</c> when unpainted).</summary>
	internal static int ResolveFrameColorIndex(SignController sign) {
		if (sign.FrameColorIndex != SignController.InheritColorIndex) {
			return sign.FrameColorIndex;
		}
		return TextureUtility.GetCustomColorIndex(sign.OwnerStructure);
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
		TextureUtility.EnsureRendererPropertyDictionaries(owner);
	}

	/// <summary>Returns <c>true</c> while the game world is actively running.</summary>
	internal static bool IsWorldRunning() => GameManager.GameState == Assets.Scripts.GridSystem.GameState.Running;

	/// <summary>Unregisters a Picture Sign from <see cref="PictureStreamManager"/> on destruction.</summary>
	internal static void UnregisterPictureIfNeeded(SignController sign) {
		if (sign.IsPictureSign) PictureStreamManager.UnregisterSign(sign);
	}

	/// <summary>Synchronises the server-side Powered interactable on a backlit sign.</summary>
	internal static void SyncPoweredInteractable(Device owner, bool powered) =>
		SignFaceRenderer.SyncPoweredInteractable(owner, powered);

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
