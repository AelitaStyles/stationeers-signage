// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

namespace Signage.Signs;

/// <summary>
/// Maps retired Signage sign and decal prefab names from older saves onto their unified
/// 1x1, 1x2, and 1x3 replacements during XML save loading.
/// </summary>
public static class SignLegacyMigration {
	/// <summary>
	/// Returns the upgraded prefab name for <paramref name="prefabName"/>, or the original name
	/// when no migration applies.
	/// </summary>
	public static string ResolveUpgradedPrefabName(string prefabName, int decalAspect = -1) => prefabName switch {
		"StructureSign1x1Icon" => "StructureSign1x1",
		"StructureSign2x1IconArrow" => "StructureSign2x1",
		"StructureSign1x1IconFlag" => "StructureSign1x1Flag",
		"StructureSign2x1IconArrowFlag" => "StructureSign2x1Flag",
		"StructureSign1x1IconBacklit" => "StructureSign1x1Backlit",
		"StructureSign2x1IconArrowBacklit" => "StructureSign2x1Backlit",
		"StructureSign1x1IconFlagBacklit" => "StructureSign1x1FlagBacklit",
		"StructureSign2x1IconArrowFlagBacklit" => "StructureSign2x1FlagBacklit",
		"StructureIconDecal" => "StructureDecal1x1",
		"StructureTextDecal" or "StructureIconArrowDecal" => ResolveDecalPrefabForAspect(decalAspect),
		_ => prefabName
	};

	private static string ResolveDecalPrefabForAspect(int decalAspect) => decalAspect switch {
		(int)SignDecalAspect.Ratio1x1 => "StructureDecal1x1",
		(int)SignDecalAspect.Ratio1x3 => "StructureDecal1x3",
		_ => "StructureDecal1x2"
	};
}
