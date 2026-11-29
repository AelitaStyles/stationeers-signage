// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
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
/// tape colour/phosphor sync, and rate-limited custom picture blob transfers.
/// </summary>
public static class SignageNetwork {
	private static readonly Dictionary<long, Queue<DateTime>> UploadTimestampsByHost = new();

	/// <summary>
	/// Registers all Signage network message types on the LaunchPadBooster Mod instance.
	/// </summary>
	public static void Register(Mod mod) {
		mod.Networking.Required = true;
		mod.Networking.RegisterMessage<SignConfigMessage>();
		mod.Networking.RegisterMessage<PictureSetMessage>();
		mod.Networking.RegisterMessage<PictureBlobUploadMessage>();
		mod.Networking.RegisterMessage<PictureBlobRequestMessage>();
		mod.Networking.RegisterMessage<PictureBlobRelayMessage>();
		mod.Networking.RegisterMessage<TapeColorMessage>();
		mod.Networking.RegisterMessage<CircuitboardConfigMessage>();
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
	/// Stores a validated custom picture blob locally and uploads it to the host when running as a client.
	/// </summary>
	public static bool StoreAndUploadBlob(string sha256Hex, byte[] sanitizedBytes) {
		if (!PictureSanitizer.IsValidHash(sha256Hex) || sanitizedBytes == null) {
			return false;
		}

		PictureCache.StoreValidatedBlob(sha256Hex, sanitizedBytes);

		if (NetworkManager.IsClient && !NetworkManager.IsServer) {
			new PictureBlobUploadMessage {
				ImageHash = sha256Hex,
				Bytes = sanitizedBytes
			}.SendToHost();
		}
		return true;
	}

	/// <summary>
	/// Stores/uploads a custom picture blob and applies it to a Picture Frame or Decal.
	/// </summary>
	public static void UploadAndApplyCustomPicture(PictureFrame frame, string sha256Hex, byte[] sanitizedBytes) {
		if (frame == null || !StoreAndUploadBlob(sha256Hex, sanitizedBytes)) return;
		frame.GetComponent<PictureFrameController>()?.SetCustomBlob(sha256Hex, broadcast: true);
	}

	/// <summary>
	/// Stores/uploads a custom picture blob and applies it to a Picture Sign face.
	/// </summary>
	public static void UploadAndApplyCustomPicture(SignController sign, bool backFace, string sha256Hex, byte[] sanitizedBytes) {
		if (sign == null || !StoreAndUploadBlob(sha256Hex, sanitizedBytes)) return;
		sign.SetPictureFace(backFace, PictureSourceKind.CustomBlob, 0, sha256Hex, broadcast: true);
	}

	/// <summary>
	/// Requests a missing custom picture blob from the host when a client approaches a nearby frame or sign.
	/// </summary>
	public static void RequestPictureBlob(string sha256Hex) {
		if (!PictureSanitizer.IsValidHash(sha256Hex)) return;
		if (!NetworkManager.IsClient || NetworkManager.IsServer) return;
		if (!PictureCache.MarkRequestInFlight(sha256Hex)) return;

		new PictureBlobRequestMessage {
			ImageHash = sha256Hex
		}.SendToHost();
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
