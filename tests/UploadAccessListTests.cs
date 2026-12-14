// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Net;
using Signage.Config;
using Xunit;

namespace Signage.Tests;

public sealed class UploadAccessListTests {
	[Fact]
	public void LegacyAllowCustomUploads_MigratesToExpectedModes() {
		Assert.True(UploadAccessList.TryMigrateLegacyAllowCustomUploads("false", out CustomUploadMode disabled));
		Assert.Equal(CustomUploadMode.Disabled, disabled);

		Assert.True(UploadAccessList.TryMigrateLegacyAllowCustomUploads("true", out CustomUploadMode blacklist));
		Assert.Equal(CustomUploadMode.Blacklist, blacklist);

		Assert.True(UploadAccessList.TryMigrateLegacyAllowCustomUploads(" FALSE ", out CustomUploadMode trimmed));
		Assert.Equal(CustomUploadMode.Disabled, trimmed);

		Assert.False(UploadAccessList.TryMigrateLegacyAllowCustomUploads("invalid", out _));
		Assert.False(UploadAccessList.TryMigrateLegacyAllowCustomUploads("", out _));
	}

	[Fact]
	public void Matches_ClientIdOrIp_MatchesEither() {
		UploadAccessList list = new();
		Assert.True(list.AddClientId(76561198000000001UL, "Alice"));
		Assert.True(list.AddIp(IPAddress.Parse("203.0.113.42"), "Alice"));

		// Exact match on both
		Assert.True(list.Matches(76561198000000001UL, IPAddress.Parse("203.0.113.42")));
		// Rotating IP: ClientID still matches
		Assert.True(list.Matches(76561198000000001UL, IPAddress.Parse("198.51.100.9")));
		// Steam P2P (no IP): ClientID still matches
		Assert.True(list.Matches(76561198000000001UL, null));
		// Spoofed ClientID: IP still matches
		Assert.True(list.Matches(76561198999999999UL, IPAddress.Parse("203.0.113.42")));
		// IPv4-mapped IPv6 normalises to IPv4
		Assert.True(list.Matches(0UL, IPAddress.Parse("::ffff:203.0.113.42")));
		// Unrelated player does not match
		Assert.False(list.Matches(76561198000000002UL, IPAddress.Parse("198.51.100.9")));
	}

	[Fact]
	public void Matches_Ipv4Cidr_HandlesNonByteAlignedPrefixesAndBoundaries() {
		UploadAccessList list = new();
		// 192.168.10.129/26 -> canonical 192.168.10.128/26 (192.168.10.128 .. 192.168.10.191)
		Assert.True(list.AddCidr("192.168.10.129/26"));
		Assert.Equal("192.168.10.128/26", list.GetEntriesSnapshot()[0].Value);

		Assert.False(list.Matches(0UL, IPAddress.Parse("192.168.10.127")));
		Assert.True(list.Matches(0UL, IPAddress.Parse("192.168.10.128")));
		Assert.True(list.Matches(0UL, IPAddress.Parse("192.168.10.191")));
		Assert.True(list.Matches(0UL, IPAddress.Parse("::ffff:192.168.10.150")));
		Assert.False(list.Matches(0UL, IPAddress.Parse("192.168.10.192")));
	}

	[Fact]
	public void Matches_Ipv6IpAndCidr() {
		UploadAccessList list = new();
		Assert.True(list.AddCidr("2001:db8:abcd:12::1/64"));
		Assert.Equal("2001:db8:abcd:12::/64", list.GetEntriesSnapshot()[0].Value);

		Assert.True(list.Matches(0UL, IPAddress.Parse("2001:db8:abcd:12::cafe")));
		Assert.False(list.Matches(0UL, IPAddress.Parse("2001:db8:abcd:13::1")));
		Assert.False(list.Matches(0UL, IPAddress.Parse("192.168.1.1")));
	}

	[Fact]
	public void TryParseLiteralTarget_DistinguishesClientIdIpCidrAndUsername() {
		Assert.True(UploadAccessList.TryParseLiteralTarget("76561198012345678", out var t1, out var v1, out var id1, out _));
		Assert.Equal(UploadAccessEntryType.ClientId, t1);
		Assert.Equal("76561198012345678", v1);
		Assert.Equal(76561198012345678UL, id1);

		Assert.True(UploadAccessList.TryParseLiteralTarget("10.20.30.40", out var t2, out var v2, out _, out var ip2));
		Assert.Equal(UploadAccessEntryType.Ip, t2);
		Assert.Equal("10.20.30.40", v2);
		Assert.Equal(IPAddress.Parse("10.20.30.40"), ip2);

		Assert.True(UploadAccessList.TryParseLiteralTarget("10.20.30.40/24", out var t3, out var v3, out _, out _));
		Assert.Equal(UploadAccessEntryType.Cidr, t3);
		Assert.Equal("10.20.30.0/24", v3);

		Assert.False(UploadAccessList.TryParseLiteralTarget("Alice", out _, out _, out _, out _));
		Assert.False(UploadAccessList.TryParseLiteralTarget("10.0.0.0/33", out _, out _, out _, out _));
		Assert.False(UploadAccessList.TryParseLiteralTarget("0", out _, out _, out _, out _));
	}

	[Fact]
	public void RemoveByUsername_RemovesBothClientIdAndIpOffline() {
		UploadAccessList list = new();
		list.AddClientId(76561198000000010UL, "Alice");
		list.AddIp(IPAddress.Parse("203.0.113.10"), "Alice");
		list.AddClientId(76561198000000020UL, "Bob");

		int removed = list.RemoveByUsername("alice");
		Assert.Equal(2, removed);
		Assert.False(list.Matches(76561198000000010UL, IPAddress.Parse("203.0.113.10")));
		Assert.True(list.Matches(76561198000000020UL, null));
	}

	[Fact]
	public void SaveAndLoad_RoundTripsEntriesAndUsernameMetadata() {
		string tempDir = Path.Combine(Path.GetTempPath(), "signage-tests-" + Guid.NewGuid().ToString("N"));
		string filePath = Path.Combine(tempDir, "blacklist.xml");
		try {
			UploadAccessList original = new();
			original.AddClientId(76561198000000099UL, "Charlie");
			original.AddIp(IPAddress.Parse("198.51.100.77"), "Charlie");
			original.AddCidr("10.10.0.0/16");

			Assert.True(original.Save(filePath));
			Assert.True(File.Exists(filePath));

			UploadAccessList reloaded = new();
			Assert.True(reloaded.Load(filePath));

			var entries = reloaded.GetEntriesSnapshot();
			Assert.Equal(3, entries.Count);
			Assert.True(reloaded.Matches(76561198000000099UL, null));
			Assert.True(reloaded.Matches(0UL, IPAddress.Parse("198.51.100.77")));
			Assert.True(reloaded.Matches(0UL, IPAddress.Parse("10.10.42.5")));
			Assert.Equal("Charlie", entries[0].Username);
			Assert.Null(entries[2].Username);
		} finally {
			if (Directory.Exists(tempDir)) {
				Directory.Delete(tempDir, recursive: true);
			}
		}
	}
}
