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
using Stationeers.ModKit;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a Picture Frame or Decal's picture selection and decal scale.
/// </summary>
public sealed class PictureSetMessage : INetworkMessage {
	public long ThingId { get; set; }
	public byte SourceKind { get; set; }
	public int BuiltinIndex { get; set; }
	public string ImageHash { get; set; }
	public float DecalScale { get; set; } = 1f;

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
	public void Process(long clientId) {
		if (!ThingLifetime.TryFindAlive(ThingId, out PictureFrame frame)
			|| !frame.TryGetComponent(out PictureFrameController controller)) {
			return;
		}

		PictureSourceKind kind = PictureSanitizer.SanitizeSourceKind(SourceKind);
		SourceKind = (byte)kind;
		if (!ValidateIncomingSelection(frame, controller, kind, clientId)) return;

		float clampedScale = DecalVisuals.ClampScale(DecalScale);
		DecalScale = clampedScale;
		controller.DecalScale = clampedScale;

		if (!ApplySelection(controller, kind)) return;

		if (NetworkManager.IsServer) {
			SourceKind = (byte)controller.SourceKind;
			BuiltinIndex = frame.CurrentPictureIndex;
			ImageHash = controller.ImageHash ?? string.Empty;
			this.SendAll(clientId);
		}
	}

	private bool ValidateIncomingSelection(PictureFrame frame, PictureFrameController controller, PictureSourceKind kind, long clientId) {
		if (kind != PictureSourceKind.CustomBlob) return true;
		if (!PictureSanitizer.IsValidHash(ImageHash)) return false;
		if (!NetworkManager.IsServer) return true;

		if (SignageConfig.IsConnectionAllowedToUpload(clientId)
			&& PictureCache.HasCachedBlob(ImageHash)
			&& !PictureCache.IsCachedBlobGif(ImageHash)) {
			return true;
		}

		SignagePlugin.Log?.LogWarning($"Rejected PictureSetMessage from {clientId}: not permitted, unsupported format, or blob {ImageHash} not present on server.");
		SendAuthoritativeRollback(frame, controller, clientId);
		return false;
	}

	private static void SendAuthoritativeRollback(PictureFrame frame, PictureFrameController controller, long clientId) {
		Client sender = Client.Find(clientId);
		if (sender == null) return;
		new PictureSetMessage {
			ThingId = frame.ReferenceId,
			SourceKind = (byte)controller.SourceKind,
			BuiltinIndex = frame.CurrentPictureIndex,
			ImageHash = controller.ImageHash ?? string.Empty,
			DecalScale = controller.DecalScale
		}.SendToClient(sender);
	}

	private bool ApplySelection(PictureFrameController controller, PictureSourceKind kind) {
		if (kind == PictureSourceKind.CustomBlob) {
			controller.SetCustomBlob(ImageHash, broadcast: false);
			return true;
		}
		if (kind == PictureSourceKind.ModArtwork) {
			string cleanKey = IconRegistry.SanitizeKey(ImageHash);
			if (string.IsNullOrEmpty(cleanKey)) return false;
			controller.SetModArtwork(cleanKey, broadcast: false);
			return true;
		}
		controller.SetBuiltinPicture(BuiltinIndex, broadcast: false);
		return true;
	}
}

/// <summary>
/// Client-to-host RPC uploading a sanitised custom picture blob with server validation and explicit rejection reason.
/// </summary>
public sealed class PictureBlobUploadRpc : INetworkRPC {
	public string ImageHash { get; set; }
	public byte[] Bytes { get; set; }

	public bool Accepted { get; set; }
	public string Error { get; set; }

	/// <inheritdoc />
	public void SerializeCall(RocketBinaryWriter writer) {
		writer.WriteString(ImageHash ?? string.Empty);
		BinaryIoHelper.WriteByteArray(writer, Bytes);
	}

	/// <inheritdoc />
	public void DeserializeCall(RocketBinaryReader reader) {
		ImageHash = reader.ReadString() ?? string.Empty;
		Bytes = BinaryIoHelper.ReadByteArray(reader, PictureSanitizer.MaxProtocolUploadBytes);
	}

	/// <inheritdoc />
	public UniTask ProcessCall(long clientId) {
		if (!TryValidateUpload(clientId, out string error)) {
			Accepted = false;
			Error = error;
			return UniTask.CompletedTask;
		}

		if (!PictureCache.HasCachedBlob(ImageHash)) {
			PictureCache.StoreValidatedBlob(ImageHash, Bytes);
		}

		Accepted = true;
		Error = string.Empty;
		return UniTask.CompletedTask;
	}

	private bool TryValidateUpload(long clientId, out string error) {
		error = null;
		if (!NetworkManager.IsServer) {
			error = "Not connected to server.";
			return false;
		}

		if (!SignageConfig.IsConnectionAllowedToUpload(clientId)) {
			SignagePlugin.Log?.LogWarning($"Rejected upload from {clientId}: not permitted under CustomUploadMode={SignageConfig.CustomUploadMode.Value}.");
			error = SignageConfig.CustomUploadMode.Value == CustomUploadMode.Disabled
				? "Custom uploads disabled on this server."
				: "Not permitted to upload custom images.";
			return false;
		}

		if (!SignageNetwork.CheckUploadRateLimit(clientId)) {
			SignagePlugin.Log?.LogWarning($"Rate-limited picture upload from {clientId}.");
			error = "Upload rate limit reached.";
			return false;
		}

		if (!PictureSanitizer.ValidateUploadedBlob(Bytes, ImageHash, out string err)) {
			SignagePlugin.Log?.LogWarning($"Rejected invalid upload from {clientId}: {err}");
			error = string.IsNullOrEmpty(err) ? "Upload rejected by server." : err;
			return false;
		}

		return true;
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
	public string ImageHash { get; set; }

	public bool Found { get; set; }
	public byte[] Bytes { get; set; }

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
			BinaryIoHelper.WriteByteArray(writer, Bytes);
		}
	}

	/// <inheritdoc />
	public void DeserializeResult(RocketBinaryReader reader) {
		Found = reader.ReadBoolean();
		Bytes = Found ? BinaryIoHelper.ReadByteArray(reader, PictureSanitizer.MaxProtocolUploadBytes) : null;
	}
}

/// <summary>
/// Server-to-client message pushing a client's effective custom picture upload permission and limits
/// so the Picture Picker UI updates live whenever server mode or access lists change.
/// </summary>
public sealed class PicturePolicyMessage : INetworkMessage {
	public bool AllowCustomUploads { get; set; }
	public int MaxUploadBytes { get; set; }
	public int MaxTextureDimension { get; set; }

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
	public void Process(long clientId) {
		if (NetworkManager.IsServer) return;
		SignageConfig.ApplyServerPicturePolicy(AllowCustomUploads, MaxUploadBytes, MaxTextureDimension);
	}
}
