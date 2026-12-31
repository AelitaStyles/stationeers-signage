// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Signage.Compat;
using Signage.Prefabs;
using Signage.TankLabels;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Resolves sign/label mesh surfaces, UV-space canvas dimensions, and default strip text
/// across vanilla Signs, Pipe Labels, Tank Labels, Cable Labels, Modular Consoles, and third-party APIs.
/// </summary>
internal static class SignSurfaceResolver {
	private const float DefaultStripLabelAspect = 2.5f;

	/// <summary>Returns <c>true</c> when <paramref name="owner"/> is a Modular Consoles label plate.</summary>
	internal static bool IsModularLabel(Structure owner) => ModularConsoleCompat.IsModularLabel(owner);

	/// <summary>Finds the front <see cref="MeshRenderer"/> and label material slot for a sign or strip label.</summary>
	internal static void ResolveFrontSurface(Structure owner, out MeshRenderer renderer, out int materialIndex) {
		if (owner is Sign sign) {
			renderer = sign.MeshRenderer;
			materialIndex = sign.materialLabelIndex;
			return;
		}
		if (owner is Label pipeLabel) {
			renderer = pipeLabel.MeshRenderer;
			materialIndex = pipeLabel.materialLabelIndex;
			return;
		}
		if (owner.TryGetComponent(out BannerFlagSurface bannerSurface)) {
			renderer = bannerSurface.EnsureRenderer(owner);
			materialIndex = renderer != null ? 0 : -1;
			return;
		}
		if (CableLabelsCompat.TryGetLabelSurface(owner as Device, out renderer, out materialIndex)) return;
		if (ModularConsoleCompat.TryGetLabelSurface(owner, out renderer, out materialIndex)) return;
		if (LabelSurfaceRegistry.TryGetSurface(owner, out renderer, out materialIndex)) return;

		renderer = null;
		materialIndex = -1;
	}

	/// <summary>Resolves the width-to-height aspect ratio of a strip, banner, or modular label surface.</summary>
	internal static float ResolveStripAspect(Structure owner, MeshRenderer frontRenderer, int frontMaterialIndex) {
		if (owner != null && owner.TryGetComponent(out BannerFlagSurface bannerSurface) && bannerSurface.BannerAspect > 0.05f) {
			return bannerSurface.BannerAspect;
		}
		if (LabelSurfaceRegistry.TryGetAspect(owner, out float customAspect)) {
			return customAspect;
		}
		bool isModular = IsModularLabel(owner);
		if (isModular && ModularConsoleCompat.TryGetLabelAspect(owner, out float modAspect)) {
			return modAspect;
		}
		return PrefabRegistryHelper.MeasureSubmeshUvAspect(
			frontRenderer,
			frontMaterialIndex,
			isModular ? 0.8f : 1.5f,
			isModular ? 8f : 5f,
			DefaultStripLabelAspect
		);
	}

	/// <summary>Resolves the display width-to-height aspect ratio of <paramref name="sign"/>'s face surface.</summary>
	internal static float ResolveSurfaceAspect(SignController sign) {
		if (sign == null) return 1f;
		if (sign.IsBanner || sign.IsStripLabel || sign.IsModularLabel) {
			return ResolveStripAspect(sign.OwnerStructure, sign.FrontFaceRenderer, sign.FrontMaterialIndex);
		}
		return sign.IsWide ? 2f : 1f;
	}

	/// <summary>Computes the backing texture resolution in pixels for <paramref name="sign"/>.</summary>
	internal static (int Width, int Height) GetCanvasSize(SignController sign) {
		if (sign.IsDecal) {
			int widthFactor = SignDecalRuntime.GetAspectWidthFactor(sign.DecalAspect);
			return (512 * widthFactor, 512);
		}
		if (!sign.IsStripLabel && !sign.IsModularLabel && !sign.IsBanner) {
			return (sign.IsWide ? 1024 : 512, 512);
		}
		bool isModular = sign.IsModularLabel;
		float aspect = ResolveStripAspect(sign.OwnerStructure, sign.FrontFaceRenderer, sign.FrontMaterialIndex);
		if (aspect < 0.85f) {
			int targetH = aspect < 0.35f ? 1536 : 1024;
			int portW = Mathf.Clamp(Mathf.RoundToInt(targetH * aspect / 4f) * 4, 256, 768);
			int portH = Mathf.Clamp(Mathf.RoundToInt(portW / aspect / 4f) * 4, 512, 1536);
			return (portW, portH);
		}
		if (isModular && aspect <= SignLayoutCalculator.SquareStripAspectThreshold) {
			int squareH = Mathf.Clamp(Mathf.RoundToInt(512f / aspect / 4f) * 4, 384, 704);
			return (512, squareH);
		}
		int minH = isModular ? 160 : 256;
		int height = Mathf.Clamp(Mathf.RoundToInt(1024f / aspect / 4f) * 4, minH, 512);
		int width = Mathf.Clamp(Mathf.RoundToInt(height * aspect / 4f) * 4, 512, 2048);
		return (width, height);
	}

	/// <summary>Returns the initial default label text for a newly placed strip or tank label.</summary>
	internal static string ResolveDefaultStripText(Structure owner) {
		if (owner is Label pipeLabel) return pipeLabel.DefaultString;
		if (owner == null) return string.Empty;
		if (owner.GetComponent<TankLabel>() != null) return "Tank Label";
		if (CableLabelsCompat.IsCableLabel(owner)) return "Cable Label";
		return owner.CustomName ?? owner.DisplayName ?? string.Empty;
	}

	/// <summary>Synchronises the vanilla <see cref="Sign._material"/> field with our instanced front material.</summary>
	internal static void SyncOwnerSignMaterial(Device owner, Material frontMaterial) {
		if (owner is Sign ownerSign && frontMaterial != null) {
			ownerSign._material = frontMaterial;
		}
	}
}
