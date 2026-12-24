// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics.CodeAnalysis;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using LaunchPadBooster;
using Signage.Circuitboards;
using Signage.Config;
using Signage.Icons;
using Signage.Networking;
using Signage.Pictures;
using Signage.Signs;
using Signage.Tape;
using Stationeers.ModKit;
using StationeersMods.Interface;

namespace Signage;

/// <summary>
/// BepInEx / StationeersLaunchPad entry point for the Signage mod.
/// </summary>
[StationeersMod(PluginGuid, PluginName, PluginVersion)]
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class SignagePlugin : BaseUnityPlugin {
	/// <summary>BepInEx / LaunchPad plugin GUID.</summary>
	public const string PluginGuid = ThisAssembly.ModInfo.AssemblyGuid;
	/// <summary>Display name of the Signage mod.</summary>
	public const string PluginName = ThisAssembly.ModInfo.AssemblyName;
	/// <summary>Semantic version string.</summary>
	public const string PluginVersion = ThisAssembly.ModInfo.Version;
	/// <summary>Git-annotated version string.</summary>
	public const string PluginVersionGit = ThisAssembly.ModInfo.VersionGit;
	/// <summary>Localised build timestamp string.</summary>
	public static readonly string PluginBuildTime = ThingLifetime.FormatLocalBuildTime(ThisAssembly.ModInfo.BuiltTime);

	internal static ManualLogSource Log { get; private set; }
	internal static Mod BoosterMod { get; private set; }
	internal static Harmony HarmonyInstance { get; private set; }
	internal static ModLifecycle Lifecycle { get; } = new();

	private void Awake() {
		Log = Logger;
		SignageLifecycle.RegisterCallbacks(Lifecycle);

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
			SignageLifecycle.InstallCompatHooks(HarmonyInstance);
		} catch (Exception ex) {
			Log.LogError($"Error during Awake: {ex}");
		}
	}

	[SuppressMessage("SonarAnalyzer.CSharp", "S2325", Justification = "Unity MonoBehaviour lifecycle callback cannot be static.")]
	private void OnDestroy() {
		Log.LogInfo($"OnDestroy (Version: {PluginVersionGit})");
		Lifecycle.RunShutdown(ex => Log?.LogError($"Error during OnDestroy: {ex}"));
		Lifecycle.Clear();
		HarmonyInstance?.UnpatchSelf();
		HarmonyInstance = null;
	}
}
