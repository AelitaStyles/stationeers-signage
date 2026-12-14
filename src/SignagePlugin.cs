// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using Assets.Scripts.Objects;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using LaunchPadBooster;
using Signage.Circuitboards;
using Signage.Compat;
using Signage.Config;
using Signage.Doors;
using Signage.Icons;
using Signage.Networking;
using Signage.Paint;
using Signage.Patches;
using Signage.Pictures;
using Signage.Prefabs;
using Signage.Signs;
using Signage.Tape;
using Signage.UI;
using Stationeers.ModKit;
using Stationeers.PrefabKit;
using Stationeers.UiKit;
using StationeersMods.Interface;

namespace Signage;

/// <summary>
/// BepInEx / StationeersLaunchPad entry point for the Signage mod.
/// </summary>
[StationeersMod(PluginGuid, PluginName, PluginVersion)]
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class SignagePlugin : BaseUnityPlugin {
	public const string PluginGuid = ThisAssembly.ModInfo.AssemblyGuid;
	public const string PluginName = ThisAssembly.ModInfo.AssemblyName;
	public const string PluginVersion = ThisAssembly.ModInfo.Version;
	public const string PluginVersionGit = ThisAssembly.ModInfo.VersionGit;
	public static readonly string PluginBuildTime =
		ThingLifetime.ParseBuildTime(ThisAssembly.ModInfo.BuiltTime)
			.ToLocalTime()
			.ToString("o", CultureInfo.InvariantCulture);

	internal static ManualLogSource Log { get; private set; }
	internal static Mod BoosterMod { get; private set; }
	internal static Harmony HarmonyInstance { get; private set; }
	internal static ModLifecycle Lifecycle { get; } = new();

	private void Awake() {
		Log = Logger;
		RegisterLifecycleCallbacks();

		try {
			Log.LogInfo(
				$"Awake (Guid: {PluginGuid}, Version: {PluginVersionGit}, BuildTime: {PluginBuildTime})"
			);

			SignageConfig.Bind(Config);
			SignageUploadCommand.Register();
			PictureCache.EnsureFoldersExist();
			IconRegistry.Initialize();
			BuiltinPictureRegistry.EnsureEmbeddedBuiltinsLoaded();

			BoosterMod = new Mod(PluginGuid, PluginVersion);
			BoosterMod.AddSaveDataType<SignSaveData>();
			BoosterMod.AddSaveDataType<SignagePictureSaveData>();
			BoosterMod.AddSaveDataType<TapeStripSaveData>();
			BoosterMod.AddSaveDataType<TapeRollSaveData>();
			BoosterMod.AddSaveDataType<SignageCircuitboardSaveData>();
			SignageNetwork.Register(BoosterMod);

			HarmonyInstance = new Harmony(PluginGuid);
			HarmonyInstance.PatchAll();
			Lifecycle.Patch(HarmonyInstance, ex => Log?.LogError($"Error during lifecycle callback: {ex}"));
			CableLabelsCompat.TryInstall(HarmonyInstance);
			ModularConsoleCompat.TryInstall(HarmonyInstance);
			SprayerMkIICompat.TryInitialize();
			LabelSurfaceRegistry.InstallPendingPatches(HarmonyInstance);
		} catch (Exception ex) {
			Log.LogError($"Error during Awake: {ex}");
		}
	}

	private void OnDestroy() {
		Log.LogInfo($"OnDestroy (Version: {PluginVersionGit})");
		Lifecycle.RunShutdown(ex => Log?.LogError($"Error during OnDestroy: {ex}"));
		Lifecycle.Clear();
		HarmonyInstance?.UnpatchSelf();
		HarmonyInstance = null;
	}

	private static void RegisterLifecycleCallbacks() {
		Lifecycle.Clear();

		Lifecycle.OnPrefabsLoaded(PrefabRegistry.RegisterAllPrefabs);
		Lifecycle.OnClearWorld(() => SignPickerUI.Close());
		Lifecycle.OnClearWorld(DoorLabelUI.Close);
		Lifecycle.OnClearWorld(() => PicturePickerUI.Close(force: true));
		Lifecycle.OnClearWorld(SignageNetwork.ClearSessionState);
		Lifecycle.OnClearWorld(PhosphorSimulationManager.ClearSessionState);
		Lifecycle.OnClearWorld(PictureStreamManager.ClearSessionState);
		Lifecycle.OnClearWorld(CircuitboardBase.ClearSessionState);
		Lifecycle.OnClearWorld(SignController.ClearSessionState);
		Lifecycle.OnClearWorld(ModularConsoleCompat.ClearSessionState);
		Lifecycle.OnClearWorld(PlacementPatches.ClearSessionState);

		Lifecycle.OnClearPrefabs(PrefabRegistry.Reset);

		// ModLifecycle.RunShutdown executes in reverse registration order.
		Lifecycle.OnShutdown(TextPromptModal.Shutdown);
		Lifecycle.OnShutdown(ConfirmModal.Shutdown);
		Lifecycle.OnShutdown(ModularConsoleCompat.ClearSessionState);
		Lifecycle.OnShutdown(SprayerMkIICompat.Shutdown);
		Lifecycle.OnShutdown(SignController.ClearSessionState);
		Lifecycle.OnShutdown(CircuitboardBase.ClearSessionState);
		Lifecycle.OnShutdown(PictureStreamManager.Shutdown);
		Lifecycle.OnShutdown(PhosphorSimulationManager.Shutdown);
		Lifecycle.OnShutdown(SignageNetwork.ClearSessionState);
		Lifecycle.OnShutdown(SignCircuitboard.ClearStaticResources);
		Lifecycle.OnShutdown(TransitMapCircuitboard.ClearStaticResources);
		Lifecycle.OnShutdown(SignTextRenderer.Shutdown);
		Lifecycle.OnShutdown(IconRegistry.Shutdown);
		Lifecycle.OnShutdown(SignageAssetBundle.Shutdown);
		Lifecycle.OnShutdown(PrefabRegistry.Reset);
		Lifecycle.OnShutdown(PrefabLocalization.Reset);
		Lifecycle.OnShutdown(PicturePickerUI.Shutdown);
		Lifecycle.OnShutdown(SignPickerUI.Shutdown);
		Lifecycle.OnShutdown(DoorLabelUI.Shutdown);
		Lifecycle.OnShutdown(DoorLabelIcon.Shutdown);
		Lifecycle.OnShutdown(LabelSurfaceRegistry.Shutdown);
	}
}
