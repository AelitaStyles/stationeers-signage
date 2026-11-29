// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Reflection;
using HarmonyLib;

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
		if (target == null) return;
		HarmonyMethod pre = prefix != null ? new HarmonyMethod(patchHolder, prefix) : null;
		HarmonyMethod post = postfix != null ? new HarmonyMethod(patchHolder, postfix) : null;
		harmony.Patch(target, prefix: pre, postfix: post);
	}
}
