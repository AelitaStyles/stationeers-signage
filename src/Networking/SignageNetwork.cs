// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using LaunchPadBooster;
using LaunchPadBooster.Networking;
using Signage.Circuitboards;
using Signage.Config;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
using Signage.Signs;

namespace Signage.Networking;

/// <summary>
/// Multiplayer networking facade via LaunchPadBooster.ModNetworking for sign configuration,
/// tape colour/phosphor sync, server policy sync on join, and RPC-backed custom picture transfers.
/// </summary>
public static class SignageNetwork {
	private static readonly Dictionary<long, Queue<DateTime>> UploadTimestampsByHost = new();

	/// <summary>
	/// Registers all Signage network message types, RPCs, join policy sync, and version validation
	/// on the LaunchPadBooster Mod instance.
	/// </summary>
	public static void Register(Mod mod) {
		mod.Networking.Required = true;
		mod.Networking.VersionValidator = new MajorMinorVersionValidator();
		mod.Networking.JoinPrefixSerializer = new JoinPolicySerializer();

		mod.Networking.RegisterMessage<SignConfigMessage>();
		mod.Networking.RegisterMessage<PictureSetMessage>();
		mod.Networking.RegisterMessage<TapeColorMessage>();
		mod.Networking.RegisterMessage<CircuitboardConfigMessage>();

		mod.Networking.RegisterRPC<PictureBlobUploadRpc>();
		mod.Networking.RegisterRPC<PictureBlobFetchRpc>();
	}

	private sealed class MajorMinorVersionValidator : IVersionValidator {
		public bool ValidateVersion(string remoteVersion) {
			if (TryParseMajorMinor(SignagePlugin.PluginVersion, out int localMajor, out int localMinor)
				&& TryParseMajorMinor(remoteVersion, out int remoteMajor, out int remoteMinor)) {
				return localMajor == remoteMajor && localMinor == remoteMinor;
			}
			return string.Equals(SignagePlugin.PluginVersion, remoteVersion, StringComparison.Ordinal);
		}
	}

	private static bool TryParseMajorMinor(string versionString, out int major, out int minor) {
		major = 0;
		minor = 0;
		if (string.IsNullOrWhiteSpace(versionString)) return false;

		int cut = versionString.IndexOfAny(new[] { '-', '+' });
		string core = cut >= 0 ? versionString.Substring(0, cut) : versionString;
		if (!Version.TryParse(core, out Version parsed)) return false;

		major = parsed.Major;
		minor = parsed.Minor;
		return true;
	}

	private sealed class JoinPolicySerializer : IJoinPrefixSerializer {
		public void SerializeJoinPrefix(RocketBinaryWriter writer) {
			writer.WriteBoolean(SignageConfig.AllowCustomUploads.Value);
			writer.WriteInt32(SignageConfig.MaxUploadBytes.Value);
			writer.WriteInt32(SignageConfig.MaxTextureDimension.Value);
		}

		public void DeserializeJoinPrefix(RocketBinaryReader reader) {
			bool allowUploads = reader.ReadBoolean();
			int maxBytes = reader.ReadInt32();
			int maxDim = reader.ReadInt32();
			SignageConfig.ApplyServerPicturePolicy(allowUploads, maxBytes, maxDim);
		}
	}

	internal static void ClearSessionState() {
		SignageConfig.ClearServerPicturePolicy();
		UploadTimestampsByHost.Clear();
	}

	/// <summary>
	/// Broadcasts a Signage Console Circuitboard's serialized payload to connected peers.
	/// </summary>
	public static void SendCircuitboardConfig(CircuitboardBase board) {
		if (board == null || board.Board == null) return;
		SendToPeers(new CircuitboardConfigMessage {
			ThingId = board.Board.ReferenceId,
			Payload = board.SerializePayload() ?? string.Empty
		});
	}

	/// <summary>
	/// Broadcasts a sign or strip label's current configuration to connected peers.
	/// </summary>
	public static void SendSignConfig(SignController sign) {
		if (sign == null || sign.OwnerStructure == null) return;
		SendToPeers(SignSerialization.CreateMessage(sign));
	}

	/// <summary>
	/// Broadcasts a tape strip or tape roll's secondary colour and phosphor channels to connected peers.
	/// </summary>
	public static void SendTapeColor(
		Thing tapeThing,
		int secondaryColorIndex,
		PhosphorColorId primaryPhosphor = PhosphorColorId.None,
		PhosphorColorId secondaryPhosphor = PhosphorColorId.None
	) {
		if (tapeThing == null) return;
		SendToPeers(new TapeColorMessage {
			ThingId = tapeThing.ReferenceId,
			SecondaryColorIndex = secondaryColorIndex,
			PrimaryPhosphor = (byte)primaryPhosphor,
			SecondaryPhosphor = (byte)secondaryPhosphor
		});
	}

	/// <summary>
	/// Broadcasts a Picture Frame or Decal's picture selection and decal scale to connected peers.
	/// </summary>
	public static void SendPictureSet(PictureFrame frame, PictureSourceKind sourceKind, int builtinIndex, string imageHash, float decalScale = 1f) {
		if (frame == null) return;
		SendToPeers(new PictureSetMessage {
			ThingId = frame.ReferenceId,
			SourceKind = (byte)sourceKind,
			BuiltinIndex = builtinIndex,
			ImageHash = imageHash ?? string.Empty,
			DecalScale = decalScale > 0f ? decalScale : 1f
		});
	}

	/// <summary>
	/// Uploads a validated custom picture blob to the host via RPC when running as a remote client,
	/// then stores it in the local cache once accepted.
	/// </summary>
	public static async UniTask<(bool ok, string error)> StoreAndUploadBlobAsync(string sha256Hex, byte[] sanitizedBytes) {
		if (!PictureSanitizer.IsValidHash(sha256Hex) || sanitizedBytes == null) {
			return (false, "Invalid image data.");
		}

		if (NetworkManager.IsClient && !NetworkManager.IsServer) {
			if (!SignageConfig.EffectiveAllowCustomUploads) {
				return (false, "Custom image uploads are disabled on this server.");
			}

			PictureBlobUploadRpc rpc = new() {
				ImageHash = sha256Hex,
				Bytes = sanitizedBytes
			};

			try {
				await rpc.CallHost();
			} catch (Exception ex) {
				SignagePlugin.Log?.LogWarning($"Picture upload RPC failed: {ex.Message}");
				return (false, "Upload timed out or failed.");
			}

			if (!rpc.Accepted) {
				return (false, string.IsNullOrEmpty(rpc.Error) ? "Upload rejected by server." : rpc.Error);
			}
		}

		PictureCache.StoreValidatedBlob(sha256Hex, sanitizedBytes);
		return (true, null);
	}

	/// <summary>
	/// Uploads/stores a custom picture blob and applies it to a Picture Frame or Decal once accepted.
	/// </summary>
	public static async UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(PictureFrame frame, string sha256Hex, byte[] sanitizedBytes) {
		if (frame == null) return (false, "Target no longer exists.");
		var (ok, error) = await StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);
		if (!ok) return (false, error);
		if (frame == null) return (false, "Target no longer exists.");
		frame.GetComponent<PictureFrameController>()?.SetCustomBlob(sha256Hex, broadcast: true);
		return (true, null);
	}

	/// <summary>
	/// Uploads/stores a custom picture blob and applies it to a Picture Sign face once accepted.
	/// </summary>
	public static async UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(SignController sign, bool backFace, string sha256Hex, byte[] sanitizedBytes) {
		if (sign == null) return (false, "Target no longer exists.");
		var (ok, error) = await StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);
		if (!ok) return (false, error);
		if (sign == null) return (false, "Target no longer exists.");
		sign.SetPictureFace(backFace, PictureSourceKind.CustomBlob, 0, sha256Hex, broadcast: true);
		return (true, null);
	}

	/// <summary>
	/// Requests a missing custom picture blob from the host via RPC when a client approaches a nearby frame or sign.
	/// </summary>
	public static void RequestPictureBlob(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return;
		if (!NetworkManager.IsClient || NetworkManager.IsServer) return;
		if (!PictureCache.MarkRequestInFlight(sha256Hex)) return;

		FetchPictureBlobAsync(sha256Hex).Forget();
	}

	private static async UniTaskVoid FetchPictureBlobAsync(string sha256Hex) {
		try {
			PictureBlobFetchRpc rpc = new() {
				ImageHash = sha256Hex
			};
			await rpc.CallHost();

			if (!rpc.Found || rpc.Bytes == null || rpc.Bytes.Length == 0) {
				return;
			}

			if (!PictureSanitizer.ValidateUploadedBlob(rpc.Bytes, sha256Hex, out string err, useProtocolCaps: true)) {
				SignagePlugin.Log?.LogWarning($"Ignored invalid relayed picture blob: {err}");
				return;
			}

			PictureCache.StoreValidatedBlob(sha256Hex, rpc.Bytes);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Picture fetch RPC failed for {sha256Hex}: {ex.Message}");
		} finally {
			PictureCache.ClearRequestInFlight(sha256Hex);
		}
	}

	private static void SendToPeers<T>(T message) where T : INetworkMessage {
		if (!NetworkManager.IsClient && !NetworkManager.IsServer) return;
		if (NetworkManager.IsServer) {
			message.SendAll(-1);
		} else {
			message.SendToHost();
		}
	}

	internal static bool CheckUploadRateLimit(long hostId) {
		DateTime now = DateTime.UtcNow;
		if (!UploadTimestampsByHost.TryGetValue(hostId, out Queue<DateTime> queue)) {
			queue = new Queue<DateTime>();
			UploadTimestampsByHost[hostId] = queue;
		}

		while (queue.Count > 0 && (now - queue.Peek()).TotalSeconds > 60.0) {
			queue.Dequeue();
		}

		if (queue.Count >= SignageConfig.MaxUploadsPerMinute.Value) {
			return false;
		}

		queue.Enqueue(now);
		return true;
	}

	internal static void WriteByteArray(RocketBinaryWriter writer, byte[] data) {
		if (data == null) {
			writer.WriteInt32(0);
			return;
		}
		writer.WriteInt32(data.Length);
		for (int i = 0; i < data.Length; i++) {
			writer.WriteByte(data[i]);
		}
	}

	internal static byte[] ReadByteArray(RocketBinaryReader reader, int maxAllowed) {
		int len = reader.ReadInt32();
		if (len <= 0 || len > maxAllowed) {
			return Array.Empty<byte>();
		}
		byte[] buf = new byte[len];
		for (int i = 0; i < len; i++) {
			buf[i] = reader.ReadByte();
		}
		return buf;
	}
}

[HarmonyPatch(typeof(WorldManager), nameof(WorldManager.ClearWorld))]
internal static class SignageNetworkClearWorldPatch {
	[HarmonyPostfix]
	private static void Postfix() {
		SignageNetwork.ClearSessionState();
	}
}
