// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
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

	/// <summary>
	/// Removes the <c>signage</c> console command registration on plugin teardown.
	/// </summary>
	internal static void Unregister() => CommandLine._commandsMap?.Remove(CommandKey);

	/// <inheritdoc />
	public override IEnumerable<string> GetCompletions(int argIndex, string prefix) {
		string p = prefix ?? string.Empty;
		return argIndex switch {
			0 => FilterByPrefix(RootCompletions, p),
			1 => FilterByPrefix(SecondCompletions, p),
			2 => GetOnlinePlayerCompletions(p),
			_ => Array.Empty<string>()
		};
	}

	private static IEnumerable<string> FilterByPrefix(string[] options, string prefix) =>
		options.Where(opt => opt.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

	private static IEnumerable<string> GetOnlinePlayerCompletions(string prefix) =>
		NetworkBase.Clients
			.Where(c => c != null && !string.IsNullOrWhiteSpace(c.name) && c.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			.Select(c => c.name);

	/// <inheritdoc />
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

		return args[1].ToLowerInvariant() switch {
			"list" => FormatList(listName, isWhitelist, list),
			"add" => args.Length >= 3 ? ExecuteAdd(listName, list, saveList, JoinTargetArgs(args, 2)) : ERROR_INVALID_SYNTAX,
			"remove" => args.Length >= 3 ? ExecuteRemove(listName, list, saveList, JoinTargetArgs(args, 2)) : ERROR_INVALID_SYNTAX,
			_ => ERROR_INVALID_SYNTAX
		};
	}

	private static string ExecuteAdd(string listName, UploadAccessList list, Func<bool> saveList, string target) {
		if (string.IsNullOrWhiteSpace(target)) {
			return ERROR_INVALID_ARGUMENTS;
		}

		if (TryAddLiteralTarget(listName, list, saveList, target, out string literalResult)) {
			return literalResult;
		}

		Client online = FindOnlineClientByName(target);
		if (online != null) {
			return AddOnlineClient(listName, list, saveList, online);
		}

		Human offlineHuman = FindOfflineHumanByName(target);
		if (offlineHuman != null && offlineHuman.OwnerClientId != 0) {
			return AddOfflineHuman(listName, list, saveList, offlineHuman, target);
		}

		ConsoleWindow.PrintError(
			$"Player '{target}' not found. Pass a ClientID, IP, or CIDR directly.",
			suppressStacktrace: true
		);
		return null;
	}

	private static bool TryAddLiteralTarget(
		string listName,
		UploadAccessList list,
		Func<bool> saveList,
		string target,
		out string result
	) {
		result = null;
		if (!UploadAccessList.TryParseLiteralTarget(
			target,
			out UploadAccessEntryType type,
			out string canonical,
			out ulong clientId,
			out IPAddress ip
		)) {
			return false;
		}

		bool added = type switch {
			UploadAccessEntryType.ClientId => list.AddClientId(clientId, FindOnlineClientById(clientId)?.name),
			UploadAccessEntryType.Ip => list.AddIp(ip),
			UploadAccessEntryType.Cidr => list.AddCidr(canonical),
			_ => false
		};

		saveList();
		SignageNetwork.BroadcastClientPolicies();
		result = added
			? $"Added {type} '{canonical}' to {listName}."
			: $"{type} '{canonical}' is already on the {listName}.";
		return true;
	}

	private static string AddOnlineClient(string listName, UploadAccessList list, Func<bool> saveList, Client online) {
		bool addedId = list.AddClientId(online.ClientId, online.name);
		bool hasIp = SignageConfig.TryGetClientIp(online, out IPAddress clientIp);
		bool addedIp = hasIp && list.AddIp(clientIp, online.name);

		saveList();
		SignageNetwork.BroadcastClientPolicies();

		string details = hasIp
			? $"ClientID {online.ClientId}, IP {clientIp}"
			: $"ClientID {online.ClientId}, no IP available";

		return addedId || addedIp
			? $"Added '{online.name}' ({details}) to {listName}."
			: $"'{online.name}' ({details}) is already on the {listName}.";
	}

	private static string AddOfflineHuman(
		string listName,
		UploadAccessList list,
		Func<bool> saveList,
		Human offlineHuman,
		string fallbackName
	) {
		string displayName = !string.IsNullOrWhiteSpace(offlineHuman.DisplayName) ? offlineHuman.DisplayName : fallbackName;
		bool addedId = list.AddClientId(offlineHuman.OwnerClientId, displayName);

		saveList();
		SignageNetwork.BroadcastClientPolicies();

		return addedId
			? $"Added offline player '{displayName}' (ClientID {offlineHuman.OwnerClientId}, no IP available) to {listName}."
			: $"Offline player '{displayName}' (ClientID {offlineHuman.OwnerClientId}) is already on the {listName}.";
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
		Client found = NetworkBase.Clients.FirstOrDefault(c => c != null && string.Equals(c.name, username, StringComparison.OrdinalIgnoreCase));
		if (found != null) return found;
		if (NetworkManager.HostClient != null
			&& string.Equals(NetworkManager.HostClient.name, username, StringComparison.OrdinalIgnoreCase)) {
			return NetworkManager.HostClient;
		}
		return null;
	}

	private static Client FindOnlineClientById(ulong clientId) => Client.Find(clientId);

	private static Human FindOfflineHumanByName(string username) =>
		Human.AllHumans?.FirstOrDefault(h =>
			h != null && !string.IsNullOrWhiteSpace(h.DisplayName)
			&& string.Equals(h.DisplayName, username, StringComparison.OrdinalIgnoreCase));
}
