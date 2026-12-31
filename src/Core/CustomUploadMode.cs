// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

namespace Signage.Core;

/// <summary>
/// Server policy controlling who may upload and assign custom images.
/// </summary>
public enum CustomUploadMode {
	/// <summary>Custom image uploads and assignments are disabled for everyone, including the host.</summary>
	Disabled = 0,

	/// <summary>Only clients matching the whitelist (and the local host) may upload and assign custom images.</summary>
	Whitelist = 1,

	/// <summary>Everyone except clients matching the blacklist may upload and assign custom images.</summary>
	Blacklist = 2
}

/// <summary>
/// Helpers for migrating Signage's legacy boolean <c>AllowCustomUploads</c> config entry.
/// </summary>
public static class CustomUploadModeMigration {
	/// <summary>Parses a legacy <c>AllowCustomUploads</c> boolean config value into <see cref="CustomUploadMode"/>.</summary>
	public static bool TryMigrateLegacyAllowCustomUploads(string rawValue, out CustomUploadMode mode) {
		mode = CustomUploadMode.Blacklist;
		if (string.IsNullOrWhiteSpace(rawValue)) {
			return false;
		}
		if (!bool.TryParse(rawValue.Trim(), out bool allow)) {
			return false;
		}
		mode = allow ? CustomUploadMode.Blacklist : CustomUploadMode.Disabled;
		return true;
	}
}
