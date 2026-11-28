using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Signage.Config;
using Signage.Pictures;
using UnityEngine;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a Picture Frame or Decal's picture selection and decal scale.
/// </summary>
public sealed class PictureSetMessage : INetworkMessage {
	public long ThingId;
	public byte SourceKind;
	public int BuiltinIndex;
	public string ImageHash;
	public float DecalScale = 1f;

	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteByte(SourceKind);
		writer.WriteInt32(BuiltinIndex);
		writer.WriteString(ImageHash ?? string.Empty);
		writer.WriteSingle(DecalScale > 0f ? DecalScale : 1f);
	}

	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		SourceKind = reader.ReadByte();
		BuiltinIndex = reader.ReadInt32();
		ImageHash = reader.ReadString() ?? string.Empty;
		DecalScale = reader.ReadSingle();
	}

	public void Process(long hostId) {
		PictureFrame frame = Thing.Find<PictureFrame>(ThingId);
		PictureFrameController controller = frame != null ? frame.GetComponent<PictureFrameController>() : null;
		if (controller == null) return;

		PictureSourceKind kind = (PictureSourceKind)SourceKind;
		if (kind == PictureSourceKind.CustomBlob) {
			if (!PictureSanitizer.IsValidHash(ImageHash)) return;
			if (NetworkManager.IsServer && (!SignageConfig.AllowCustomUploads.Value || !PictureCache.HasCachedBlob(ImageHash))) {
				SignagePlugin.Log?.LogWarning($"Rejected PictureSetMessage from {hostId}: blob {ImageHash} not present on server.");
				Client sender = Client.Find(hostId);
				if (sender != null) {
					new PictureSetMessage {
						ThingId = frame.ReferenceId,
						SourceKind = (byte)controller.SourceKind,
						BuiltinIndex = frame.CurrentPictureIndex,
						ImageHash = controller.ImageHash ?? string.Empty,
						DecalScale = controller.DecalScale
					}.SendToClient(sender);
				}
				return;
			}
		}

		float clampedScale = (!float.IsNaN(DecalScale) && !float.IsInfinity(DecalScale) && DecalScale > 0f)
			? Mathf.Clamp(DecalScale, PictureFrameController.MinDecalScale, PictureFrameController.MaxDecalScale)
			: 1f;
		DecalScale = clampedScale;
		controller.DecalScale = clampedScale;

		if (kind == PictureSourceKind.CustomBlob) {
			controller.SetCustomBlob(ImageHash, broadcast: false);
		} else {
			controller.SetBuiltinPicture(BuiltinIndex, broadcast: false);
		}

		if (NetworkManager.IsServer) {
			this.SendAll(hostId);
		}
	}
}

/// <summary>
/// Shared binary payload base for custom picture blob upload and relay messages.
/// </summary>
public abstract class PictureBlobPayloadMessage : INetworkMessage {
	public string ImageHash;
	public byte[] Bytes;

	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteString(ImageHash ?? string.Empty);
		SignageNetwork.WriteByteArray(writer, Bytes);
	}

	public void Deserialize(RocketBinaryReader reader) {
		ImageHash = reader.ReadString() ?? string.Empty;
		Bytes = SignageNetwork.ReadByteArray(reader, PictureSanitizer.MaxProtocolUploadBytes);
	}

	public abstract void Process(long hostId);
}

/// <summary>
/// Client-to-host custom picture blob upload message (rate-limited and validated server-side).
/// </summary>
public sealed class PictureBlobUploadMessage : PictureBlobPayloadMessage {
	public override void Process(long hostId) {
		if (!NetworkManager.IsServer) return;

		if (!SignageConfig.AllowCustomUploads.Value) {
			SignagePlugin.Log?.LogWarning($"Ignored upload from {hostId}: AllowCustomUploads is disabled.");
			return;
		}

		if (!SignageNetwork.CheckUploadRateLimit(hostId)) {
			SignagePlugin.Log?.LogWarning($"Rate-limited picture upload from {hostId}.");
			return;
		}

		if (!PictureSanitizer.ValidateUploadedBlob(Bytes, ImageHash, out string err)) {
			SignagePlugin.Log?.LogWarning($"Rejected invalid upload from {hostId}: {err}");
			return;
		}

		if (!PictureCache.HasCachedBlob(ImageHash)) {
			PictureCache.StoreValidatedBlob(ImageHash, Bytes);
		}
	}
}

/// <summary>
/// Client-to-host demand request for a missing custom picture blob when approaching a frame or sign.
/// </summary>
public sealed class PictureBlobRequestMessage : INetworkMessage {
	public string ImageHash;

	public void Serialize(RocketBinaryWriter writer) => writer.WriteString(ImageHash ?? string.Empty);

	public void Deserialize(RocketBinaryReader reader) => ImageHash = reader.ReadString() ?? string.Empty;

	public void Process(long hostId) {
		if (!NetworkManager.IsServer) return;
		if (!PictureSanitizer.IsValidHash(ImageHash)) return;
		if (!PictureCache.TryReadCachedBlob(ImageHash, out byte[] bytes)) return;

		PictureBlobRelayMessage relay = new() {
			ImageHash = ImageHash,
			Bytes = bytes
		};
		Client client = Client.Find(hostId);
		if (client == null) return;
		relay.SendToClient(client);
	}
}

/// <summary>
/// Host-to-client response relaying a validated custom picture blob to the requesting client.
/// </summary>
public sealed class PictureBlobRelayMessage : PictureBlobPayloadMessage {
	public override void Process(long hostId) {
		if (NetworkManager.IsServer) return;

		if (!PictureSanitizer.ValidateUploadedBlob(Bytes, ImageHash, out string err, useProtocolCaps: true)) {
			SignagePlugin.Log?.LogWarning($"Ignored invalid relayed picture blob: {err}");
			PictureCache.ClearRequestInFlight(ImageHash);
			return;
		}

		PictureCache.StoreValidatedBlob(ImageHash, Bytes);
	}
}
