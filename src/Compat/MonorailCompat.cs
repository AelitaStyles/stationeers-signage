// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Reflection;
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
