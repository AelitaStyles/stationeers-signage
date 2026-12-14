// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

namespace Signage.Config;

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
