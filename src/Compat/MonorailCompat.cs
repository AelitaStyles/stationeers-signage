using System;
using System.Reflection;
using UnityEngine;

namespace Signage.Compat;

/// <summary>
/// Zero-dependency soft-compatibility detection for the optional Mon-O-Rail mod (TrainMod).
/// Never permanently caches a negative result so mod load order cannot break detection.
/// </summary>
public static class MonorailCompat {
	private static bool _confirmedInstalled;

	public static bool IsInstalled {
		get {
			if (_confirmedInstalled) {
				return true;
			}
			if (DetectMonorail()) {
				_confirmedInstalled = true;
				return true;
			}
			return false;
		}
	}

	public static AssetBundle FindBundle() {
		foreach (AssetBundle bundle in AssetBundle.GetAllLoadedAssetBundles()) {
			if (bundle != null && string.Equals(bundle.name, "monorail.assets", StringComparison.OrdinalIgnoreCase)) {
				return bundle;
			}
		}
		return null;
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
