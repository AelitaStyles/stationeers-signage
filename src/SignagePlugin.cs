// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Objects;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using LaunchPadBooster;
using Signage.Circuitboards;
using Signage.Compat;
using Signage.Config;
using Signage.Icons;
using Signage.Networking;
using Signage.Pictures;
using Signage.Prefabs;
using Signage.Signs;
using Signage.Tape;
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
	public static readonly string PluginBuildTime = DateTime.Parse(ThisAssembly.ModInfo.BuiltTime).ToLocalTime().ToString("o");

	internal static ManualLogSource Log { get; private set; }
	internal static Mod BoosterMod { get; private set; }
	internal static Harmony HarmonyInstance { get; private set; }

	private void Awake() {
		Log = Logger;

		try {
			Log.LogInfo(
				$"Awake (Guid: {PluginGuid}, Version: {PluginVersionGit}, BuildTime: {PluginBuildTime})"
			);

			SignageConfig.Bind(Config);
			PictureCache.EnsureFoldersExist();
			IconRegistry.Initialize();

			BoosterMod = new Mod(PluginGuid, PluginVersion);
			BoosterMod.AddSaveDataType<SignSaveData>();
			BoosterMod.AddSaveDataType<SignagePictureSaveData>();
			BoosterMod.AddSaveDataType<TapeStripSaveData>();
			BoosterMod.AddSaveDataType<TapeRollSaveData>();
			BoosterMod.AddSaveDataType<SignageCircuitboardSaveData>();
			SignageNetwork.Register(BoosterMod);

			typeof(Prefab).GetEvent("OnPrefabsLoaded")?.AddEventHandler(null, (Action)PrefabRegistry.RegisterAllPrefabs);

			HarmonyInstance = new Harmony(PluginGuid);
			HarmonyInstance.PatchAll();
			CableLabelsCompat.TryInstall(HarmonyInstance);
			ModularConsoleCompat.TryInstall(HarmonyInstance);
		} catch (Exception ex) {
			Log.LogError($"Error during Awake: {ex}");
		}
	}

	private void OnDestroy() {
		Log.LogInfo($"OnDestroy (Version: {PluginVersionGit})");
		typeof(Prefab).GetEvent("OnPrefabsLoaded")?.RemoveEventHandler(null, (Action)PrefabRegistry.RegisterAllPrefabs);
		HarmonyInstance?.UnpatchSelf();
		HarmonyInstance = null;
	}
}
