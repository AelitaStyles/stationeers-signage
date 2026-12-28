// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Reflection;
using Assets.Scripts;
using HarmonyLib;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency soft-compatibility detection for the optional Mon-O-Rail mod (TrainMod).
/// Uses <see cref="AssemblyProbe"/> so mod load order cannot permanently latch a negative result
/// without rescanning loaded assemblies on every check.
/// </summary>
public static class MonorailCompat {
	private static readonly AssemblyProbe Probe = new();
	private static bool _confirmedInstalled;

	/// <summary>
	/// Returns true once Mon-O-Rail's assembly or AssetBundle is detected in the current session.
	/// </summary>
	public static bool IsInstalled {
		get {
			if (_confirmedInstalled) {
				return true;
			}
			if (Probe.ShouldProbe() && DetectMonorail()) {
				_confirmedInstalled = true;
				return true;
			}
			return false;
		}
	}

	/// <summary>
	/// Returns the loaded <c>monorail.assets</c> AssetBundle if present, or null.
	/// </summary>
	public static AssetBundle FindBundle() =>
		AssetBundle.GetAllLoadedAssetBundles()
			.FirstOrDefault(bundle => bundle != null && string.Equals(bundle.name, "monorail.assets", StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Unsubscribes from assembly load notifications and clears cached state on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		Probe.Dispose();
		_confirmedInstalled = false;
	}

	private static bool DetectMonorail() {
		if (FindBundle() != null) {
			return true;
		}
		foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies()) {
			string name = asm.GetName().Name;
			if (string.Equals(name, "TrainMod", StringComparison.OrdinalIgnoreCase)) {
				return true;
			}
		}
		return false;
	}
}

/// <summary>
/// Soft-patches Mon-O-Rail's <c>TrainDock.SetScreenText</c> so interior and exterior train
/// destination LCDs alternate between the line prefix and station name when stops use the
/// <c>"Prefix - Station"</c> naming convention.
/// </summary>
internal static class MonorailTrainSignCompat {
	private const string NextStationScreenName = "NextStationName";
	private const float AlternationPeriodSeconds = 3f;

	private static readonly AssemblyProbe Probe = new();
	private static bool _installed;

	/// <summary>Patches <c>TrainDock.SetScreenText</c> once Mon-O-Rail's assembly is loaded.</summary>
	internal static void TryInstall(Harmony harmony) {
		if (_installed || harmony == null || !Probe.ShouldProbe()) return;
		if (!SoftModCompat.TryFindType("TrainMod.TrainDock", out Type trainDockType)) return;

		MethodInfo target = AccessTools.DeclaredMethod(trainDockType, "SetScreenText", new[] { typeof(string), typeof(string) });
		if (target == null) return;

		_installed = SoftModCompat.TryPatch(
			harmony,
			typeof(MonorailTrainSignCompat),
			target,
			prefix: nameof(SetScreenTextPrefix),
			logWarning: msg => SignagePlugin.Log?.LogWarning(msg)
		);
		if (_installed) {
			SignagePlugin.Log?.LogInfo("Mon-O-Rail detected: enabled alternating line/station train destination LCDs.");
		}
	}

	/// <summary>Resets patch tracking on plugin teardown.</summary>
	internal static void Shutdown() {
		_installed = false;
		Probe.Reset();
	}

	private static void SetScreenTextPrefix(string goName, ref string value) {
		if (GameManager.IsBatchMode
			|| !string.Equals(goName, NextStationScreenName, StringComparison.Ordinal)
			|| string.IsNullOrEmpty(value)) {
			return;
		}
		value = MonorailLineNaming.FormatAlternatingTrainSign(value, Time.unscaledTime, AlternationPeriodSeconds);
	}
}
