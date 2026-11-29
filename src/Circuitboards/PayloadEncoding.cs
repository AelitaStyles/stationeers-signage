// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Text;

namespace Signage.Circuitboards;

/// <summary>
/// Compact UTF-8 Base64 encoding helpers for circuitboard save and network payloads.
/// </summary>
internal static class PayloadEncoding {
	/// <summary>
	/// Encodes a string as UTF-8 Base64 so delimiter characters never break pipe-separated payloads.
	/// </summary>
	public static string Encode(string value) =>
		Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));

	/// <summary>
	/// Decodes a UTF-8 Base64 token, returning <paramref name="defaultValue"/> if the input is malformed.
	/// </summary>
	public static string Decode(string encoded, string defaultValue = "") {
		if (string.IsNullOrEmpty(encoded)) {
			return defaultValue;
		}
		try {
			return Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
		} catch {
			return defaultValue;
		}
	}
}
