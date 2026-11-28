using System;
using Assets.Scripts.Networking;
using Signage.Icons;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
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

		data.FrontEnabled = sign.FrontFace.Enabled;
		data.FrontIconId = (int)sign.FrontFace.Icon;
		data.FrontArrow = (int)sign.FrontFace.Arrow;
		data.FrontText = sign.FrontFace.Text ?? string.Empty;
		data.FrontBadgeColor = sign.FrontFace.BadgeColorIndex;
		data.FrontBadgeCode = sign.FrontFace.BadgeCode ?? string.Empty;

		data.BackEnabled = sign.BackFace.Enabled;
		data.BackIconId = (int)sign.BackFace.Icon;
		data.BackArrow = (int)sign.BackFace.Arrow;
		data.BackText = sign.BackFace.Text ?? string.Empty;
		data.BackBadgeColor = sign.BackFace.BadgeColorIndex;
		data.BackBadgeCode = sign.BackFace.BadgeCode ?? string.Empty;

		data.InternalBatteryCharge = sign.BacklitPower.InternalBatteryCharge;
		data.SecondaryColorIndex = sign.SecondaryColorIndex;
		data.PrimaryPhosphor = (int)sign.PrimaryPhosphor;
		data.SecondaryPhosphor = (int)sign.SecondaryPhosphor;

		data.FrontPictureSource = (int)sign.FrontPicture.Source;
		data.FrontPictureIndex = sign.FrontPicture.BuiltinIndex;
		data.FrontPictureHash = sign.FrontPicture.ImageHash ?? string.Empty;
		data.BackPictureSource = (int)sign.BackPicture.Source;
		data.BackPictureIndex = sign.BackPicture.BuiltinIndex;
		data.BackPictureHash = sign.BackPicture.ImageHash ?? string.Empty;
	}

	/// <summary>
	/// Restores a sign's state from validated XML save data.
	/// </summary>
	public static void ReadFromSaveData(SignController sign, SignSaveData data) {
		if (sign == null || data == null) return;

		sign.FrontFace = SanitizeFace(
			!sign.IsFlagSign || data.FrontEnabled,
			data.FrontIconId,
			data.FrontArrow,
			data.FrontText,
			data.FrontBadgeColor,
			data.FrontBadgeCode
		);
		sign.BackFace = SanitizeFace(
			data.BackEnabled,
			data.BackIconId,
			data.BackArrow,
			data.BackText,
			data.BackBadgeColor,
			data.BackBadgeCode
		);

		sign.BacklitPower.InternalBatteryCharge = ClampBatteryCharge(data.InternalBatteryCharge, sign.BacklitPower.MaxBatteryCharge);
		sign.SecondaryColorIndex = data.SecondaryColorIndex;
		sign.PrimaryPhosphor = SanitizePhosphor(data.PrimaryPhosphor);
		sign.SecondaryPhosphor = SanitizePhosphor(data.SecondaryPhosphor);

		sign.FrontPicture = new SignPictureFaceState {
			Source = SanitizePictureSource(data.FrontPictureSource),
			BuiltinIndex = data.FrontPictureIndex,
			ImageHash = data.FrontPictureHash ?? string.Empty
		};
		sign.BackPicture = new SignPictureFaceState {
			Source = SanitizePictureSource(data.BackPictureSource),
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
		sign.PrimaryPhosphor = SanitizePhosphor(reader.ReadByte());
		sign.SecondaryPhosphor = SanitizePhosphor(reader.ReadByte());
		sign.FrontPicture = new SignPictureFaceState {
			Source = SanitizePictureSource(reader.ReadByte()),
			BuiltinIndex = reader.ReadInt32(),
			ImageHash = reader.ReadString() ?? string.Empty
		};
		sign.BackPicture = new SignPictureFaceState {
			Source = SanitizePictureSource(reader.ReadByte()),
			BuiltinIndex = reader.ReadInt32(),
			ImageHash = reader.ReadString() ?? string.Empty
		};
	}

	/// <summary>
	/// Builds a network message snapshot from a sign's current state.
	/// </summary>
	public static SignConfigMessage CreateMessage(SignController sign) => new() {
		ThingId = sign.Owner.ReferenceId,
		FrontEnabled = sign.FrontFace.Enabled,
		FrontIconId = (int)sign.FrontFace.Icon,
		FrontArrow = (int)sign.FrontFace.Arrow,
		FrontText = sign.FrontFace.Text ?? string.Empty,
		FrontBadgeColor = sign.FrontFace.BadgeColorIndex,
		FrontBadgeCode = sign.FrontFace.BadgeCode ?? string.Empty,
		BackEnabled = sign.BackFace.Enabled,
		BackIconId = (int)sign.BackFace.Icon,
		BackArrow = (int)sign.BackFace.Arrow,
		BackText = sign.BackFace.Text ?? string.Empty,
		BackBadgeColor = sign.BackFace.BadgeColorIndex,
		BackBadgeCode = sign.BackFace.BadgeCode ?? string.Empty,
		SecondaryColorIndex = sign.SecondaryColorIndex,
		PrimaryPhosphor = (byte)sign.PrimaryPhosphor,
		SecondaryPhosphor = (byte)sign.SecondaryPhosphor,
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
			msg.FrontIconId,
			msg.FrontArrow,
			msg.FrontText,
			msg.FrontBadgeColor,
			msg.FrontBadgeCode
		);
		SignFaceState back = SanitizeFace(
			msg.BackEnabled,
			msg.BackIconId,
			msg.BackArrow,
			msg.BackText,
			msg.BackBadgeColor,
			msg.BackBadgeCode
		);

		if (sign.IsPictureSign) {
			sign.FrontPicture = new SignPictureFaceState {
				Source = SanitizePictureSource(msg.FrontPictureSource),
				BuiltinIndex = msg.FrontPictureIndex,
				ImageHash = msg.FrontPictureHash ?? string.Empty
			};
			sign.BackPicture = new SignPictureFaceState {
				Source = SanitizePictureSource(msg.BackPictureSource),
				BuiltinIndex = msg.BackPictureIndex,
				ImageHash = msg.BackPictureHash ?? string.Empty
			};
		}

		sign.PrimaryPhosphor = SanitizePhosphor(msg.PrimaryPhosphor);
		sign.SecondaryPhosphor = SanitizePhosphor(msg.SecondaryPhosphor);
		sign.ApplyConfig(front, back, msg.SecondaryColorIndex, broadcast: false);
	}

	private static void WriteFace(RocketBinaryWriter writer, SignFaceState face) {
		writer.WriteBoolean(face.Enabled);
		writer.WriteInt32((int)face.Icon);
		writer.WriteInt32((int)face.Arrow);
		writer.WriteString(face.Text ?? string.Empty);
		writer.WriteInt32(face.BadgeColorIndex);
		writer.WriteString(face.BadgeCode ?? string.Empty);
	}

	private static SignFaceState ReadFace(RocketBinaryReader reader) => SanitizeFace(
		reader.ReadBoolean(),
		reader.ReadInt32(),
		reader.ReadInt32(),
		reader.ReadString(),
		reader.ReadInt32(),
		reader.ReadString()
	);

	private static SignFaceState SanitizeFace(bool enabled, int iconId, int arrow, string text, int badgeColor, string badgeCode) => new() {
		Enabled = enabled,
		Icon = Enum.IsDefined(typeof(SignIconId), iconId) ? (SignIconId)iconId : SignIconId.None,
		Arrow = Enum.IsDefined(typeof(ArrowDirection), arrow) ? (ArrowDirection)arrow : ArrowDirection.None,
		Text = ClampString(text, MaxTextLength),
		BadgeColorIndex = badgeColor,
		BadgeCode = ClampString(badgeCode, MaxBadgeCodeLength)
	};

	private static PhosphorColorId SanitizePhosphor(int raw) =>
		raw >= 0 && raw <= byte.MaxValue && Enum.IsDefined(typeof(PhosphorColorId), (byte)raw)
			? (PhosphorColorId)raw
			: PhosphorColorId.None;

	private static PictureSourceKind SanitizePictureSource(int raw) =>
		raw >= 0 && raw <= byte.MaxValue && Enum.IsDefined(typeof(PictureSourceKind), (byte)raw)
			? (PictureSourceKind)raw
			: PictureSourceKind.Builtin;

	private static float ClampBatteryCharge(float raw, float max) =>
		(float.IsNaN(raw) || float.IsInfinity(raw)) ? 0f : Mathf.Clamp(raw, 0f, max);

	private static string ClampString(string value, int maxLen) {
		if (string.IsNullOrEmpty(value)) return string.Empty;
		return value.Length > maxLen ? value.Substring(0, maxLen) : value;
	}
}
