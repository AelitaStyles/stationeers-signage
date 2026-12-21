// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Networking;
using Signage.Icons;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
using Stationeers.ModKit;
using UnityEngine;

namespace Signage.Signs;

/// <summary>
/// Single source of truth for reading, writing, and validating <see cref="SignController"/>
/// state across XML save data, join-sync binary streams, and live network config messages.
/// </summary>
public static class SignSerialization {
	private const int MaxTextLength = 128;
	private const int MaxBadgeCodeLength = 64;

	/// <summary>
	/// Copies a sign's state into XML save data.
	/// </summary>
	public static void WriteToSaveData(SignController sign, SignSaveData data) {
		if (sign == null || data == null) return;

		WriteFrontFaceToSaveData(sign.FrontFace, data);
		WriteBackFaceToSaveData(sign.BackFace, data);
		WriteExtrasToSaveData(sign, data);
	}

	private static void WriteFrontFaceToSaveData(SignFaceState face, SignSaveData data) {
		data.FrontEnabled = face.Enabled;
		data.FrontIconId = 0;
		data.FrontIconKey = face.IconKey ?? string.Empty;
		data.FrontArrow = (int)face.Arrow;
		data.FrontText = face.Text ?? string.Empty;
		data.FrontBadgeColor = face.BadgeColorIndex;
		data.FrontBadgeCode = face.BadgeCode ?? string.Empty;
		data.FrontBorderStyle = (int)face.BorderStyle;
	}

	private static void WriteBackFaceToSaveData(SignFaceState face, SignSaveData data) {
		data.BackEnabled = face.Enabled;
		data.BackIconId = 0;
		data.BackIconKey = face.IconKey ?? string.Empty;
		data.BackArrow = (int)face.Arrow;
		data.BackText = face.Text ?? string.Empty;
		data.BackBadgeColor = face.BadgeColorIndex;
		data.BackBadgeCode = face.BadgeCode ?? string.Empty;
		data.BackBorderStyle = (int)face.BorderStyle;
	}

	private static void WriteExtrasToSaveData(SignController sign, SignSaveData data) {
		data.InternalBatteryCharge = sign.BacklitPower.InternalBatteryCharge;
		data.SecondaryColorIndex = sign.SecondaryColorIndex;
		data.PrimaryPhosphor = (int)sign.PrimaryPhosphor;
		data.SecondaryPhosphor = (int)sign.SecondaryPhosphor;
		data.FrameColorIndex = sign.FrameColorIndex;
		data.BackPrimaryColorIndex = sign.BackPrimaryColorIndex;
		data.BackSecondaryColorIndex = sign.BackSecondaryColorIndex;
		data.BackPrimaryPhosphor = (int)sign.BackPrimaryPhosphor;
		data.BackSecondaryPhosphor = (int)sign.BackSecondaryPhosphor;

		data.FrontPictureSource = (int)sign.FrontPicture.Source;
		data.FrontPictureIndex = sign.FrontPicture.BuiltinIndex;
		data.FrontPictureHash = sign.FrontPicture.ImageHash ?? string.Empty;
		data.BackPictureSource = (int)sign.BackPicture.Source;
		data.BackPictureIndex = sign.BackPicture.BuiltinIndex;
		data.BackPictureHash = sign.BackPicture.ImageHash ?? string.Empty;
		data.BadgePaletteVersion = 1;
	}

	/// <summary>
	/// Restores a sign's state from validated XML save data.
	/// </summary>
	public static void ReadFromSaveData(SignController sign, SignSaveData data) {
		if (sign == null || data == null) return;

		int frontBadgeColor = data.BadgePaletteVersion < 1
			? TransitPalette.MigrateLegacyIndex(data.FrontBadgeColor)
			: data.FrontBadgeColor;
		int backBadgeColor = data.BadgePaletteVersion < 1
			? TransitPalette.MigrateLegacyIndex(data.BackBadgeColor)
			: data.BackBadgeColor;

		string frontIconKey = !string.IsNullOrEmpty(data.FrontIconKey)
			? data.FrontIconKey
			: IconRegistry.FromLegacyId(data.FrontIconId);
		string backIconKey = !string.IsNullOrEmpty(data.BackIconKey)
			? data.BackIconKey
			: IconRegistry.FromLegacyId(data.BackIconId);

		sign.FrontFace = SanitizeFace(
			!sign.IsFlagSign || data.FrontEnabled,
			frontIconKey,
			data.FrontArrow,
			data.FrontText,
			frontBadgeColor,
			data.FrontBadgeCode,
			data.FrontBorderStyle
		);
		sign.BackFace = SanitizeFace(
			data.BackEnabled,
			backIconKey,
			data.BackArrow,
			data.BackText,
			backBadgeColor,
			data.BackBadgeCode,
			data.BackBorderStyle
		);

		sign.BacklitPower.InternalBatteryCharge = ClampBatteryCharge(data.InternalBatteryCharge, sign.BacklitPower.MaxBatteryCharge);
		sign.SecondaryColorIndex = data.SecondaryColorIndex;
		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(data.PrimaryPhosphor);
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(data.SecondaryPhosphor);
		sign.FrameColorIndex = data.FrameColorIndex;
		sign.BackPrimaryColorIndex = data.BackPrimaryColorIndex;
		sign.BackSecondaryColorIndex = data.BackSecondaryColorIndex;
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(data.BackPrimaryPhosphor);
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(data.BackSecondaryPhosphor);

		sign.FrontPicture = new SignPictureFaceState {
			Source = PictureSanitizer.SanitizeSourceKind(data.FrontPictureSource),
			BuiltinIndex = data.FrontPictureIndex,
			ImageHash = data.FrontPictureHash ?? string.Empty
		};
		sign.BackPicture = new SignPictureFaceState {
			Source = PictureSanitizer.SanitizeSourceKind(data.BackPictureSource),
			BuiltinIndex = data.BackPictureIndex,
			ImageHash = data.BackPictureHash ?? string.Empty
		};
	}

	/// <summary>
	/// Writes a sign's full state to a multiplayer join-sync stream.
	/// </summary>
	public static void WriteJoinStream(SignController sign, RocketBinaryWriter writer) {
		WriteFace(writer, sign.FrontFace);
		WriteFace(writer, sign.BackFace);
		writer.WriteSingle(sign.BacklitPower.InternalBatteryCharge);
		writer.WriteInt32(sign.SecondaryColorIndex);
		writer.WriteByte((byte)sign.PrimaryPhosphor);
		writer.WriteByte((byte)sign.SecondaryPhosphor);
		writer.WriteInt32(sign.FrameColorIndex);
		writer.WriteInt32(sign.BackPrimaryColorIndex);
		writer.WriteInt32(sign.BackSecondaryColorIndex);
		writer.WriteByte((byte)sign.BackPrimaryPhosphor);
		writer.WriteByte((byte)sign.BackSecondaryPhosphor);
		writer.WriteByte((byte)sign.FrontPicture.Source);
		writer.WriteInt32(sign.FrontPicture.BuiltinIndex);
		writer.WriteString(sign.FrontPicture.ImageHash ?? string.Empty);
		writer.WriteByte((byte)sign.BackPicture.Source);
		writer.WriteInt32(sign.BackPicture.BuiltinIndex);
		writer.WriteString(sign.BackPicture.ImageHash ?? string.Empty);
	}

	/// <summary>
	/// Reads and validates a sign's full state from a multiplayer join-sync stream.
	/// </summary>
	public static void ReadJoinStream(SignController sign, RocketBinaryReader reader) {
		SignFaceState front = ReadFace(reader);
		if (!sign.IsFlagSign) {
			front.Enabled = true;
		}
		sign.FrontFace = front;
		sign.BackFace = ReadFace(reader);
		sign.BacklitPower.InternalBatteryCharge = ClampBatteryCharge(reader.ReadSingle(), sign.BacklitPower.MaxBatteryCharge);
		sign.SecondaryColorIndex = reader.ReadInt32();
		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.FrameColorIndex = reader.ReadInt32();
		sign.BackPrimaryColorIndex = reader.ReadInt32();
		sign.BackSecondaryColorIndex = reader.ReadInt32();
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.FrontPicture = new SignPictureFaceState {
			Source = PictureSanitizer.SanitizeSourceKind(reader.ReadByte()),
			BuiltinIndex = reader.ReadInt32(),
			ImageHash = reader.ReadString() ?? string.Empty
		};
		sign.BackPicture = new SignPictureFaceState {
			Source = PictureSanitizer.SanitizeSourceKind(reader.ReadByte()),
			BuiltinIndex = reader.ReadInt32(),
			ImageHash = reader.ReadString() ?? string.Empty
		};
	}

	/// <summary>
	/// Consumes a sign join-sync payload from <paramref name="reader"/> without applying it,
	/// preventing stream desynchronisation if a target controller could not be attached.
	/// </summary>
	public static void SkipJoinStream(RocketBinaryReader reader) {
		ReadFace(reader);
		ReadFace(reader);
		reader.ReadSingle();
		reader.ReadInt32();
		reader.ReadByte();
		reader.ReadByte();
		reader.ReadInt32();
		reader.ReadInt32();
		reader.ReadInt32();
		reader.ReadByte();
		reader.ReadByte();
		reader.ReadByte();
		reader.ReadInt32();
		reader.ReadString();
		reader.ReadByte();
		reader.ReadInt32();
		reader.ReadString();
	}

	/// <summary>
	/// Builds a network message snapshot from a sign's current state.
	/// </summary>
	public static SignConfigMessage CreateMessage(SignController sign) => new() {
		ThingId = sign.OwnerStructure.ReferenceId,
		FrontEnabled = sign.FrontFace.Enabled,
		FrontIconKey = sign.FrontFace.IconKey ?? string.Empty,
		FrontArrow = (int)sign.FrontFace.Arrow,
		FrontText = sign.FrontFace.Text ?? string.Empty,
		FrontBadgeColor = sign.FrontFace.BadgeColorIndex,
		FrontBadgeCode = sign.FrontFace.BadgeCode ?? string.Empty,
		FrontBorderStyle = (byte)sign.FrontFace.BorderStyle,
		BackEnabled = sign.BackFace.Enabled,
		BackIconKey = sign.BackFace.IconKey ?? string.Empty,
		BackArrow = (int)sign.BackFace.Arrow,
		BackText = sign.BackFace.Text ?? string.Empty,
		BackBadgeColor = sign.BackFace.BadgeColorIndex,
		BackBadgeCode = sign.BackFace.BadgeCode ?? string.Empty,
		BackBorderStyle = (byte)sign.BackFace.BorderStyle,
		SecondaryColorIndex = sign.SecondaryColorIndex,
		PrimaryPhosphor = (byte)sign.PrimaryPhosphor,
		SecondaryPhosphor = (byte)sign.SecondaryPhosphor,
		FrameColorIndex = sign.FrameColorIndex,
		BackPrimaryColorIndex = sign.BackPrimaryColorIndex,
		BackSecondaryColorIndex = sign.BackSecondaryColorIndex,
		BackPrimaryPhosphor = (byte)sign.BackPrimaryPhosphor,
		BackSecondaryPhosphor = (byte)sign.BackSecondaryPhosphor,
		FrontPictureSource = (byte)sign.FrontPicture.Source,
		FrontPictureIndex = sign.FrontPicture.BuiltinIndex,
		FrontPictureHash = sign.FrontPicture.ImageHash ?? string.Empty,
		BackPictureSource = (byte)sign.BackPicture.Source,
		BackPictureIndex = sign.BackPicture.BuiltinIndex,
		BackPictureHash = sign.BackPicture.ImageHash ?? string.Empty
	};

	/// <summary>
	/// Applies a validated network config message to a live sign.
	/// </summary>
	public static void ApplyMessage(SignController sign, SignConfigMessage msg) {
		SignFaceState front = SanitizeFace(
			!sign.IsFlagSign || msg.FrontEnabled,
			msg.FrontIconKey,
			msg.FrontArrow,
			msg.FrontText,
			msg.FrontBadgeColor,
			msg.FrontBadgeCode,
			msg.FrontBorderStyle
		);
		SignFaceState back = SanitizeFace(
			msg.BackEnabled,
			msg.BackIconKey,
			msg.BackArrow,
			msg.BackText,
			msg.BackBadgeColor,
			msg.BackBadgeCode,
			msg.BackBorderStyle
		);

		if (sign.IsPictureSign) {
			sign.FrontPicture = new SignPictureFaceState {
				Source = PictureSanitizer.SanitizeSourceKind(msg.FrontPictureSource),
				BuiltinIndex = msg.FrontPictureIndex,
				ImageHash = msg.FrontPictureHash ?? string.Empty
			};
			sign.BackPicture = new SignPictureFaceState {
				Source = PictureSanitizer.SanitizeSourceKind(msg.BackPictureSource),
				BuiltinIndex = msg.BackPictureIndex,
				ImageHash = msg.BackPictureHash ?? string.Empty
			};
		}

		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(msg.PrimaryPhosphor);
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(msg.SecondaryPhosphor);
		sign.FrameColorIndex = msg.FrameColorIndex;
		sign.BackPrimaryColorIndex = msg.BackPrimaryColorIndex;
		sign.BackSecondaryColorIndex = msg.BackSecondaryColorIndex;
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(msg.BackPrimaryPhosphor);
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(msg.BackSecondaryPhosphor);
		sign.ApplyConfig(front, back, msg.SecondaryColorIndex, broadcast: false);
	}

	private static void WriteFace(RocketBinaryWriter writer, SignFaceState face) {
		writer.WriteBoolean(face.Enabled);
		writer.WriteString(face.IconKey ?? string.Empty);
		writer.WriteInt32((int)face.Arrow);
		writer.WriteString(face.Text ?? string.Empty);
		writer.WriteInt32(face.BadgeColorIndex);
		writer.WriteString(face.BadgeCode ?? string.Empty);
		writer.WriteByte((byte)face.BorderStyle);
	}

	private static SignFaceState ReadFace(RocketBinaryReader reader) => SanitizeFace(
		reader.ReadBoolean(),
		reader.ReadString(),
		reader.ReadInt32(),
		reader.ReadString(),
		reader.ReadInt32(),
		reader.ReadString(),
		reader.ReadByte()
	);

	private static SignFaceState SanitizeFace(bool enabled, string iconKey, int arrow, string text, int badgeColor, string badgeCode, int borderStyleRaw) => new() {
		Enabled = enabled,
		IconKey = IconRegistry.SanitizeKey(iconKey),
		Arrow = Enum.IsDefined(typeof(ArrowDirection), arrow) ? (ArrowDirection)arrow : ArrowDirection.None,
		Text = ClampString(text, MaxTextLength),
		BadgeColorIndex = badgeColor,
		BadgeCode = ClampString(badgeCode, MaxBadgeCodeLength),
		BorderStyle = borderStyleRaw >= 0 && borderStyleRaw <= byte.MaxValue && Enum.IsDefined(typeof(SignBorderStyle), (byte)borderStyleRaw)
			? (SignBorderStyle)borderStyleRaw
			: SignBorderStyle.None
	};

	private static float ClampBatteryCharge(float raw, float max) =>
		ThingLifetime.SanitizeFloat(raw, 0f, 0f, max);

	private static string ClampString(string value, int maxLen) {
		if (string.IsNullOrEmpty(value)) return string.Empty;
		return value.Length > maxLen ? value.Substring(0, maxLen) : value;
	}
}
