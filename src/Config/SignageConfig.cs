// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Networking;
using BepInEx;
using BepInEx.Configuration;
using Brutal.RakNetApi;
using HarmonyLib;
using Signage.Pictures;
using UnityEngine;

namespace Signage.Config;

/// <summary>
/// BepInEx configuration entries and XML-backed access lists for custom picture uploads,
/// caching, and local artwork folders.
/// </summary>
public static class SignageConfig {
	public const int MinUploadBytes = 32 * 1024;
	public const int MinTextureDimension = 128;

	private const string PicturesSection = "Pictures";
	private const string LegacyAllowKey = "AllowCustomUploads";
	private const string CustomUploadModeKey = "CustomUploadMode";

	public static ConfigEntry<CustomUploadMode> CustomUploadMode { get; private set; }
	public static ConfigEntry<int> MaxUploadBytes { get; private set; }
	public static ConfigEntry<int> MaxTextureDimension { get; private set; }
	public static ConfigEntry<int> MaxPictureCacheMb { get; private set; }
	public static ConfigEntry<int> MaxUploadsPerMinute { get; private set; }
	public static ConfigEntry<string> CustomPicturesFolder { get; private set; }

	public static UploadAccessList Whitelist { get; } = new();
	public static UploadAccessList Blacklist { get; } = new();

	public static string WhitelistFilePath { get; private set; } = string.Empty;
	public static string BlacklistFilePath { get; private set; } = string.Empty;

	private static ConfigFile _configFile;
	private static bool? _serverAllowCustomUploads;
	private static int? _serverMaxUploadBytes;
	private static int? _serverMaxTextureDimension;

	public static bool EffectiveAllowCustomUploads =>
		IsRemoteClient && _serverAllowCustomUploads.HasValue
			? _serverAllowCustomUploads.Value
			: CustomUploadMode.Value != Config.CustomUploadMode.Disabled;

	public static int EffectiveMaxUploadBytes =>
		IsRemoteClient && _serverMaxUploadBytes.HasValue
			? _serverMaxUploadBytes.Value
			: MaxUploadBytes.Value;

	public static int EffectiveMaxTextureDimension =>
		IsRemoteClient && _serverMaxTextureDimension.HasValue
			? _serverMaxTextureDimension.Value
			: MaxTextureDimension.Value;

	private static bool IsRemoteClient => NetworkManager.IsClient && !NetworkManager.IsServer;

	/// <summary>
	/// Evaluates whether a connected client (by connection/host ID) is allowed to upload and assign custom images.
	/// Local host / single-player is allowed in Whitelist and Blacklist modes, and blocked in Disabled mode.
	/// </summary>
	public static bool IsConnectionAllowedToUpload(long connectionId) {
		CustomUploadMode mode = CustomUploadMode.Value;
		if (mode == Config.CustomUploadMode.Disabled) {
			return false;
		}

		if (connectionId <= 0) {
			return true;
		}

		Client client = Client.Find(connectionId);
		if (client == null) {
			return false;
		}

		return IsClientAllowedToUpload(client);
	}

	/// <summary>
	/// Evaluates whether the specified <see cref="Client"/> is allowed to upload and assign custom images.
	/// </summary>
	public static bool IsClientAllowedToUpload(Client client) {
		CustomUploadMode mode = CustomUploadMode.Value;
		if (mode == Config.CustomUploadMode.Disabled) {
			return false;
		}

		if (client == null) {
			return false;
		}

		if (client.IsHost) {
			return true;
		}

		TryGetClientIp(client, out IPAddress ip);
		return mode switch {
			Config.CustomUploadMode.Whitelist => Whitelist.Matches(client.ClientId, ip),
			Config.CustomUploadMode.Blacklist => !Blacklist.Matches(client.ClientId, ip),
			_ => false
		};
	}

	/// <summary>
	/// Attempts to resolve the remote IP address of a connected <see cref="Client"/> via RakNet
	/// (falling back to <see cref="Client.address"/> if populated). Steam P2P peers do not expose a raw IP.
	/// </summary>
	public static bool TryGetClientIp(Client client, out IPAddress ip) {
		ip = null;
		if (client == null || client.IsHost) {
			return false;
		}

		if (client.connectionMethod == ConnectionMethod.RocketNet
			&& NetworkManager.Instance != null
			&& !NetworkManager.Instance.rakNet.IsNull()) {
			try {
				RakNetGUID guid = new() { G = (ulong)client.connectionId };
				SystemAddress addr = NetworkManager.Instance.rakNet.GetSystemAddressFromGuid(guid);
				if (addr.SystemIndex != ushort.MaxValue) {
					string raw = addr.ToString(includePort: false);
					if (UploadAccessList.TryParseStrictIp(raw, out IPAddress parsed)
						&& !IPAddress.Any.Equals(parsed)
						&& !IPAddress.IPv6Any.Equals(parsed)
						&& !IPAddress.None.Equals(parsed)) {
						ip = parsed;
						return true;
					}
				}
			} catch (Exception ex) {
				SignagePlugin.Log?.LogDebug($"Could not resolve RakNet IP for client {client.ClientId}: {ex.Message}");
			}
		}

		if (!string.IsNullOrWhiteSpace(client.address)
			&& UploadAccessList.TryParseStrictIp(client.address, out IPAddress fallback)
			&& !IPAddress.Any.Equals(fallback)
			&& !IPAddress.IPv6Any.Equals(fallback)
			&& !IPAddress.None.Equals(fallback)) {
			ip = fallback;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Applies server-replicated custom picture upload limits received on join or via live policy update.
	/// </summary>
	internal static void ApplyServerPicturePolicy(bool allowCustomUploads, int maxUploadBytes, int maxTextureDimension) {
		_serverAllowCustomUploads = allowCustomUploads;
		_serverMaxUploadBytes = Mathf.Clamp(maxUploadBytes, MinUploadBytes, PictureSanitizer.MaxProtocolUploadBytes);
		_serverMaxTextureDimension = Mathf.Clamp(maxTextureDimension, MinTextureDimension, PictureSanitizer.MaxProtocolTextureDimension);
	}

	/// <summary>
	/// Clears server-replicated custom picture policy overrides on world unload.
	/// </summary>
	internal static void ClearServerPicturePolicy() {
		_serverAllowCustomUploads = null;
		_serverMaxUploadBytes = null;
		_serverMaxTextureDimension = null;
	}

	/// <summary>
	/// Binds all Signage configuration entries to the plugin's BepInEx ConfigFile,
	/// migrating any legacy AllowCustomUploads entry into CustomUploadMode, and loads XML access lists.
	/// </summary>
	public static void Bind(ConfigFile config) {
		_configFile = config;
		bool migratedLegacy = TryConsumeLegacyAllowCustomUploads(config, out CustomUploadMode migratedMode, out bool hadNewKey);

		CustomUploadMode = config.Bind(
			PicturesSection,
			CustomUploadModeKey,
			Config.CustomUploadMode.Blacklist,
			"Custom image upload policy: Disabled, Whitelist, or Blacklist."
		);

		if (migratedLegacy) {
			if (!hadNewKey) {
				CustomUploadMode.Value = migratedMode;
			}
			config.Save();
			SignagePlugin.Log?.LogInfo(
				$"Migrated legacy {LegacyAllowKey} setting to {CustomUploadModeKey} = {CustomUploadMode.Value}."
			);
		}

		MaxUploadBytes = config.Bind(
			PicturesSection,
			"MaxUploadBytes",
			512 * 1024,
			new ConfigDescription(
				"Max uploaded image size in bytes (up to 960 KB).",
				new AcceptableValueRange<int>(32 * 1024, 960 * 1024)
			)
		);

		MaxTextureDimension = config.Bind(
			PicturesSection,
			"MaxTextureDimension",
			1024,
			new ConfigDescription(
				"Max width or height in pixels for uploaded images.",
				new AcceptableValueRange<int>(128, 2048)
			)
		);

		MaxPictureCacheMb = config.Bind(
			PicturesSection,
			"MaxPictureCacheMb",
			128,
			new ConfigDescription(
				"Max disk cache size in MB for synced images.",
				new AcceptableValueRange<int>(16, 1024)
			)
		);

		MaxUploadsPerMinute = config.Bind(
			PicturesSection,
			"MaxUploadsPerMinute",
			8,
			new ConfigDescription(
				"Max custom image uploads per player per minute (server only).",
				new AcceptableValueRange<int>(1, 60)
			)
		);

		string defaultFolder = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
			"My Games",
			"Stationeers",
			"CustomPictures"
		);

		CustomPicturesFolder = config.Bind(
			PicturesSection,
			"CustomPicturesFolder",
			defaultFolder,
			"Local folder scanned for custom PNG/JPG images."
		);

		string configDir = !string.IsNullOrWhiteSpace(config.ConfigFilePath)
			? Path.GetDirectoryName(config.ConfigFilePath)
			: Paths.ConfigPath;
		if (string.IsNullOrWhiteSpace(configDir)) {
			configDir = Paths.ConfigPath;
		}

		WhitelistFilePath = Path.Combine(configDir, $"{SignagePlugin.PluginGuid}-whitelist.xml");
		BlacklistFilePath = Path.Combine(configDir, $"{SignagePlugin.PluginGuid}-blacklist.xml");
		LoadAccessLists(createIfMissing: true);
	}

	/// <summary>
	/// Reloads both whitelist and blacklist XML files from disk.
	/// </summary>
	public static bool LoadAccessLists(bool createIfMissing = false) {
		Action<string> warn = msg => SignagePlugin.Log?.LogWarning(msg);
		bool okW = Whitelist.Load(WhitelistFilePath, createIfMissing, warn);
		bool okB = Blacklist.Load(BlacklistFilePath, createIfMissing, warn);
		return okW && okB;
	}

	/// <summary>
	/// Saves the whitelist XML file to disk.
	/// </summary>
	public static bool SaveWhitelist() =>
		Whitelist.Save(WhitelistFilePath, msg => SignagePlugin.Log?.LogWarning(msg));

	/// <summary>
	/// Saves the blacklist XML file to disk.
	/// </summary>
	public static bool SaveBlacklist() =>
		Blacklist.Save(BlacklistFilePath, msg => SignagePlugin.Log?.LogWarning(msg));

	/// <summary>
	/// Saves the BepInEx configuration file to disk after a programmatic update (e.g. console command).
	/// </summary>
	public static void SaveConfig() {
		_configFile?.Save();
	}

	/// <summary>
	/// Returns (and creates if needed) the content-addressed disk cache directory for custom picture blobs.
	/// </summary>
	public static string GetCacheDirectory() {
		string baseDir = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
			"My Games",
			"Stationeers",
			"CustomPicturesCache"
		);
		Directory.CreateDirectory(baseDir);
		return baseDir;
	}

	private static bool TryConsumeLegacyAllowCustomUploads(
		ConfigFile config,
		out CustomUploadMode migratedMode,
		out bool hadNewKey
	) {
		migratedMode = Config.CustomUploadMode.Blacklist;
		hadNewKey = false;
		if (config == null) return false;

		PropertyInfo orphanedProp = AccessTools.Property(typeof(ConfigFile), "OrphanedEntries");
		if (orphanedProp?.GetValue(config) is not Dictionary<ConfigDefinition, string> orphaned) {
			return false;
		}

		ConfigDefinition newDef = new(PicturesSection, CustomUploadModeKey);
		hadNewKey = orphaned.ContainsKey(newDef);

		ConfigDefinition legacyDef = new(PicturesSection, LegacyAllowKey);
		if (!orphaned.TryGetValue(legacyDef, out string rawLegacy)) {
			return false;
		}

		orphaned.Remove(legacyDef);
		UploadAccessList.TryMigrateLegacyAllowCustomUploads(rawLegacy, out migratedMode);
		return true;
	}
}
