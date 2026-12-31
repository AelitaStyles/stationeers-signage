// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using HarmonyLib;
using Signage.Circuitboards;
using Signage.Compat;
using Signage.Core;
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
using Stationeers.ScreenKit;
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
		lifecycle.OnPrefabsLoaded(() => MonorailTrainSignCompat.TryInstall(SignagePlugin.HarmonyInstance));
		lifecycle.OnBeforePopulateInputPrefabs(PrefabRegistry.RegisterAllPrefabs);
		lifecycle.OnInputPrefabsPopulated(PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails);
		lifecycle.OnBeforeStationpediaInitialize(OnBeforeStationpediaInitialize);
		SignageKitLifecycle.RegisterHooks(lifecycle);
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
		lifecycle.OnClearPrefabs(DoorLabelTmpOverlay.Shutdown);
		lifecycle.OnClearPrefabs(DoorHazardMaterialBuilder.Reset);

		// ModLifecycle.RunShutdown executes in reverse registration order.
		SignageKitLifecycle.RegisterShutdown(lifecycle);
		SignageCompatLifecycle.RegisterShutdown(lifecycle);
		lifecycle.OnShutdown(SignController.ClearSessionState);
		lifecycle.OnShutdown(CircuitboardBase.ClearSessionState);
		lifecycle.OnShutdown(PictureStreamManager.Shutdown);
		lifecycle.OnShutdown(PhosphorSimulationManager.Shutdown);
		lifecycle.OnShutdown(SignageNetwork.ClearSessionState);
		lifecycle.OnShutdown(SignageNetwork.Shutdown);
		lifecycle.OnShutdown(SignCircuitboard.ClearStaticResources);
		lifecycle.OnShutdown(TransitMapCircuitboard.ClearStaticResources);
		lifecycle.OnShutdown(SignTextRenderer.Shutdown);
		lifecycle.OnShutdown(IconRegistry.Shutdown);
		lifecycle.OnShutdown(SignageAssets.Shutdown);
		lifecycle.OnShutdown(PrefabRegistry.Reset);
		lifecycle.OnShutdown(PicturePickerUI.Shutdown);
		lifecycle.OnShutdown(SignPickerUI.Shutdown);
		lifecycle.OnShutdown(DoorLabelUI.Shutdown);
		lifecycle.OnShutdown(DoorLabelIcon.Shutdown);
		lifecycle.OnShutdown(DoorLabelTmpOverlay.Shutdown);
		lifecycle.OnShutdown(DoorHazardMaterialBuilder.Reset);
	}

	/// <summary>
	/// Installs optional third-party mod compatibility patches and any deferred label registrations.
	/// </summary>
	internal static void InstallCompatHooks(Harmony harmony) =>
		SignageCompatLifecycle.InstallCompatHooks(harmony);

	private static void OnBeforeStationpediaInitialize() {
		PrefabRegistry.RegisterAllPrefabs();
		PrefabThumbnailRenderer.SyncAllInputPrefabsThumbnails();
	}
}

/// <summary>
/// Registers shared PrefabKit and UiKit shutdown hooks for Signage.
/// </summary>
internal static class SignageKitLifecycle {
	/// <summary>Registers shared recipe and paint-refresh hooks on <paramref name="lifecycle"/>.</summary>
	internal static void RegisterHooks(ModLifecycle lifecycle) {
		lifecycle.OnGenerateRecipeList(RecipeInjector.InjectRecipes);
		lifecycle.OnCustomColorChanged(SignSaveAndColorPatches.RefreshOnColorChange);
		lifecycle.OnCustomColorChanged(TapePatches.RefreshTapeColors);
	}

	/// <summary>Registers kit teardown callbacks on <paramref name="lifecycle"/>.</summary>
	internal static void RegisterShutdown(ModLifecycle lifecycle) {
		lifecycle.OnShutdown(ScreenKit.Shutdown);
		lifecycle.OnShutdown(UiKit.Shutdown);
		lifecycle.OnShutdown(StandaloneCircuitboardHelper.Shutdown);
		lifecycle.OnShutdown(PrefabLocalization.Reset);
	}
}

/// <summary>
/// Installs and tears down optional third-party compatibility bridges and console commands.
/// </summary>
internal static class SignageCompatLifecycle {
	/// <summary>Installs optional third-party mod compatibility patches and deferred registrations.</summary>
	internal static void InstallCompatHooks(Harmony harmony) {
		CableLabelsCompat.TryInstall(harmony);
		ModularConsoleCompat.TryInstall(harmony);
		MonorailTrainSignCompat.TryInstall(harmony);
		SprayerMkIICompat.TryInitialize();
		LabelSurfaceRegistry.InstallPendingPatches(harmony);
	}

	/// <summary>Registers compatibility and command teardown callbacks on <paramref name="lifecycle"/>.</summary>
	internal static void RegisterShutdown(ModLifecycle lifecycle) {
		lifecycle.OnShutdown(CableLabelsCompat.Shutdown);
		lifecycle.OnShutdown(ModularConsoleCompat.Shutdown);
		lifecycle.OnShutdown(MonorailTrainSignCompat.Shutdown);
		lifecycle.OnShutdown(MonorailTopologyReader.Shutdown);
		lifecycle.OnShutdown(MonorailCompat.Shutdown);
		lifecycle.OnShutdown(SprayerMkIICompat.Shutdown);
		lifecycle.OnShutdown(LabelSurfaceRegistry.Shutdown);
	}
}
