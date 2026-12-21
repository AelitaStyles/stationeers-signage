// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using HarmonyLib;
using Signage.Circuitboards;
using Signage.Compat;
using Signage.Doors;
using Signage.Icons;
using Signage.Networking;
using Signage.Paint;
using Signage.Patches;
using Signage.Pictures;
using Signage.Prefabs;
using Signage.Signs;
using Signage.UI;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using Stationeers.UiKit;

namespace Signage;

/// <summary>
/// Wires Signage's world-lifecycle, prefab-clear, shutdown, and optional mod compatibility callbacks.
/// </summary>
internal static class SignageLifecycle {
	/// <summary>
	/// Registers all world-load, world-unload, prefab-clear, and plugin-shutdown hooks on <paramref name="lifecycle"/>.
	/// </summary>
	internal static void RegisterCallbacks(ModLifecycle lifecycle) {
		lifecycle.Clear();

		lifecycle.OnPrefabsLoaded(PrefabRegistry.RegisterAllPrefabs);
		lifecycle.OnBeforePopulateInputPrefabs(PrefabRegistry.RegisterAllPrefabs);
		lifecycle.OnInputPrefabsPopulated(PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails);
		lifecycle.OnBeforeStationpediaInitialize(OnBeforeStationpediaInitialize);
		lifecycle.OnClearWorld(() => SignPickerUI.Close());
		lifecycle.OnClearWorld(DoorLabelUI.Close);
		lifecycle.OnClearWorld(() => PicturePickerUI.Close(force: true));
		lifecycle.OnClearWorld(SignageNetwork.ClearSessionState);
		lifecycle.OnClearWorld(PhosphorSimulationManager.ClearSessionState);
		lifecycle.OnClearWorld(PictureStreamManager.ClearSessionState);
		lifecycle.OnClearWorld(CircuitboardBase.ClearSessionState);
		lifecycle.OnClearWorld(SignController.ClearSessionState);
		lifecycle.OnClearWorld(ModularConsoleCompat.ClearSessionState);
		lifecycle.OnClearWorld(PlacementPatches.ClearSessionState);

		lifecycle.OnClearPrefabs(PrefabRegistry.Reset);
		lifecycle.OnClearPrefabs(DoorHazardMaterialBuilder.Reset);

		// ModLifecycle.RunShutdown executes in reverse registration order.
		lifecycle.OnShutdown(TextPromptModal.Shutdown);
		lifecycle.OnShutdown(ConfirmModal.Shutdown);
		lifecycle.OnShutdown(ModularConsoleCompat.ClearSessionState);
		lifecycle.OnShutdown(SprayerMkIICompat.Shutdown);
		lifecycle.OnShutdown(SignController.ClearSessionState);
		lifecycle.OnShutdown(CircuitboardBase.ClearSessionState);
		lifecycle.OnShutdown(PictureStreamManager.Shutdown);
		lifecycle.OnShutdown(PhosphorSimulationManager.Shutdown);
		lifecycle.OnShutdown(SignageNetwork.ClearSessionState);
		lifecycle.OnShutdown(SignCircuitboard.ClearStaticResources);
		lifecycle.OnShutdown(TransitMapCircuitboard.ClearStaticResources);
		lifecycle.OnShutdown(SignTextRenderer.Shutdown);
		lifecycle.OnShutdown(IconRegistry.Shutdown);
		lifecycle.OnShutdown(SignageAssets.Shutdown);
		lifecycle.OnShutdown(PrefabRegistry.Reset);
		lifecycle.OnShutdown(PrefabLocalization.Reset);
		lifecycle.OnShutdown(PicturePickerUI.Shutdown);
		lifecycle.OnShutdown(SignPickerUI.Shutdown);
		lifecycle.OnShutdown(DoorLabelUI.Shutdown);
		lifecycle.OnShutdown(DoorLabelIcon.Shutdown);
		lifecycle.OnShutdown(DoorHazardMaterialBuilder.Reset);
		lifecycle.OnShutdown(LabelSurfaceRegistry.Shutdown);
	}

	/// <summary>
	/// Installs optional third-party mod compatibility patches and any deferred label registrations.
	/// </summary>
	internal static void InstallCompatHooks(Harmony harmony) {
		CableLabelsCompat.TryInstall(harmony);
		ModularConsoleCompat.TryInstall(harmony);
		SprayerMkIICompat.TryInitialize();
		LabelSurfaceRegistry.InstallPendingPatches(harmony);
	}

	private static void OnBeforeStationpediaInitialize() {
		PrefabRegistry.RegisterAllPrefabs();
		PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails();
	}
}
