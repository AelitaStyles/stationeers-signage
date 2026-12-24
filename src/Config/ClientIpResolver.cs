// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Net;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Brutal.RakNetApi;

namespace Signage.Config;

/// <summary>
/// Resolves the remote IP address of a connected multiplayer <see cref="Client"/> via RakNet
/// or its fallback address string.
/// </summary>
internal static class ClientIpResolver {
	/// <summary>
	/// Attempts to resolve the remote IP address of <paramref name="client"/>.
	/// Steam P2P peers do not expose a raw IP and return <c>false</c>.
	/// </summary>
	internal static bool TryGetClientIp(Client client, out IPAddress ip) {
		ip = null;
		if (client == null || client.IsHost) {
			return false;
		}

		if (TryGetRakNetIp(client, out ip)) {
			return true;
		}

		return TryParseUsableIp(client.address, out ip);
	}

	private static bool TryGetRakNetIp(Client client, out IPAddress ip) {
		ip = null;
		if (client.connectionMethod != ConnectionMethod.RocketNet
			|| NetworkManager.Instance == null
			|| NetworkManager.Instance.rakNet.IsNull()) {
			return false;
		}

		try {
			RakNetGUID guid = new() { G = (ulong)client.connectionId };
			SystemAddress addr = NetworkManager.Instance.rakNet.GetSystemAddressFromGuid(guid);
			if (addr.SystemIndex == ushort.MaxValue) {
				return false;
			}
			return TryParseUsableIp(addr.ToString(includePort: false), out ip);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogDebug($"Could not resolve RakNet IP for client {client.ClientId}: {ex.Message}");
			return false;
		}
	}

	private static bool TryParseUsableIp(string raw, out IPAddress ip) {
		ip = null;
		if (string.IsNullOrWhiteSpace(raw)) {
			return false;
		}

		string cleaned = StripOptionalPort(raw.Trim());
		if (!UploadAccessList.TryParseStrictIp(cleaned, out IPAddress parsed)
			|| IPAddress.Any.Equals(parsed)
			|| IPAddress.IPv6Any.Equals(parsed)
			|| IPAddress.None.Equals(parsed)) {
			return false;
		}

		ip = parsed;
		return true;
	}

	private static string StripOptionalPort(string raw) {
		if (raw.StartsWith("[", StringComparison.Ordinal)) {
			int closeBracket = raw.IndexOf(']');
			if (closeBracket > 1) {
				return raw.Substring(1, closeBracket - 1);
			}
			return raw;
		}

		int colon = raw.LastIndexOf(':');
		if (colon > 0 && raw.IndexOf(':') == colon) {
			return raw.Substring(0, colon);
		}
		return raw;
	}
}
