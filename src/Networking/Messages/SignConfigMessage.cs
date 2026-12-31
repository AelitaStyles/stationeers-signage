// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Signage.Compat;
using Signage.Core;
using Signage.Icons;
using Signage.Pictures;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ModKit.Networking;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising a sign or strip label's face content, paint channels, and picture state.
/// </summary>
public sealed class SignConfigMessage : INetworkMessage {
	public long ThingId { get; set; }
	public bool FrontEnabled { get; set; }
	public string FrontIconKey { get; set; }
	public int FrontArrow { get; set; }
	public string FrontText { get; set; }
	public int FrontBadgeColor { get; set; } = -1;
	public string FrontBadgeCode { get; set; }
	public byte FrontBorderStyle { get; set; }
	public bool BackEnabled { get; set; }
	public string BackIconKey { get; set; }
	public int BackArrow { get; set; }
	public string BackText { get; set; }
	public int BackBadgeColor { get; set; } = -1;
	public string BackBadgeCode { get; set; }
	public byte BackBorderStyle { get; set; }
	public int SecondaryColorIndex { get; set; } = -1;
	public byte PrimaryPhosphor { get; set; }
	public byte SecondaryPhosphor { get; set; }
	public int FrameColorIndex { get; set; } = SignController.InheritColorIndex;
	public int BackPrimaryColorIndex { get; set; } = SignController.InheritColorIndex;
	public int BackSecondaryColorIndex { get; set; } = SignController.InheritColorIndex;
	public byte BackPrimaryPhosphor { get; set; }
	public byte BackSecondaryPhosphor { get; set; }
	public byte FrontPictureSource { get; set; }
	public int FrontPictureIndex { get; set; }
	public string FrontPictureHash { get; set; }
	public byte BackPictureSource { get; set; }
	public int BackPictureIndex { get; set; }
	public string BackPictureHash { get; set; }
	public float DecalScale { get; set; } = 1f;
	public byte DecalAspect { get; set; } = (byte)SignDecalAspect.Ratio1x2;

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteBoolean(FrontEnabled);
		writer.WriteString(FrontIconKey ?? string.Empty);
		writer.WriteInt32(FrontArrow);
		writer.WriteString(FrontText ?? string.Empty);
		writer.WriteInt32(FrontBadgeColor);
		writer.WriteString(FrontBadgeCode ?? string.Empty);
		writer.WriteByte(FrontBorderStyle);
		writer.WriteBoolean(BackEnabled);
		writer.WriteString(BackIconKey ?? string.Empty);
		writer.WriteInt32(BackArrow);
		writer.WriteString(BackText ?? string.Empty);
		writer.WriteInt32(BackBadgeColor);
		writer.WriteString(BackBadgeCode ?? string.Empty);
		writer.WriteByte(BackBorderStyle);
		writer.WriteInt32(SecondaryColorIndex);
		writer.WriteByte(PrimaryPhosphor);
		writer.WriteByte(SecondaryPhosphor);
		writer.WriteInt32(FrameColorIndex);
		writer.WriteInt32(BackPrimaryColorIndex);
		writer.WriteInt32(BackSecondaryColorIndex);
		writer.WriteByte(BackPrimaryPhosphor);
		writer.WriteByte(BackSecondaryPhosphor);
		writer.WriteByte(FrontPictureSource);
		writer.WriteInt32(FrontPictureIndex);
		writer.WriteString(FrontPictureHash ?? string.Empty);
		writer.WriteByte(BackPictureSource);
		writer.WriteInt32(BackPictureIndex);
		writer.WriteString(BackPictureHash ?? string.Empty);
		writer.WriteSingle(DecalScale > 0f ? DecalScale : 1f);
		writer.WriteByte(DecalAspect);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		FrontEnabled = reader.ReadBoolean();
		FrontIconKey = reader.ReadString() ?? string.Empty;
		FrontArrow = reader.ReadInt32();
		FrontText = reader.ReadString() ?? string.Empty;
		FrontBadgeColor = reader.ReadInt32();
		FrontBadgeCode = reader.ReadString() ?? string.Empty;
		FrontBorderStyle = reader.ReadByte();
		BackEnabled = reader.ReadBoolean();
		BackIconKey = reader.ReadString() ?? string.Empty;
		BackArrow = reader.ReadInt32();
		BackText = reader.ReadString() ?? string.Empty;
		BackBadgeColor = reader.ReadInt32();
		BackBadgeCode = reader.ReadString() ?? string.Empty;
		BackBorderStyle = reader.ReadByte();
		SecondaryColorIndex = reader.ReadInt32();
		PrimaryPhosphor = reader.ReadByte();
		SecondaryPhosphor = reader.ReadByte();
		FrameColorIndex = reader.ReadInt32();
		BackPrimaryColorIndex = reader.ReadInt32();
		BackSecondaryColorIndex = reader.ReadInt32();
		BackPrimaryPhosphor = reader.ReadByte();
		BackSecondaryPhosphor = reader.ReadByte();
		FrontPictureSource = reader.ReadByte();
		FrontPictureIndex = reader.ReadInt32();
		FrontPictureHash = reader.ReadString() ?? string.Empty;
		BackPictureSource = reader.ReadByte();
		BackPictureIndex = reader.ReadInt32();
		BackPictureHash = reader.ReadString() ?? string.Empty;
		DecalScale = reader.ReadSingle();
		DecalAspect = reader.ReadByte();
	}

	/// <inheritdoc />
	public void Process(long clientId) {
		if (!ThingLifetime.TryFindAlive(ThingId, out Structure structure)) {
			return;
		}

		SignController sign = SignageJoinStateSerializer.ResolveOrAttachSignController(structure);
		if (sign == null) {
			return;
		}

		if (NetworkManager.IsServer) {
			bool validatePictures = sign.IsPictureSign || (sign.IsBanner && HasIncomingPictureSelected());
			if ((validatePictures && !ArePictureFacesValidOnServer(sign, clientId))
				|| !SignSerialization.ApplyClientMessage(sign, this)) {
				SignSerialization.CreateMessage(sign).SendToClientId(clientId);
				return;
			}

			SignConfigMessage authoritative = SignSerialization.CreateMessage(sign);
			bool modified = !SignSerialization.MessagesEqual(this, authoritative);
			authoritative.SendAll(modified ? -1 : clientId);
			LabelSurfaceRegistry.NotifyDesignChanged(structure);
			return;
		}

		SignSerialization.ApplyMessage(sign, this);
	}

	private bool HasIncomingPictureSelected() {
		PictureSourceKind kind = PictureSanitiser.SanitizeSourceKind(FrontPictureSource);
		return kind switch {
			PictureSourceKind.CustomBlob => !string.IsNullOrEmpty(FrontPictureHash),
			PictureSourceKind.ModArtwork => !string.IsNullOrEmpty(FrontPictureHash),
			_ => FrontPictureIndex >= 0
		};
	}

	private bool ArePictureFacesValidOnServer(SignController sign, long clientId) =>
		ValidatePictureFaceOnServer(clientId, sign.FrontPicture, FrontPictureSource, FrontPictureIndex, FrontPictureHash)
		&& (!sign.IsFlagSign || ValidatePictureFaceOnServer(clientId, sign.BackPicture, BackPictureSource, BackPictureIndex, BackPictureHash));

	private static bool ValidatePictureFaceOnServer(
		long clientId,
		SignPictureFaceState current,
		byte rawSource,
		int builtinIndex,
		string hash
	) {
		PictureSourceKind kind = PictureSanitiser.SanitizeSourceKind(rawSource);
		if (kind == PictureSourceKind.ModArtwork) {
			return !string.IsNullOrEmpty(IconRegistry.SanitizeKey(hash));
		}
		if (kind != PictureSourceKind.CustomBlob) {
			return true;
		}
		if (SignSerialization.IsPictureFaceUnchanged(current, rawSource, builtinIndex, hash)) {
			return true;
		}
		if (!SignageConfig.IsConnectionAllowedToUpload(clientId)) {
			return false;
		}
		return PictureSanitiser.IsValidHash(hash)
			&& PictureCache.HasCachedBlob(hash)
			&& !PictureCache.IsCachedBlobGif(hash);
	}
}
