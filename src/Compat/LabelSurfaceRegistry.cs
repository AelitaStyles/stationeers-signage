// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using Signage.Networking;
using Signage.Paint;
using Signage.Patches;
using Signage.Signs;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Registry allowing third-party mods to opt their own <see cref="Structure"/> types into Signage's
/// strip-label rendering, picker UI, embedded <c>world.xml</c> persistence, and multiplayer join sync.
/// </summary>
internal static class LabelSurfaceRegistry {
	/// <summary>Callback bundle registered by a third-party mod for a custom strip-label or banner structure type.</summary>
	private sealed class Registration {
		public Type TargetType;
		public Func<Component, MeshRenderer> GetRenderer;
		public Func<Component, int> GetMaterialIndex;
		public Func<Component, float> GetAspect;
		public bool UseBannerLayout;
		public bool AllowArrows = true;
		public Action<Component> OnDesignChanged;
	}

	private static readonly List<Registration> Registrations = new();

	/// <summary>
	/// Registers a custom <see cref="Structure"/> type and installs Harmony lifecycle hooks for it.
	/// </summary>
	public static bool Register(
		Type structureType,
		Func<Component, MeshRenderer> getRenderer,
		Func<Component, int> getMaterialIndex,
		Func<Component, float> getAspect = null,
		bool isBanner = false,
		bool allowArrows = true,
		Action<Component> onDesignChanged = null
	) {
		if (structureType == null
			|| !typeof(Structure).IsAssignableFrom(structureType)
			|| getRenderer == null
			|| getMaterialIndex == null) {
			return false;
		}

		Registration existing = FindRegistration(structureType);
		if (existing != null) {
			existing.GetRenderer = getRenderer;
			existing.GetMaterialIndex = getMaterialIndex;
			existing.GetAspect = getAspect;
			existing.UseBannerLayout = isBanner;
			existing.AllowArrows = allowArrows;
			existing.OnDesignChanged = onDesignChanged;
			return true;
		}

		Registrations.Add(new Registration {
			TargetType = structureType,
			GetRenderer = getRenderer,
			GetMaterialIndex = getMaterialIndex,
			GetAspect = getAspect,
			UseBannerLayout = isBanner,
			AllowArrows = allowArrows,
			OnDesignChanged = onDesignChanged
		});

		LabelSurfacePatches.InstallForType(structureType);
		return true;
	}

	/// <summary>Returns <c>true</c> if <paramref name="obj"/> matches a registered third-party label or banner structure.</summary>
	public static bool IsRegistered(object obj) => FindRegistrationForInstance(obj) != null;

	/// <summary>Returns <c>true</c> if <paramref name="obj"/> is registered as a full-banner canvas structure.</summary>
	public static bool IsBanner(object obj) => FindRegistrationForInstance(obj)?.UseBannerLayout == true;

	/// <summary>Returns <c>true</c> if <paramref name="obj"/> allows directional signage arrows (always <c>true</c> unless explicitly disabled).</summary>
	public static bool AllowsArrows(object obj) => FindRegistrationForInstance(obj)?.AllowArrows ?? true;

	/// <summary>Invokes the registered <c>OnDesignChanged</c> callback for <paramref name="structure"/>, if any.</summary>
	public static void NotifyDesignChanged(Structure structure) {
		Registration reg = FindRegistrationForInstance(structure);
		if (reg?.OnDesignChanged == null) {
			return;
		}
		try {
			reg.OnDesignChanged(structure);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"LabelSurfaceRegistry OnDesignChanged callback failed for {structure.GetType().Name}: {ex.Message}");
		}
	}

	/// <summary>Resolves the <see cref="MeshRenderer"/> and material index for a registered label structure.</summary>
	public static bool TryGetSurface(Structure structure, out MeshRenderer renderer, out int materialIndex) {
		renderer = null;
		materialIndex = -1;
		Registration reg = FindRegistrationForInstance(structure);
		if (reg == null) {
			return false;
		}
		try {
			renderer = reg.GetRenderer(structure);
			materialIndex = reg.GetMaterialIndex(structure);
			return renderer != null && materialIndex >= 0;
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"LabelSurfaceRegistry surface resolver failed for {structure.GetType().Name}: {ex.Message}");
			return false;
		}
	}

	/// <summary>Resolves an optional explicit width-to-height aspect ratio for a registered label structure.</summary>
	public static bool TryGetAspect(Structure structure, out float aspect) {
		aspect = 1f;
		Registration reg = FindRegistrationForInstance(structure);
		if (reg?.GetAspect == null) {
			return false;
		}
		try {
			float raw = reg.GetAspect(structure);
			if (!float.IsNaN(raw) && !float.IsInfinity(raw) && raw > 0.05f) {
				aspect = Mathf.Clamp(raw, 0.25f, 12f);
				return true;
			}
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"LabelSurfaceRegistry aspect resolver failed for {structure.GetType().Name}: {ex.Message}");
		}
		return false;
	}

	private static Registration FindRegistration(Type type) {
		for (int i = 0; i < Registrations.Count; i++) {
			if (Registrations[i].TargetType == type) {
				return Registrations[i];
			}
		}
		return null;
	}

	private static Registration FindRegistrationForInstance(object obj) {
		if (obj == null || Registrations.Count == 0) {
			return null;
		}
		for (int i = 0; i < Registrations.Count; i++) {
			if (Registrations[i].TargetType.IsInstanceOfType(obj)) {
				return Registrations[i];
			}
		}
		return null;
	}

	/// <summary>
	/// Installs Harmony patches for any third-party label types registered before Signage's <c>Awake</c> ran.
	/// </summary>
	internal static void InstallPendingPatches(Harmony harmony) {
		if (harmony == null) return;
		for (int i = 0; i < Registrations.Count; i++) {
			LabelSurfacePatches.InstallForType(Registrations[i].TargetType, harmony);
		}
	}

	/// <summary>
	/// Clears tracked patched types on plugin teardown so hot-reloads re-apply hooks cleanly.
	/// </summary>
	internal static void Shutdown() => LabelSurfacePatches.Shutdown();
}

/// <summary>
/// Harmony lifecycle and persistence hooks installed dynamically for types registered in <see cref="LabelSurfaceRegistry"/>.
/// </summary>
internal static class LabelSurfacePatches {
	private static readonly HashSet<Type> PatchedTypes = new();

	internal static void Shutdown() => PatchedTypes.Clear();

	internal static void InstallForType(Type targetType, Harmony harmony = null) {
		harmony ??= SignagePlugin.HarmonyInstance;
		if (harmony == null || !PatchedTypes.Add(targetType)) {
			return;
		}

		try {
			Type holder = typeof(LabelSurfacePatches);
			Action<string> warn = msg => SignagePlugin.Log?.LogWarning(msg);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "Awake"), postfix: nameof(AwakePostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "OnRenamed"), prefix: nameof(OnRenamedPrefix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "SerializeSave", Type.EmptyTypes), postfix: nameof(SerializeSavePostfix), logWarning: warn);
			SoftModCompat.TryPatch(harmony, holder, AccessTools.Method(targetType, "DeserializeSave", new[] { typeof(ThingSaveData) }), postfix: nameof(DeserializeSavePostfix), logWarning: warn);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"LabelSurfaceRegistry failed to patch {targetType.FullName}: {ex.Message}");
		}
	}

	private static void AwakePostfix(Thing __instance) {
		if (!LabelSurfaceRegistry.IsRegistered(__instance) || __instance is not Structure structure) return;
		SignLayoutMode mode = LabelSurfaceRegistry.IsBanner(__instance) ? SignLayoutMode.Banner : SignLayoutMode.StripLabel;
		SignPatches.AttachStripLabel(structure, layoutMode: mode);
	}

	private static bool OnRenamedPrefix(Thing __instance) {
		if (!LabelSurfaceRegistry.IsRegistered(__instance) || LabelSurfaceRegistry.IsBanner(__instance) || __instance is not Structure structure) return true;
		return SignPatches.HandleOnRenamed(structure);
	}

	private static void SerializeSavePostfix(Thing __instance, ref ThingSaveData __result) {
		if (!LabelSurfaceRegistry.IsRegistered(__instance) || __result == null || __instance.IsCursor) return;
		EmbeddedLabelPersistence.WriteSaveState(__result, __instance.GetComponent<SignController>(), "custom label");
	}

	private static void DeserializeSavePostfix(Thing __instance, ThingSaveData __0) {
		if (!LabelSurfaceRegistry.IsRegistered(__instance) || __instance is not Structure structure) return;
		SignController controller = structure.GetComponent<SignController>();
		if (controller == null) return;

		if (EmbeddedLabelPersistence.TryReadSaveState(__0, out SignSaveData embedded, "custom label")) {
			SignSerialization.ReadFromSaveData(controller, embedded);
		} else if (LabelSurfaceRegistry.IsBanner(__instance)) {
			controller.FrontPicture = SignController.NoPictureState;
		} else {
			controller.FrontFace.Text = structure.CustomName ?? structure.DisplayName ?? string.Empty;
		}
		controller.RefreshVisuals();
	}
}

/// <summary>
/// Helper for inspecting, copying, and clearing Signage designs across registered banner/sign structures
/// via <see cref="Api.SignageApi"/> without recursively re-triggering design-change callbacks.
/// </summary>
internal static class LabelSurfaceDesignHelper {
	/// <summary>Returns <c>true</c> when <paramref name="comp"/> carries visible face content, an active picture, or foreground/phosphor styling.</summary>
	public static bool HasDesign(Component comp) {
		SignController sign = comp != null ? comp.GetComponent<SignController>() : null;
		return sign != null
			&& (sign.HasActivePicture
				|| SignSerialization.HasVisibleFaceContent(sign.FrontFace)
				|| sign.SecondaryColorIndex >= 0
				|| sign.HasAnyPhosphor);
	}

	/// <summary>Copies sign face, picture, and paint/phosphor styling from <paramref name="sourceComp"/> to <paramref name="targetComp"/>.</summary>
	public static bool CopyDesign(Component sourceComp, Component targetComp, bool broadcast) {
		if (sourceComp == null || targetComp == null || ReferenceEquals(sourceComp, targetComp)) {
			return false;
		}
		SignController src = sourceComp.GetComponent<SignController>();
		SignController dst = ResolveTargetController(targetComp);
		if (src == null || dst == null) {
			return false;
		}

		dst.FrontPicture = src.FrontPicture;
		dst.BackPicture = src.BackPicture;
		dst.PrimaryPhosphor = src.PrimaryPhosphor;
		dst.SecondaryPhosphor = src.SecondaryPhosphor;
		dst.FrameColorIndex = src.FrameColorIndex;
		dst.BackPrimaryColorIndex = src.BackPrimaryColorIndex;
		dst.BackSecondaryColorIndex = src.BackSecondaryColorIndex;
		dst.BackPrimaryPhosphor = src.BackPrimaryPhosphor;
		dst.BackSecondaryPhosphor = src.BackSecondaryPhosphor;

		if (dst.IsBanner && !GameManager.IsBatchMode && dst.HasActivePicture) {
			SignRuntime.RegisterPictureIfNeeded(dst);
		}
		dst.ApplyConfig(src.FrontFace, src.BackFace, src.SecondaryColorIndex, broadcast: false);
		if (broadcast) {
			SignRuntime.BroadcastConfig(dst);
		}
		return true;
	}

	/// <summary>Resets <paramref name="targetComp"/>'s banner/sign design back to blank defaults.</summary>
	public static bool ClearDesign(Component targetComp, bool broadcast) {
		SignController dst = ResolveTargetController(targetComp);
		if (dst == null) {
			return false;
		}

		dst.FrontPicture = SignController.NoPictureState;
		dst.BackPicture = SignController.NoPictureState;
		dst.PrimaryPhosphor = PhosphorColorId.None;
		dst.SecondaryPhosphor = PhosphorColorId.None;
		dst.FrameColorIndex = SignController.InheritColorIndex;
		dst.BackPrimaryColorIndex = SignController.InheritColorIndex;
		dst.BackSecondaryColorIndex = SignController.InheritColorIndex;
		dst.BackPrimaryPhosphor = PhosphorColorId.None;
		dst.BackSecondaryPhosphor = PhosphorColorId.None;

		dst.ApplyConfig(SignFaceState.Blank, SignFaceState.Blank, secondaryColorIndex: -1, broadcast: false);
		if (broadcast) {
			SignRuntime.BroadcastConfig(dst);
		}
		return true;
	}

	private static SignController ResolveTargetController(Component comp) {
		if (comp == null) {
			return null;
		}
		SignController existing = comp.GetComponent<SignController>();
		if (existing != null) {
			return existing;
		}
		return comp is Structure structure
			? SignageJoinStateSerializer.ResolveOrAttachSignController(structure)
			: null;
	}
}
