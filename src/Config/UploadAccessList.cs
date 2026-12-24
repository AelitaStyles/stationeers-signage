// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Xml.Serialization;

namespace Signage.Config;

/// <summary>
/// Discriminator for entries in a custom upload whitelist or blacklist XML file.
/// </summary>
public enum UploadAccessEntryType {
	ClientId = 0,
	Ip = 1,
	Cidr = 2
}

/// <summary>
/// Single persisted entry in a Signage custom upload whitelist or blacklist.
/// </summary>
public sealed class UploadAccessEntry {
	[XmlAttribute]
	public UploadAccessEntryType Type { get; set; }

	[XmlAttribute]
	public string Value { get; set; } = string.Empty;

	[XmlAttribute]
	public string Username { get; set; }

	/// <summary>Controls XML serialisation so blank usernames are omitted.</summary>
	public bool ShouldSerializeUsername() => !string.IsNullOrWhiteSpace(Username);
}

/// <summary>
/// XML root document for a Signage custom upload whitelist or blacklist file.
/// </summary>
[XmlRoot("UploadAccessList")]
public sealed class UploadAccessListDocument {
	[XmlElement("Entry")]
	public List<UploadAccessEntry> Entries { get; set; } = new();
}

/// <summary>
/// Thread-safe, XML-backed access list matching players by ClientID, IPv4/IPv6 address, or CIDR range.
/// </summary>
public sealed class UploadAccessList {
	private static readonly XmlSerializer Serializer = new(typeof(UploadAccessListDocument));

	private readonly object _sync = new();
	private readonly List<UploadAccessEntry> _entries = new();
	private readonly HashSet<ulong> _clientIds = new();
	private readonly HashSet<IPAddress> _ips = new();
	private readonly List<CidrRange> _cidrs = new();

	/// <summary>Parsed IPv4 or IPv6 CIDR subnet entry used for client upload allow/deny matching.</summary>
	private readonly struct CidrRange {
		public readonly byte[] NetworkBytes;
		public readonly int PrefixLength;
		public readonly AddressFamily Family;

		public CidrRange(byte[] networkBytes, int prefixLength, AddressFamily family) {
			NetworkBytes = networkBytes;
			PrefixLength = prefixLength;
			Family = family;
		}
	}

	/// <summary>
	/// Returns a snapshot copy of all entries in this list.
	/// </summary>
	public List<UploadAccessEntry> GetEntriesSnapshot() {
		lock (_sync) {
			List<UploadAccessEntry> copy = new(_entries.Count);
			for (int i = 0; i < _entries.Count; i++) {
				UploadAccessEntry e = _entries[i];
				copy.Add(new UploadAccessEntry {
					Type = e.Type,
					Value = e.Value,
					Username = e.Username
				});
			}
			return copy;
		}
	}

	/// <summary>
	/// Returns true if either <paramref name="clientId"/> or <paramref name="ip"/> matches any entry in this list.
	/// </summary>
	public bool Matches(ulong clientId, IPAddress ip) {
		IPAddress normalizedIp = NormalizeIp(ip);
		byte[] ipBytes = normalizedIp?.GetAddressBytes();

		lock (_sync) {
			if (clientId != 0 && _clientIds.Contains(clientId)) {
				return true;
			}
			if (normalizedIp != null) {
				if (_ips.Contains(normalizedIp)) {
					return true;
				}
				for (int i = 0; i < _cidrs.Count; i++) {
					CidrRange range = _cidrs[i];
					if (range.Family == normalizedIp.AddressFamily
						&& BytesMatchPrefix(range.NetworkBytes, ipBytes, range.PrefixLength)) {
						return true;
					}
				}
			}
			return false;
		}
	}

	/// <summary>
	/// Adds a ClientID entry. Returns true if newly added, false if already present.
	/// </summary>
	public bool AddClientId(ulong clientId, string username = null) {
		if (clientId == 0) return false;
		return AddEntryInternal(UploadAccessEntryType.ClientId, clientId.ToString(CultureInfo.InvariantCulture), username);
	}

	/// <summary>
	/// Adds an IP address entry (IPv4 or IPv6). Returns true if newly added, false if already present.
	/// </summary>
	public bool AddIp(IPAddress ip, string username = null) {
		IPAddress normalized = NormalizeIp(ip);
		if (normalized == null) return false;
		return AddEntryInternal(UploadAccessEntryType.Ip, normalized.ToString(), username);
	}

	/// <summary>
	/// Adds a CIDR range entry (IPv4 or IPv6). Returns true if newly added, false if already present.
	/// </summary>
	public bool AddCidr(string cidrInput, string username = null) {
		if (!TryParseCidr(cidrInput, out _, out _, out string canonical)) {
			return false;
		}
		return AddEntryInternal(UploadAccessEntryType.Cidr, canonical, username);
	}

	/// <summary>
	/// Removes all entries matching a ClientID. Returns the number of removed entries.
	/// </summary>
	public int RemoveClientId(ulong clientId) {
		if (clientId == 0) return 0;
		string canonical = clientId.ToString(CultureInfo.InvariantCulture);
		return RemoveWhere(e => e.Type == UploadAccessEntryType.ClientId && e.Value == canonical);
	}

	/// <summary>
	/// Removes all entries matching a specific IP address. Returns the number of removed entries.
	/// </summary>
	public int RemoveIp(IPAddress ip) {
		IPAddress normalized = NormalizeIp(ip);
		if (normalized == null) return 0;
		string canonical = normalized.ToString();
		return RemoveWhere(e => e.Type == UploadAccessEntryType.Ip && e.Value == canonical);
	}

	/// <summary>
	/// Removes all entries matching a canonical CIDR range. Returns the number of removed entries.
	/// </summary>
	public int RemoveCidr(string cidrInput) {
		if (!TryParseCidr(cidrInput, out _, out _, out string canonical)) {
			return 0;
		}
		return RemoveWhere(e => e.Type == UploadAccessEntryType.Cidr && e.Value == canonical);
	}

	/// <summary>
	/// Removes all entries tagged with the given username (case-insensitive). Returns the number of removed entries.
	/// </summary>
	public int RemoveByUsername(string username) {
		if (string.IsNullOrWhiteSpace(username)) return 0;
		string trimmed = username.Trim();
		return RemoveWhere(e => !string.IsNullOrWhiteSpace(e.Username)
			&& string.Equals(e.Username.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Removes all entries matching any of the given username, ClientID, or IP.
	/// </summary>
	public int RemovePlayer(string username, ulong clientId, IPAddress ip) {
		string trimmedUser = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
		string clientIdStr = clientId != 0 ? clientId.ToString(CultureInfo.InvariantCulture) : null;
		string ipStr = NormalizeIp(ip)?.ToString();

		return RemoveWhere(e => MatchesPlayerEntry(e, trimmedUser, clientIdStr, ipStr));
	}

	private static bool MatchesPlayerEntry(UploadAccessEntry entry, string trimmedUser, string clientIdStr, string ipStr) {
		if (trimmedUser != null && !string.IsNullOrWhiteSpace(entry.Username)
			&& string.Equals(entry.Username.Trim(), trimmedUser, StringComparison.OrdinalIgnoreCase)) {
			return true;
		}
		if (clientIdStr != null && entry.Type == UploadAccessEntryType.ClientId && entry.Value == clientIdStr) {
			return true;
		}
		return ipStr != null && entry.Type == UploadAccessEntryType.Ip && entry.Value == ipStr;
	}

	/// <summary>
	/// Clears all entries in memory.
	/// </summary>
	public void Clear() {
		lock (_sync) {
			_entries.Clear();
			_clientIds.Clear();
			_ips.Clear();
			_cidrs.Clear();
		}
	}

	/// <summary>
	/// Loads entries from <paramref name="filePath"/>. If the file does not exist, clears the list
	/// and optionally creates an empty XML file when <paramref name="createIfMissing"/> is true.
	/// </summary>
	public bool Load(string filePath, bool createIfMissing = false, Action<string> logWarning = null) {
		if (string.IsNullOrWhiteSpace(filePath)) return false;

		if (!File.Exists(filePath)) {
			Clear();
			if (createIfMissing) {
				Save(filePath, logWarning);
			}
			return true;
		}

		try {
			UploadAccessListDocument doc;
			using (FileStream fs = File.OpenRead(filePath)) {
				doc = Serializer.Deserialize(fs) as UploadAccessListDocument;
			}

			lock (_sync) {
				_entries.Clear();
				_clientIds.Clear();
				_ips.Clear();
				_cidrs.Clear();

				if (doc?.Entries != null) {
					for (int i = 0; i < doc.Entries.Count; i++) {
						UploadAccessEntry raw = doc.Entries[i];
						if (raw == null || string.IsNullOrWhiteSpace(raw.Value)) continue;
						TryAddSanitizedLocked(raw.Type, raw.Value, raw.Username, logWarning);
					}
				}
			}
			return true;
		} catch (Exception ex) {
			logWarning?.Invoke($"Failed to load upload access list '{filePath}': {ex.Message}");
			return false;
		}
	}

	/// <summary>
	/// Persists the current list atomically to <paramref name="filePath"/>.
	/// </summary>
	public bool Save(string filePath, Action<string> logWarning = null) {
		if (string.IsNullOrWhiteSpace(filePath)) return false;

		try {
			string dir = Path.GetDirectoryName(filePath);
			if (!string.IsNullOrEmpty(dir)) {
				Directory.CreateDirectory(dir);
			}

			UploadAccessListDocument doc = new() {
				Entries = GetEntriesSnapshot()
			};

			string tmpPath = filePath + ".tmp";
			using (FileStream fs = File.Create(tmpPath)) {
				Serializer.Serialize(fs, doc);
			}

			if (File.Exists(filePath)) {
				File.Delete(filePath);
			}
			File.Move(tmpPath, filePath);
			return true;
		} catch (Exception ex) {
			logWarning?.Invoke($"Failed to save upload access list '{filePath}': {ex.Message}");
			return false;
		}
	}

	/// <summary>
	/// Parses a raw target string as a CIDR range, IP address, or ClientID (unsigned 64-bit integer).
	/// Returns false if the string does not match any of those literal formats (e.g. it is a username).
	/// </summary>
	public static bool TryParseLiteralTarget(
		string input,
		out UploadAccessEntryType type,
		out string canonicalValue,
		out ulong clientId,
		out IPAddress ip
	) {
		type = default;
		canonicalValue = null;
		clientId = 0;
		ip = null;

		if (string.IsNullOrWhiteSpace(input)) return false;
		string trimmed = input.Trim();

		if (trimmed.IndexOf('/') >= 0) {
			if (TryParseCidr(trimmed, out _, out _, out string canonicalCidr)) {
				type = UploadAccessEntryType.Cidr;
				canonicalValue = canonicalCidr;
				return true;
			}
			return false;
		}

		// Require a dot or colon so bare integers (like ClientIDs) are never parsed as IPv4 integer shorthands.
		if ((trimmed.IndexOf('.') >= 0 || trimmed.IndexOf(':') >= 0)
			&& TryParseStrictIp(trimmed, out IPAddress parsedIp)) {
			type = UploadAccessEntryType.Ip;
			ip = parsedIp;
			canonicalValue = parsedIp.ToString();
			return true;
		}

		if (ulong.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedId) && parsedId != 0) {
			type = UploadAccessEntryType.ClientId;
			clientId = parsedId;
			canonicalValue = parsedId.ToString(CultureInfo.InvariantCulture);
			return true;
		}

		return false;
	}

	/// <summary>
	/// Parses an IPv4 or IPv6 address strictly (rejecting bare integer shorthands) and normalises IPv4-mapped IPv6.
	/// </summary>
	public static bool TryParseStrictIp(string input, out IPAddress address) {
		address = null;
		if (string.IsNullOrWhiteSpace(input)) return false;
		string trimmed = input.Trim();
		if (trimmed.IndexOf('.') < 0 && trimmed.IndexOf(':') < 0) return false;
		if (!IPAddress.TryParse(trimmed, out IPAddress parsed)) return false;
		if (parsed.AddressFamily != AddressFamily.InterNetwork && parsed.AddressFamily != AddressFamily.InterNetworkV6) {
			return false;
		}
		address = NormalizeIp(parsed);
		return address != null;
	}

	/// <summary>
	/// Parses an IPv4 or IPv6 CIDR range (e.g. 192.168.1.0/24 or 2001:db8::/32) and masks host bits to canonical form.
	/// </summary>
	public static bool TryParseCidr(string input, out IPAddress network, out int prefixLength, out string canonical) {
		network = null;
		prefixLength = 0;
		canonical = null;

		if (string.IsNullOrWhiteSpace(input)) return false;
		string trimmed = input.Trim();
		int slash = trimmed.IndexOf('/');
		if (slash <= 0 || slash >= trimmed.Length - 1 || trimmed.IndexOf('/', slash + 1) >= 0) {
			return false;
		}

		string ipPart = trimmed.Substring(0, slash).Trim();
		string prefixPart = trimmed.Substring(slash + 1).Trim();

		if (!TryParseStrictIp(ipPart, out IPAddress parsedIp)) {
			return false;
		}

		int maxBits = parsedIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
		if (!int.TryParse(prefixPart, NumberStyles.None, CultureInfo.InvariantCulture, out int prefix)
			|| prefix < 0 || prefix > maxBits) {
			return false;
		}

		// If the input was IPv4-mapped IPv6 with a >32 prefix (e.g. ::ffff:10.0.0.0/104), reject since NormalizeIp converted it to IPv4.
		byte[] bytes = parsedIp.GetAddressBytes();
		MaskHostBits(bytes, prefix);
		network = new IPAddress(bytes);
		prefixLength = prefix;
		canonical = $"{network}/{prefix}";
		return true;
	}

	/// <summary>
	/// Normalises an IP address by unwrapping IPv4-mapped IPv6 addresses (::ffff:a.b.c.d -> a.b.c.d).
	/// </summary>
	public static IPAddress NormalizeIp(IPAddress ip) {
		if (ip == null) return null;
		if (ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.IsIPv4MappedToIPv6) {
			return ip.MapToIPv4();
		}
		return ip;
	}

	/// <summary>
	/// Parses a legacy AllowCustomUploads boolean config value into the corresponding CustomUploadMode.
	/// </summary>
	public static bool TryMigrateLegacyAllowCustomUploads(string rawValue, out CustomUploadMode mode) {
		mode = CustomUploadMode.Blacklist;
		if (string.IsNullOrWhiteSpace(rawValue)) return false;
		if (!bool.TryParse(rawValue.Trim(), out bool allow)) return false;
		mode = allow ? CustomUploadMode.Blacklist : CustomUploadMode.Disabled;
		return true;
	}

	private bool AddEntryInternal(UploadAccessEntryType type, string canonicalValue, string username) {
		string cleanUser = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
		lock (_sync) {
			return TryAddSanitizedLocked(type, canonicalValue, cleanUser, null);
		}
	}

	private bool TryAddSanitizedLocked(UploadAccessEntryType type, string rawValue, string username, Action<string> logWarning) {
		string cleanUser = string.IsNullOrWhiteSpace(username) ? null : username.Trim();

		return type switch {
			UploadAccessEntryType.ClientId => TryAddClientIdLocked(rawValue, cleanUser, logWarning),
			UploadAccessEntryType.Ip => TryAddIpLocked(rawValue, cleanUser, logWarning),
			UploadAccessEntryType.Cidr => TryAddCidrLocked(rawValue, cleanUser, logWarning),
			_ => false
		};
	}

	private bool TryAddClientIdLocked(string rawValue, string cleanUser, Action<string> logWarning) {
		if (!ulong.TryParse(rawValue.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) || id == 0) {
			logWarning?.Invoke($"Ignored invalid ClientId entry '{rawValue}'.");
			return false;
		}
		string canonical = id.ToString(CultureInfo.InvariantCulture);
		if (TryUpdateExistingLocked(UploadAccessEntryType.ClientId, canonical, cleanUser)) return false;
		_entries.Add(new UploadAccessEntry { Type = UploadAccessEntryType.ClientId, Value = canonical, Username = cleanUser });
		_clientIds.Add(id);
		return true;
	}

	private bool TryAddIpLocked(string rawValue, string cleanUser, Action<string> logWarning) {
		if (!TryParseStrictIp(rawValue, out IPAddress ip)) {
			logWarning?.Invoke($"Ignored invalid IP entry '{rawValue}'.");
			return false;
		}
		string canonical = ip.ToString();
		if (TryUpdateExistingLocked(UploadAccessEntryType.Ip, canonical, cleanUser)) return false;
		_entries.Add(new UploadAccessEntry { Type = UploadAccessEntryType.Ip, Value = canonical, Username = cleanUser });
		_ips.Add(ip);
		return true;
	}

	private bool TryAddCidrLocked(string rawValue, string cleanUser, Action<string> logWarning) {
		if (!TryParseCidr(rawValue, out IPAddress net, out int prefix, out string canonical)) {
			logWarning?.Invoke($"Ignored invalid CIDR entry '{rawValue}'.");
			return false;
		}
		if (TryUpdateExistingLocked(UploadAccessEntryType.Cidr, canonical, cleanUser)) return false;
		_entries.Add(new UploadAccessEntry { Type = UploadAccessEntryType.Cidr, Value = canonical, Username = cleanUser });
		_cidrs.Add(new CidrRange(net.GetAddressBytes(), prefix, net.AddressFamily));
		return true;
	}

	private bool TryUpdateExistingLocked(UploadAccessEntryType type, string canonical, string cleanUser) {
		for (int i = 0; i < _entries.Count; i++) {
			UploadAccessEntry existing = _entries[i];
			if (existing.Type == type && existing.Value == canonical) {
				if (!string.IsNullOrWhiteSpace(cleanUser)) {
					existing.Username = cleanUser;
				}
				return true;
			}
		}
		return false;
	}

	private int RemoveWhere(Predicate<UploadAccessEntry> match) {
		lock (_sync) {
			int removed = _entries.RemoveAll(match);
			if (removed > 0) {
				RebuildIndexesLocked();
			}
			return removed;
		}
	}

	private void RebuildIndexesLocked() {
		_clientIds.Clear();
		_ips.Clear();
		_cidrs.Clear();

		for (int i = 0; i < _entries.Count; i++) {
			UploadAccessEntry e = _entries[i];
			switch (e.Type) {
				case UploadAccessEntryType.ClientId:
					if (ulong.TryParse(e.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && id != 0) {
						_clientIds.Add(id);
					}
					break;
				case UploadAccessEntryType.Ip:
					if (TryParseStrictIp(e.Value, out IPAddress ip)) {
						_ips.Add(ip);
					}
					break;
				case UploadAccessEntryType.Cidr:
					if (TryParseCidr(e.Value, out IPAddress net, out int prefix, out _)) {
						_cidrs.Add(new CidrRange(net.GetAddressBytes(), prefix, net.AddressFamily));
					}
					break;
			}
		}
	}

	private static void MaskHostBits(byte[] bytes, int prefixLength) {
		int fullBytes = prefixLength / 8;
		int remainingBits = prefixLength % 8;

		if (fullBytes < bytes.Length) {
			if (remainingBits > 0) {
				byte mask = (byte)(0xFF << (8 - remainingBits));
				bytes[fullBytes] &= mask;
				fullBytes++;
			}
			for (int i = fullBytes; i < bytes.Length; i++) {
				bytes[i] = 0;
			}
		}
	}

	private static bool BytesMatchPrefix(byte[] networkBytes, byte[] candidateBytes, int prefixLength) {
		if (networkBytes.Length != candidateBytes.Length) return false;
		int fullBytes = prefixLength / 8;
		int remainingBits = prefixLength % 8;

		for (int i = 0; i < fullBytes; i++) {
			if (networkBytes[i] != candidateBytes[i]) return false;
		}

		if (remainingBits > 0) {
			byte mask = (byte)(0xFF << (8 - remainingBits));
			if ((networkBytes[fullBytes] & mask) != (candidateBytes[fullBytes] & mask)) {
				return false;
			}
		}

		return true;
	}
}
