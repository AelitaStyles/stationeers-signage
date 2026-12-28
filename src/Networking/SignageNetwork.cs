// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Cysharp.Threading.Tasks;
using LaunchPadBooster;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;
using Signage.Config;
using Signage.Doors;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
using Signage.Signs;
using Stationeers.ModKit.Networking;

namespace Signage.Networking;

/// <summary>
/// Multiplayer networking facade via LaunchPadBooster.ModNetworking for sign configuration,
/// tape colour/phosphor sync, server policy sync on join, and RPC-backed custom picture transfers.
/// </summary>
public static class SignageNetwork {
	/// <summary>
	/// Registers all Signage network message types, RPCs, join policy sync, and version validation
	/// on the LaunchPadBooster Mod instance.
	/// </summary>
	public static void Register(Mod mod) => SignageNetworkRegistration.Register(mod);

	/// <summary>
	/// Unsubscribes live configuration change hooks on plugin teardown.
	/// </summary>
	internal static void Shutdown() => SignageNetworkRegistration.Shutdown();

	/// <summary>
	/// Sends each connected remote client its current effective upload policy so UI updates live
	/// whenever the server's mode, limits, or access lists change.
	/// </summary>
	public static void BroadcastClientPolicies() => PicturePolicySync.BroadcastClientPolicies();

	/// <summary>
	/// Sends a single remote client its current effective upload policy.
	/// </summary>
	public static void SendPolicyToClient(Client client) => PicturePolicySync.SendPolicyToClient(client);

	/// <summary>
	/// Clears server picture policy overrides and per-host upload rate-limit windows on world unload.
	/// </summary>
	internal static void ClearSessionState() => PicturePolicySync.ClearSessionState();

	/// <summary>
	/// Broadcasts a Signage Console Circuitboard's serialised payload to connected peers.
	/// </summary>
	public static void SendCircuitboardConfig(CircuitboardBase board) =>
		SignageNetworkSenders.SendCircuitboardConfig(board);

	/// <summary>
	/// Broadcasts a two-sided door's label state to connected peers, skipping <paramref name="exceptHostId"/> (the sender).
	/// </summary>
	public static void SendDoorLabels(Door door, long exceptHostId = -1) =>
		SignageNetworkSenders.SendDoorLabels(door, exceptHostId);

	/// <summary>
	/// Broadcasts a door's Hazard Tape overlay state to connected peers, skipping <paramref name="exceptHostId"/>.
	/// </summary>
	public static void SendDoorHazard(Door door, long exceptHostId = -1) =>
		SignageNetworkSenders.SendDoorHazard(door, exceptHostId);

	/// <summary>
	/// Broadcasts a sign or strip label's current configuration to connected peers.
	/// </summary>
	public static void SendSignConfig(SignController sign) =>
		SignageNetworkSenders.SendSignConfig(sign);

	/// <summary>
	/// Broadcasts a tape strip or tape roll's secondary colour and phosphor channels to connected peers.
	/// </summary>
	public static void SendTapeColor(
		Thing tapeThing,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor = PhosphorColorId.None,
		PhosphorColorId secondaryPhosphor = PhosphorColorId.None
	) => SignageNetworkSenders.SendTapeColor(tapeThing, secondaryColorIndex, primaryPhosphor, secondaryPhosphor);

	/// <summary>
	/// Broadcasts a Picture Frame or Decal's picture selection and decal scale to connected peers.
	/// </summary>
	public static void SendPictureSet(PictureFrame frame, PictureSourceKind sourceKind, int builtinIndex, string imageHash, float decalScale = 1f) =>
		SignageNetworkSenders.SendPictureSet(frame, sourceKind, builtinIndex, imageHash, decalScale);

	/// <summary>
	/// Uploads a validated custom picture blob to the host via RPC when running as a remote client,
	/// then stores it in the local cache once accepted.
	/// </summary>
	public static UniTask<(bool ok, string error)> StoreAndUploadBlobAsync(string sha256Hex, byte[] sanitizedBytes) =>
		PictureTransferService.StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);

	/// <summary>
	/// Uploads/stores a custom picture blob and applies it to a Picture Frame or Decal once accepted.
	/// </summary>
	public static UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(PictureFrame frame, string sha256Hex, byte[] sanitizedBytes) =>
		PictureTransferService.UploadAndApplyCustomPictureAsync(frame, sha256Hex, sanitizedBytes);

	/// <summary>
	/// Uploads/stores a custom picture blob and applies it to a Picture Sign face once accepted.
	/// </summary>
	public static UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(SignController sign, bool backFace, string sha256Hex, byte[] sanitizedBytes) =>
		PictureTransferService.UploadAndApplyCustomPictureAsync(sign, backFace, sha256Hex, sanitizedBytes);

	/// <summary>
	/// Requests a missing custom picture blob from the host via RPC when a client approaches a nearby frame or sign.
	/// </summary>
	public static void RequestPictureBlob(string sha256Hex) =>
		PictureTransferService.RequestPictureBlob(sha256Hex);

	/// <summary>Checks and records a per-client custom picture upload against the rolling 1-minute rate limit.</summary>
	internal static bool CheckUploadRateLimit(long hostId) =>
		PicturePolicySync.CheckUploadRateLimit(hostId);

	/// <summary>Checks and records a per-client picture blob fetch against the rolling 1-minute rate limit.</summary>
	internal static bool CheckFetchRateLimit(long hostId) =>
		PicturePolicySync.CheckFetchRateLimit(hostId);
}

/// <summary>
/// Constructs and dispatches outbound Signage network messages to connected peers.
/// </summary>
internal static class SignageNetworkSenders {
	/// <summary>Sends a circuitboard's serialised configuration payload to connected peers.</summary>
	internal static void SendCircuitboardConfig(CircuitboardBase board) {
		if (board == null || board.Board == null) return;
		new CircuitboardConfigMessage {
			ThingId = board.Board.ReferenceId,
			Payload = board.SerializePayload() ?? string.Empty
		}.SendToPeers();
	}

	/// <summary>Sends a two-sided door's label state to peers, skipping <paramref name="exceptHostId"/>.</summary>
	internal static void SendDoorLabels(Door door, long exceptHostId) {
		if (door == null || (!NetworkManager.IsClient && !NetworkManager.IsServer)) return;
		DoorLabelState state = DoorSideLabels.Get(door);
		DoorLabelsMessage message = new() {
			ThingId = door.ReferenceId,
			Front = state.Front ?? string.Empty,
			Back = state.Back ?? string.Empty,
			FrontKind = (byte)state.FrontKind,
			BackKind = (byte)state.BackKind,
			FrontIconKey = state.FrontIconKey ?? string.Empty,
			BackIconKey = state.BackIconKey ?? string.Empty
		};
		message.SendToPeersExcept(exceptHostId);
	}

	/// <summary>Sends a door's Hazard Tape overlay state from the server to connected clients.</summary>
	internal static void SendDoorHazard(Door door, long exceptHostId) {
		if (door == null || !NetworkManager.IsServer) return;
		DoorHazardState state = DoorHazardOverlay.Get(door);
		DoorHazardMessage message = new() {
			ThingId = door.ReferenceId,
			FrontEnabled = state.Front.Enabled,
			FrontPrimaryColor = state.Front.PrimaryColor,
			FrontSecondaryColor = state.Front.SecondaryColor,
			FrontPrimaryPhosphor = (byte)state.Front.PrimaryPhosphor,
			FrontSecondaryPhosphor = (byte)state.Front.SecondaryPhosphor,
			BackEnabled = state.Back.Enabled,
			BackPrimaryColor = state.Back.PrimaryColor,
			BackSecondaryColor = state.Back.SecondaryColor,
			BackPrimaryPhosphor = (byte)state.Back.PrimaryPhosphor,
			BackSecondaryPhosphor = (byte)state.Back.SecondaryPhosphor
		};
		message.SendToPeersExcept(exceptHostId);
	}

	/// <summary>Sends a sign or strip label's configuration snapshot to connected peers.</summary>
	internal static void SendSignConfig(SignController sign) {
		if (sign == null || sign.OwnerStructure == null) return;
		SignSerialization.CreateMessage(sign).SendToPeers();
	}

	/// <summary>Broadcasts a tape strip or roll's secondary colour and phosphor channels from the server.</summary>
	internal static void SendTapeColor(
		Thing tapeThing,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor,
		PhosphorColorId secondaryPhosphor
	) {
		if (tapeThing == null || !NetworkManager.IsServer) return;
		new TapeColorMessage {
			ThingId = tapeThing.ReferenceId,
			SecondaryColorIndex = secondaryColorIndex,
			PrimaryPhosphor = (byte)primaryPhosphor,
			SecondaryPhosphor = (byte)secondaryPhosphor
		}.SendAll(-1);
	}

	/// <summary>Sends a Picture Frame or Decal's picture selection and scale to connected peers.</summary>
	internal static void SendPictureSet(PictureFrame frame, PictureSourceKind sourceKind, int builtinIndex, string imageHash, float decalScale) {
		if (frame == null) return;
		new PictureSetMessage {
			ThingId = frame.ReferenceId,
			SourceKind = (byte)sourceKind,
			BuiltinIndex = builtinIndex,
			ImageHash = imageHash ?? string.Empty,
			DecalScale = decalScale > 0f ? decalScale : 1f
		}.SendToPeers();
	}
}

/// <summary>
/// Registers Signage network messages, RPCs, join serialisers, and live config change hooks.
/// </summary>
internal static class SignageNetworkRegistration {
	/// <summary>Registers Signage network messages, RPCs, join serialisers, and config change listeners.</summary>
	internal static void Register(Mod mod) {
		mod.Networking.Required = true;
		mod.Networking.VersionValidator = VersionValidators.SameMinor(mod);
		mod.Networking.JoinPrefixSerializer = new JoinPolicySerializer();
		mod.Networking.JoinSuffixSerializer = new SignageJoinStateSerializer();

		mod.Networking.RegisterMessage<SignConfigMessage>();
		mod.Networking.RegisterMessage<DoorLabelsMessage>();
		mod.Networking.RegisterMessage<DoorHazardMessage>();
		mod.Networking.RegisterMessage<PictureSetMessage>();
		mod.Networking.RegisterMessage<PicturePolicyMessage>();
		mod.Networking.RegisterMessage<TapeColorMessage>();
		mod.Networking.RegisterMessage<CircuitboardConfigMessage>();

		mod.Networking.RegisterRPC<PictureBlobUploadRpc>();
		mod.Networking.RegisterRPC<PictureBlobFetchRpc>();

		if (SignageConfig.CustomUploadMode != null) {
			SignageConfig.CustomUploadMode.SettingChanged += OnServerPolicyConfigChanged;
		}
		if (SignageConfig.MaxUploadBytes != null) {
			SignageConfig.MaxUploadBytes.SettingChanged += OnServerPolicyConfigChanged;
		}
		if (SignageConfig.MaxTextureDimension != null) {
			SignageConfig.MaxTextureDimension.SettingChanged += OnServerPolicyConfigChanged;
		}
	}

	/// <summary>Unsubscribes server policy config change listeners on plugin teardown.</summary>
	internal static void Shutdown() {
		if (SignageConfig.CustomUploadMode != null) {
			SignageConfig.CustomUploadMode.SettingChanged -= OnServerPolicyConfigChanged;
		}
		if (SignageConfig.MaxUploadBytes != null) {
			SignageConfig.MaxUploadBytes.SettingChanged -= OnServerPolicyConfigChanged;
		}
		if (SignageConfig.MaxTextureDimension != null) {
			SignageConfig.MaxTextureDimension.SettingChanged -= OnServerPolicyConfigChanged;
		}
	}

	private static void OnServerPolicyConfigChanged(object sender, EventArgs e) =>
		PicturePolicySync.BroadcastClientPolicies();
}
