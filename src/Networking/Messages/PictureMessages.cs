// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using LaunchPadBooster.Networking;
using Signage.Config;
using Signage.Icons;
using Signage.Pictures;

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

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteByte(SourceKind);
		writer.WriteInt32(BuiltinIndex);
		writer.WriteString(ImageHash ?? string.Empty);
		writer.WriteSingle(DecalScale > 0f ? DecalScale : 1f);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		SourceKind = reader.ReadByte();
		BuiltinIndex = reader.ReadInt32();
		ImageHash = reader.ReadString() ?? string.Empty;
		DecalScale = reader.ReadSingle();
	}

	/// <inheritdoc />
	public void Process(long hostId) {
		PictureFrame frame = Thing.Find<PictureFrame>(ThingId);
		PictureFrameController controller = frame != null ? frame.GetComponent<PictureFrameController>() : null;
		if (controller == null) return;

		PictureSourceKind kind = PictureSanitizer.SanitizeSourceKind(SourceKind);
		SourceKind = (byte)kind;
		if (kind == PictureSourceKind.CustomBlob) {
			if (!PictureSanitizer.IsValidHash(ImageHash)) return;
			if (NetworkManager.IsServer
				&& (!SignageConfig.IsConnectionAllowedToUpload(hostId)
					|| !PictureCache.HasCachedBlob(ImageHash)
					|| PictureCache.IsCachedBlobGif(ImageHash))) {
				SignagePlugin.Log?.LogWarning($"Rejected PictureSetMessage from {hostId}: not permitted, unsupported format, or blob {ImageHash} not present on server.");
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

		float clampedScale = DecalVisuals.ClampScale(DecalScale);
		DecalScale = clampedScale;
		controller.DecalScale = clampedScale;

		if (kind == PictureSourceKind.CustomBlob) {
			controller.SetCustomBlob(ImageHash, broadcast: false);
		} else if (kind == PictureSourceKind.ModArtwork) {
			string cleanKey = IconRegistry.SanitizeKey(ImageHash);
			if (string.IsNullOrEmpty(cleanKey)) return;
			controller.SetModArtwork(cleanKey, broadcast: false);
		} else {
			controller.SetBuiltinPicture(BuiltinIndex, broadcast: false);
		}

		if (NetworkManager.IsServer) {
			SourceKind = (byte)controller.SourceKind;
			BuiltinIndex = frame.CurrentPictureIndex;
			ImageHash = controller.ImageHash ?? string.Empty;
			this.SendAll(hostId);
		}
	}
}

/// <summary>
/// Client-to-host RPC uploading a sanitised custom picture blob with server validation and explicit rejection reason.
/// </summary>
public sealed class PictureBlobUploadRpc : INetworkRPC {
	public string ImageHash;
	public byte[] Bytes;

	public bool Accepted;
	public string Error;

	/// <inheritdoc />
	public void SerializeCall(RocketBinaryWriter writer) {
		writer.WriteString(ImageHash ?? string.Empty);
		SignageNetwork.WriteByteArray(writer, Bytes);
	}

	/// <inheritdoc />
	public void DeserializeCall(RocketBinaryReader reader) {
		ImageHash = reader.ReadString() ?? string.Empty;
		Bytes = SignageNetwork.ReadByteArray(reader, PictureSanitizer.MaxProtocolUploadBytes);
	}

	/// <inheritdoc />
	public UniTask ProcessCall(long clientId) {
		if (!NetworkManager.IsServer) {
			Accepted = false;
			Error = "Not connected to server.";
			return UniTask.CompletedTask;
		}

		if (!SignageConfig.IsConnectionAllowedToUpload(clientId)) {
			SignagePlugin.Log?.LogWarning($"Rejected upload from {clientId}: not permitted under CustomUploadMode={SignageConfig.CustomUploadMode.Value}.");
			Accepted = false;
			Error = SignageConfig.CustomUploadMode.Value == CustomUploadMode.Disabled
				? "Custom uploads disabled on this server."
				: "Not permitted to upload custom images.";
			return UniTask.CompletedTask;
		}

		if (!SignageNetwork.CheckUploadRateLimit(clientId)) {
			SignagePlugin.Log?.LogWarning($"Rate-limited picture upload from {clientId}.");
			Accepted = false;
			Error = "Upload rate limit reached.";
			return UniTask.CompletedTask;
		}

		if (!PictureSanitizer.ValidateUploadedBlob(Bytes, ImageHash, out string err)) {
			SignagePlugin.Log?.LogWarning($"Rejected invalid upload from {clientId}: {err}");
			Accepted = false;
			Error = string.IsNullOrEmpty(err) ? "Upload rejected by server." : err;
			return UniTask.CompletedTask;
		}

		if (!PictureCache.HasCachedBlob(ImageHash)) {
			PictureCache.StoreValidatedBlob(ImageHash, Bytes);
		}

		Accepted = true;
		Error = string.Empty;
		return UniTask.CompletedTask;
	}

	/// <inheritdoc />
	public void SerializeResult(RocketBinaryWriter writer) {
		writer.WriteBoolean(Accepted);
		writer.WriteString(Error ?? string.Empty);
	}

	/// <inheritdoc />
	public void DeserializeResult(RocketBinaryReader reader) {
		Accepted = reader.ReadBoolean();
		Error = reader.ReadString() ?? string.Empty;
	}
}

/// <summary>
/// Client-to-host RPC fetching a missing custom picture blob by SHA-256 hash.
/// </summary>
public sealed class PictureBlobFetchRpc : INetworkRPC {
	public string ImageHash;

	public bool Found;
	public byte[] Bytes;

	/// <inheritdoc />
	public void SerializeCall(RocketBinaryWriter writer) {
		writer.WriteString(ImageHash ?? string.Empty);
	}

	/// <inheritdoc />
	public void DeserializeCall(RocketBinaryReader reader) {
		ImageHash = reader.ReadString() ?? string.Empty;
	}

	/// <inheritdoc />
	public UniTask ProcessCall(long clientId) {
		if (!NetworkManager.IsServer || !PictureSanitizer.IsValidHash(ImageHash)) {
			Found = false;
			Bytes = null;
			return UniTask.CompletedTask;
		}

		if (PictureCache.TryReadCachedBlob(ImageHash, out byte[] bytes)) {
			Found = true;
			Bytes = bytes;
		} else {
			Found = false;
			Bytes = null;
		}

		return UniTask.CompletedTask;
	}

	/// <inheritdoc />
	public void SerializeResult(RocketBinaryWriter writer) {
		writer.WriteBoolean(Found);
		if (Found) {
			SignageNetwork.WriteByteArray(writer, Bytes);
		}
	}

	/// <inheritdoc />
	public void DeserializeResult(RocketBinaryReader reader) {
		Found = reader.ReadBoolean();
		Bytes = Found ? SignageNetwork.ReadByteArray(reader, PictureSanitizer.MaxProtocolUploadBytes) : null;
	}
}

/// <summary>
/// Server-to-client message pushing a client's effective custom picture upload permission and limits
/// so the Picture Picker UI updates live whenever server mode or access lists change.
/// </summary>
public sealed class PicturePolicyMessage : INetworkMessage {
	public bool AllowCustomUploads;
	public int MaxUploadBytes;
	public int MaxTextureDimension;

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteBoolean(AllowCustomUploads);
		writer.WriteInt32(MaxUploadBytes);
		writer.WriteInt32(MaxTextureDimension);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		AllowCustomUploads = reader.ReadBoolean();
		MaxUploadBytes = reader.ReadInt32();
		MaxTextureDimension = reader.ReadInt32();
	}

	/// <inheritdoc />
	public void Process(long hostId) {
		if (NetworkManager.IsServer) return;
		SignageConfig.ApplyServerPicturePolicy(AllowCustomUploads, MaxUploadBytes, MaxTextureDimension);
	}
}
