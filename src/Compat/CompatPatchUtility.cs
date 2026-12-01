// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Reflection;
using HarmonyLib;
using Stationeers.ModKit;

namespace Signage.Compat;

/// <summary>
/// Shared helper for installing optional runtime Harmony patches on third-party mod types.
/// </summary>
internal static class CompatPatchUtility {
	/// <summary>
	/// Patches <paramref name="target"/> if it was found via reflection, using prefix/postfix methods on <paramref name="patchHolder"/>.
	/// </summary>
	public static void PatchIfFound(
		Harmony harmony,
		Type patchHolder,
		MethodInfo target,
		string prefix = null,
		string postfix = null
	) {
		SoftModCompat.TryPatch(
			harmony,
			patchHolder,
			target,
			prefix: prefix,
			postfix: postfix,
			logWarning: msg => SignagePlugin.Log?.LogWarning(msg)
		);
	}
}
