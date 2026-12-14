// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using Signage.Networking;
using Util.Commands;

namespace Signage.Config;

/// <summary>
/// Server/host console command (<c>signage</c>) for managing custom image upload mode
/// and XML-backed whitelist/blacklist entries.
/// </summary>
public sealed class SignageUploadCommand : CommandBase {
	public const string CommandKey = "signage";

	private static readonly string[] RootCompletions = { "mode", "whitelist", "blacklist", "reload" };
	private static readonly string[] SecondCompletions = { "add", "remove", "list", "disabled", "whitelist", "blacklist" };

	public override CommandScope Scope => CommandScope.HostOrSinglePlayer;

	public override bool IsLaunchCmd => false;

	public override string HelpText =>
		"Manage custom image upload permissions. " +
		"Usage: signage mode [disabled|whitelist|blacklist] | " +
		"signage <whitelist|blacklist> <add|remove> <username|clientId|ip|cidr> | " +
		"signage <whitelist|blacklist> list | signage reload";

	public override string[] Arguments => new[] {
		"mode [disabled|whitelist|blacklist]",
		"<whitelist|blacklist> add <username|clientId|ip|cidr>",
		"<whitelist|blacklist> remove <username|clientId|ip|cidr>",
		"<whitelist|blacklist> list",
		"reload"
	};

	/// <summary>
	/// Registers the <c>signage</c> console command with Stationeers' CommandLine if not already registered.
	/// </summary>
	public static void Register() {
		if (!CommandLine.CommandsMap.ContainsKey(CommandKey)) {
			CommandLine.AddCommand(CommandKey, new SignageUploadCommand());
		}
	}

	public override IEnumerable<string> GetCompletions(int argIndex, string prefix) {
		string p = prefix ?? string.Empty;
		if (argIndex == 0) {
			foreach (string opt in RootCompletions) {
				if (opt.StartsWith(p, StringComparison.OrdinalIgnoreCase)) yield return opt;
			}
			yield break;
		}

		if (argIndex == 1) {
			foreach (string opt in SecondCompletions) {
				if (opt.StartsWith(p, StringComparison.OrdinalIgnoreCase)) yield return opt;
			}
			yield break;
		}

		if (argIndex == 2) {
			foreach (Client client in NetworkBase.Clients) {
				if (client != null && !string.IsNullOrWhiteSpace(client.name)
					&& client.name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) {
					yield return client.name;
				}
			}
		}
	}

	public override string Execute(string[] args) {
		if (!EnforceScope(CommandKey)) {
			return null;
		}

		if (args == null || args.Length == 0) {
			return ERROR_INVALID_SYNTAX;
		}

		string sub = args[0].ToLowerInvariant();
		return sub switch {
			"mode" => ExecuteMode(args),
			"whitelist" => ExecuteListAction(isWhitelist: true, args),
			"blacklist" => ExecuteListAction(isWhitelist: false, args),
			"reload" => ExecuteReload(),
			_ => ERROR_INVALID_SYNTAX
		};
	}

	private static string ExecuteMode(string[] args) {
		if (args.Length == 1) {
			int wCount = SignageConfig.Whitelist.GetEntriesSnapshot().Count;
			int bCount = SignageConfig.Blacklist.GetEntriesSnapshot().Count;
			return $"CustomUploadMode is {SignageConfig.CustomUploadMode.Value} (whitelist: {wCount}, blacklist: {bCount}).";
		}

		if (!GetEnum(args, 1, "mode", out CustomUploadMode nextMode)) {
			return null;
		}

		SignageConfig.CustomUploadMode.Value = nextMode;
		SignageConfig.SaveConfig();
		SignageNetwork.BroadcastClientPolicies();
		return $"CustomUploadMode set to {nextMode}.";
	}

	private static string ExecuteReload() {
		bool ok = SignageConfig.LoadAccessLists(createIfMissing: false);
		SignageNetwork.BroadcastClientPolicies();
		int wCount = SignageConfig.Whitelist.GetEntriesSnapshot().Count;
		int bCount = SignageConfig.Blacklist.GetEntriesSnapshot().Count;
		if (!ok) {
			ConsoleWindow.PrintError("Failed to load access list files; see log.", suppressStacktrace: true);
			return null;
		}
		return $"Reloaded Signage access lists (whitelist: {wCount}, blacklist: {bCount}).";
	}

	private static string ExecuteListAction(bool isWhitelist, string[] args) {
		if (args.Length < 2) {
			return ERROR_INVALID_SYNTAX;
		}

		string listName = isWhitelist ? "whitelist" : "blacklist";
		UploadAccessList list = isWhitelist ? SignageConfig.Whitelist : SignageConfig.Blacklist;
		Func<bool> saveList = isWhitelist ? SignageConfig.SaveWhitelist : SignageConfig.SaveBlacklist;

		string action = args[1].ToLowerInvariant();
		switch (action) {
			case "list":
				return FormatList(listName, isWhitelist, list);

			case "add":
				if (args.Length < 3) return ERROR_INVALID_SYNTAX;
				return ExecuteAdd(listName, list, saveList, JoinTargetArgs(args, 2));

			case "remove":
				if (args.Length < 3) return ERROR_INVALID_SYNTAX;
				return ExecuteRemove(listName, list, saveList, JoinTargetArgs(args, 2));

			default:
				return ERROR_INVALID_SYNTAX;
		}
	}

	private static string ExecuteAdd(string listName, UploadAccessList list, Func<bool> saveList, string target) {
		if (string.IsNullOrWhiteSpace(target)) {
			return ERROR_INVALID_ARGUMENTS;
		}

		if (UploadAccessList.TryParseLiteralTarget(
			target,
			out UploadAccessEntryType type,
			out string canonical,
			out ulong clientId,
			out IPAddress ip
		)) {
			bool added = type switch {
				UploadAccessEntryType.ClientId => list.AddClientId(clientId, FindOnlineClientById(clientId)?.name),
				UploadAccessEntryType.Ip => list.AddIp(ip),
				UploadAccessEntryType.Cidr => list.AddCidr(canonical),
				_ => false
			};

			saveList();
			SignageNetwork.BroadcastClientPolicies();
			return added
				? $"Added {type} '{canonical}' to {listName}."
				: $"{type} '{canonical}' is already on the {listName}.";
		}

		// Treat target as a username: check online clients first, then offline characters in the world.
		Client online = FindOnlineClientByName(target);
		if (online != null) {
			bool addedId = list.AddClientId(online.ClientId, online.name);
			bool hasIp = SignageConfig.TryGetClientIp(online, out IPAddress clientIp);
			bool addedIp = hasIp && list.AddIp(clientIp, online.name);

			saveList();
			SignageNetwork.BroadcastClientPolicies();

			string details = hasIp
				? $"ClientID {online.ClientId}, IP {clientIp}"
				: $"ClientID {online.ClientId}, no IP available";

			if (addedId || addedIp) {
				return $"Added '{online.name}' ({details}) to {listName}.";
			}
			return $"'{online.name}' ({details}) is already on the {listName}.";
		}

		Human offlineHuman = FindOfflineHumanByName(target);
		if (offlineHuman != null && offlineHuman.OwnerClientId != 0) {
			string displayName = !string.IsNullOrWhiteSpace(offlineHuman.DisplayName) ? offlineHuman.DisplayName : target;
			bool addedId = list.AddClientId(offlineHuman.OwnerClientId, displayName);

			saveList();
			SignageNetwork.BroadcastClientPolicies();

			return addedId
				? $"Added offline player '{displayName}' (ClientID {offlineHuman.OwnerClientId}, no IP available) to {listName}."
				: $"Offline player '{displayName}' (ClientID {offlineHuman.OwnerClientId}) is already on the {listName}.";
		}

		ConsoleWindow.PrintError(
			$"Player '{target}' not found. Pass a ClientID, IP, or CIDR directly.",
			suppressStacktrace: true
		);
		return null;
	}

	private static string ExecuteRemove(string listName, UploadAccessList list, Func<bool> saveList, string target) {
		if (string.IsNullOrWhiteSpace(target)) {
			return ERROR_INVALID_ARGUMENTS;
		}

		int removed;
		if (UploadAccessList.TryParseLiteralTarget(
			target,
			out UploadAccessEntryType type,
			out string canonical,
			out ulong clientId,
			out IPAddress ip
		)) {
			removed = type switch {
				UploadAccessEntryType.ClientId => list.RemoveClientId(clientId),
				UploadAccessEntryType.Ip => list.RemoveIp(ip),
				UploadAccessEntryType.Cidr => list.RemoveCidr(canonical),
				_ => 0
			};

			if (removed > 0) {
				saveList();
				SignageNetwork.BroadcastClientPolicies();
				return $"Removed {type} '{canonical}' from {listName}.";
			}
			return $"{type} '{canonical}' was not found on the {listName}.";
		}

		ulong resolvedId = 0;
		IPAddress resolvedIp = null;
		Client online = FindOnlineClientByName(target);
		if (online != null) {
			resolvedId = online.ClientId;
			SignageConfig.TryGetClientIp(online, out resolvedIp);
		} else {
			Human offlineHuman = FindOfflineHumanByName(target);
			if (offlineHuman != null) {
				resolvedId = offlineHuman.OwnerClientId;
			}
		}

		removed = list.RemovePlayer(target, resolvedId, resolvedIp);
		if (removed > 0) {
			saveList();
			SignageNetwork.BroadcastClientPolicies();
			return $"Removed {removed} entr{(removed == 1 ? "y" : "ies")} for '{target}' from {listName}.";
		}
		return $"No entries matching '{target}' found on the {listName}.";
	}

	private static string FormatList(string listName, bool isWhitelist, UploadAccessList list) {
		List<UploadAccessEntry> entries = list.GetEntriesSnapshot();
		bool isActive = isWhitelist
			? SignageConfig.CustomUploadMode.Value == CustomUploadMode.Whitelist
			: SignageConfig.CustomUploadMode.Value == CustomUploadMode.Blacklist;

		StringBuilder sb = new();
		sb.Append($"Signage {listName} ({(isActive ? "active" : "inactive")}, mode={SignageConfig.CustomUploadMode.Value}, {entries.Count} entr{(entries.Count == 1 ? "y" : "ies")})");
		if (entries.Count == 0) {
			sb.Append(": (empty)");
			return sb.ToString();
		}

		for (int i = 0; i < entries.Count; i++) {
			UploadAccessEntry e = entries[i];
			sb.AppendLine();
			sb.Append($"  [{e.Type}] {e.Value}");
			if (!string.IsNullOrWhiteSpace(e.Username)) {
				sb.Append($" ({e.Username})");
			}
		}
		return sb.ToString();
	}

	private static string JoinTargetArgs(string[] args, int startIndex) {
		if (args.Length - startIndex == 1) {
			return args[startIndex].Trim();
		}
		return string.Join(" ", args, startIndex, args.Length - startIndex).Trim();
	}

	private static Client FindOnlineClientByName(string username) {
		foreach (Client client in NetworkBase.Clients) {
			if (client != null && string.Equals(client.name, username, StringComparison.OrdinalIgnoreCase)) {
				return client;
			}
		}
		if (NetworkManager.HostClient != null
			&& string.Equals(NetworkManager.HostClient.name, username, StringComparison.OrdinalIgnoreCase)) {
			return NetworkManager.HostClient;
		}
		return null;
	}

	private static Client FindOnlineClientById(ulong clientId) => Client.Find(clientId);

	private static Human FindOfflineHumanByName(string username) {
		if (Human.AllHumans == null) return null;
		foreach (Human human in Human.AllHumans) {
			if (human != null && !string.IsNullOrWhiteSpace(human.DisplayName)
				&& string.Equals(human.DisplayName, username, StringComparison.OrdinalIgnoreCase)) {
				return human;
			}
		}
		return null;
	}
}
