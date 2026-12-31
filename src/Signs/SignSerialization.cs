// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Assets.Scripts.Networking;
using Signage.Icons;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
using Stationeers.ModKit;

namespace Signage.Signs;

/// <summary>
/// Single source of truth for reading, writing, and validating <see cref="SignController"/>
/// state across XML save data, join-sync binary streams, and live network config messages.
/// </summary>
public static class SignSerialization {
	/// <summary>Maximum allowed character length for sign face text (raw Markdown).</summary>
	public const int MaxTextLength = 512;
	private const int MaxBadgeCodeLength = 64;
	private const int MaxColorIndex = 64;

	/// <summary>Minimum allowed scale multiplier for flush-mounted sign decals.</summary>
	public const float MinDecalScale = 0.25f;

	/// <summary>Maximum allowed scale multiplier for flush-mounted sign decals.</summary>
	public const float MaxDecalScale = 6.0f;

	/// <summary>Clamps a raw serialised or network sign decal scale to a safe positive range (defaulting to 1.0).</summary>
	public static float ClampDecalScale(float raw) =>
		(!float.IsNaN(raw) && !float.IsInfinity(raw) && raw > 0f)
			? UnityEngine.Mathf.Clamp(raw, MinDecalScale, MaxDecalScale)
			: 1f;

	/// <summary>Returns the fixed aspect ratio preset for <paramref name="sign"/>.</summary>
	public static SignDecalAspect SanitizeDecalAspect(SignController sign, int raw) {
		_ = raw;
		if (sign == null || !sign.IsDecal) return SignDecalAspect.Ratio1x2;
		return Enum.IsDefined(typeof(SignDecalAspect), sign.DecalAspect)
			? sign.DecalAspect
			: SignDecalAspect.Ratio1x2;
	}

	/// <summary>Returns <c>true</c> when <paramref name="face"/> contains at least one visible element.</summary>
	public static bool HasVisibleFaceContent(SignFaceState face) =>
		!string.IsNullOrWhiteSpace(face.Text)
		|| face.HasIcon
		|| face.HasLineBadge
		|| face.Arrow != ArrowDirection.None;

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
		data.DecalScale = sign.IsDecal ? ClampDecalScale(sign.DecalScale) : 1f;
		data.DecalAspect = sign.IsDecal ? (int)SanitizeDecalAspect(sign, (int)sign.DecalAspect) : -1;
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

		SignFaceState front = SanitizeFace(
			!sign.IsFlagSign || data.FrontEnabled,
			frontIconKey,
			data.FrontArrow,
			data.FrontText,
			frontBadgeColor,
			data.FrontBadgeCode,
			data.FrontBorderStyle
		);
		SignFaceState back = SanitizeFace(
			data.BackEnabled,
			backIconKey,
			data.BackArrow,
			data.BackText,
			backBadgeColor,
			data.BackBadgeCode,
			data.BackBorderStyle
		);
		if (!sign.AllowsArrows) {
			front.Arrow = ArrowDirection.None;
			back.Arrow = ArrowDirection.None;
		}
		sign.FrontFace = front;
		sign.BackFace = back;

		sign.BacklitPower.InternalBatteryCharge = ClampBatteryCharge(data.InternalBatteryCharge, sign.BacklitPower.MaxBatteryCharge);
		sign.SecondaryColorIndex = SanitizeColorIndex(data.SecondaryColorIndex, -1);
		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(data.PrimaryPhosphor);
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(data.SecondaryPhosphor);
		sign.FrameColorIndex = SanitizeColorIndex(data.FrameColorIndex, SignController.InheritColorIndex);
		sign.BackPrimaryColorIndex = SanitizeColorIndex(data.BackPrimaryColorIndex, SignController.InheritColorIndex);
		sign.BackSecondaryColorIndex = SanitizeColorIndex(data.BackSecondaryColorIndex, SignController.InheritColorIndex);
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(data.BackPrimaryPhosphor);
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(data.BackSecondaryPhosphor);

		bool allowNoPicture = sign.IsBanner;
		sign.FrontPicture = SanitizePictureFace(data.FrontPictureSource, data.FrontPictureIndex, data.FrontPictureHash, allowNoPicture);
		sign.BackPicture = SanitizePictureFace(data.BackPictureSource, data.BackPictureIndex, data.BackPictureHash, allowNoPicture);
		sign.DecalScale = sign.IsDecal ? ClampDecalScale(data.DecalScale) : 1f;
		sign.DecalAspect = SanitizeDecalAspect(sign, data.DecalAspect);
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
		writer.WriteSingle(sign.IsDecal ? ClampDecalScale(sign.DecalScale) : 1f);
		writer.WriteByte((byte)SanitizeDecalAspect(sign, (int)sign.DecalAspect));
	}

	/// <summary>
	/// Reads and validates a sign's full state from a multiplayer join-sync stream.
	/// </summary>
	public static void ReadJoinStream(SignController sign, RocketBinaryReader reader) {
		SignFaceState front = ReadFace(reader);
		if (!sign.IsFlagSign) {
			front.Enabled = true;
		}
		SignFaceState back = ReadFace(reader);
		if (!sign.AllowsArrows) {
			front.Arrow = ArrowDirection.None;
			back.Arrow = ArrowDirection.None;
		}
		sign.FrontFace = front;
		sign.BackFace = back;
		sign.BacklitPower.InternalBatteryCharge = ClampBatteryCharge(reader.ReadSingle(), sign.BacklitPower.MaxBatteryCharge);
		sign.SecondaryColorIndex = SanitizeColorIndex(reader.ReadInt32(), -1);
		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.FrameColorIndex = SanitizeColorIndex(reader.ReadInt32(), SignController.InheritColorIndex);
		sign.BackPrimaryColorIndex = SanitizeColorIndex(reader.ReadInt32(), SignController.InheritColorIndex);
		sign.BackSecondaryColorIndex = SanitizeColorIndex(reader.ReadInt32(), SignController.InheritColorIndex);
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(reader.ReadByte());
		bool allowNoPicture = sign.IsBanner;
		sign.FrontPicture = SanitizePictureFace(reader.ReadByte(), reader.ReadInt32(), reader.ReadString(), allowNoPicture);
		sign.BackPicture = SanitizePictureFace(reader.ReadByte(), reader.ReadInt32(), reader.ReadString(), allowNoPicture);
		float rawScale = reader.ReadSingle();
		byte rawAspect = reader.ReadByte();
		sign.DecalScale = sign.IsDecal ? ClampDecalScale(rawScale) : 1f;
		sign.DecalAspect = SanitizeDecalAspect(sign, rawAspect);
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
		reader.ReadSingle();
		reader.ReadByte();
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
		BackPictureHash = sign.BackPicture.ImageHash ?? string.Empty,
		DecalScale = sign.IsDecal ? ClampDecalScale(sign.DecalScale) : 1f,
		DecalAspect = (byte)SanitizeDecalAspect(sign, (int)sign.DecalAspect)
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

		if (sign.IsPictureSign || sign.IsBanner) {
			bool allowNoPicture = sign.IsBanner;
			sign.FrontPicture = SanitizePictureFace(msg.FrontPictureSource, msg.FrontPictureIndex, msg.FrontPictureHash, allowNoPicture);
			sign.BackPicture = SanitizePictureFace(msg.BackPictureSource, msg.BackPictureIndex, msg.BackPictureHash, allowNoPicture);
		}

		sign.PrimaryPhosphor = PhosphorPalette.Sanitize(msg.PrimaryPhosphor);
		sign.SecondaryPhosphor = PhosphorPalette.Sanitize(msg.SecondaryPhosphor);
		sign.FrameColorIndex = SanitizeColorIndex(msg.FrameColorIndex, SignController.InheritColorIndex);
		sign.BackPrimaryColorIndex = SanitizeColorIndex(msg.BackPrimaryColorIndex, SignController.InheritColorIndex);
		sign.BackSecondaryColorIndex = SanitizeColorIndex(msg.BackSecondaryColorIndex, SignController.InheritColorIndex);
		sign.BackPrimaryPhosphor = PhosphorPalette.Sanitize(msg.BackPrimaryPhosphor);
		sign.BackSecondaryPhosphor = PhosphorPalette.Sanitize(msg.BackSecondaryPhosphor);
		sign.DecalScale = sign.IsDecal ? ClampDecalScale(msg.DecalScale) : 1f;
		sign.DecalAspect = SanitizeDecalAspect(sign, msg.DecalAspect);
		sign.ApplyConfig(front, back, SanitizeColorIndex(msg.SecondaryColorIndex, -1), broadcast: false);
	}

	/// <summary>
	/// Applies only the UI-editable fields of a client-sent <see cref="SignConfigMessage"/> on the server,
	/// preserving all server-authoritative paint, phosphor, frame, and tape-border state.
	/// Returns <c>false</c> when the target sign type does not accept client config edits.
	/// </summary>
	public static bool ApplyClientMessage(SignController sign, SignConfigMessage msg) {
		if (sign == null || msg == null) return false;

		if (sign.IsPictureSign) {
			ApplyClientPictureMessage(sign, msg);
			return true;
		}

		if (sign.IsBanner) {
			sign.FrontPicture = SanitizePictureFace(msg.FrontPictureSource, msg.FrontPictureIndex, msg.FrontPictureHash, allowNone: true);
		}

		if (!CanClientEditFaces(sign)) {
			return false;
		}

		SignFaceState front = SanitizeClientFrontFace(sign, msg);
		if (sign.IsDecal && !HasVisibleFaceContent(front)) {
			return false;
		}
		SignFaceState back = sign.IsFlagSign
			? SanitizeFace(
				msg.BackEnabled,
				msg.BackIconKey,
				msg.BackArrow,
				msg.BackText,
				msg.BackBadgeColor,
				msg.BackBadgeCode,
				(int)sign.BackFace.BorderStyle)
			: sign.BackFace;

		sign.DecalScale = sign.IsDecal ? ClampDecalScale(msg.DecalScale) : 1f;
		sign.DecalAspect = SanitizeDecalAspect(sign, msg.DecalAspect);
		sign.ApplyConfig(front, back, sign.SecondaryColorIndex, broadcast: false);
		return true;
	}

	private static SignFaceState SanitizeClientFrontFace(SignController sign, SignConfigMessage msg) {
		int borderStyle = sign.IsDecal ? (int)SignBorderStyle.None : (int)sign.FrontFace.BorderStyle;
		return SanitizeFace(
			!sign.IsFlagSign || msg.FrontEnabled,
			msg.FrontIconKey,
			msg.FrontArrow,
			msg.FrontText,
			msg.FrontBadgeColor,
			msg.FrontBadgeCode,
			borderStyle
		);
	}

	private static void ApplyClientPictureMessage(SignController sign, SignConfigMessage msg) {
		sign.FrontPicture = SanitizePictureFace(msg.FrontPictureSource, msg.FrontPictureIndex, msg.FrontPictureHash);
		if (sign.IsFlagSign) {
			sign.BackPicture = SanitizePictureFace(msg.BackPictureSource, msg.BackPictureIndex, msg.BackPictureHash);
		}
		sign.ApplyConfig(sign.FrontFace, sign.BackFace, sign.SecondaryColorIndex, broadcast: false);
	}

	private static bool CanClientEditFaces(SignController sign) =>
		!sign.IsPictureSign;

	/// <summary>
	/// Returns <c>true</c> when an incoming picture face matches <paramref name="current"/>,
	/// allowing clients without upload permission to edit the opposite face of a Flag Picture Sign
	/// without being blocked by an existing custom blob on the untouched face.
	/// </summary>
	public static bool IsPictureFaceUnchanged(SignPictureFaceState current, byte rawSource, int builtinIndex, string rawHash) {
		PictureSourceKind kind = PictureSanitiser.SanitizeSourceKind(rawSource);
		if (kind != current.Source) return false;
		if (kind == PictureSourceKind.Builtin) {
			return current.BuiltinIndex == Math.Max(0, builtinIndex);
		}
		return Same(current.ImageHash, rawHash);
	}

	/// <summary>
	/// Returns <c>true</c> when two <see cref="SignConfigMessage"/> snapshots carry identical fields.
	/// </summary>
	public static bool MessagesEqual(SignConfigMessage a, SignConfigMessage b) =>
		FrontFaceEqual(a, b)
		&& BackFaceEqual(a, b)
		&& PaintsEqual(a, b)
		&& PicturesEqual(a, b)
		&& Math.Abs(a.DecalScale - b.DecalScale) <= 0.0001f
		&& a.DecalAspect == b.DecalAspect;

	private static bool FrontFaceEqual(SignConfigMessage a, SignConfigMessage b) =>
		a.FrontEnabled == b.FrontEnabled
		&& a.FrontArrow == b.FrontArrow
		&& a.FrontBadgeColor == b.FrontBadgeColor
		&& a.FrontBorderStyle == b.FrontBorderStyle
		&& Same(a.FrontIconKey, b.FrontIconKey)
		&& Same(a.FrontText, b.FrontText)
		&& Same(a.FrontBadgeCode, b.FrontBadgeCode);

	private static bool BackFaceEqual(SignConfigMessage a, SignConfigMessage b) =>
		a.BackEnabled == b.BackEnabled
		&& a.BackArrow == b.BackArrow
		&& a.BackBadgeColor == b.BackBadgeColor
		&& a.BackBorderStyle == b.BackBorderStyle
		&& Same(a.BackIconKey, b.BackIconKey)
		&& Same(a.BackText, b.BackText)
		&& Same(a.BackBadgeCode, b.BackBadgeCode);

	private static bool PaintsEqual(SignConfigMessage a, SignConfigMessage b) =>
		a.SecondaryColorIndex == b.SecondaryColorIndex
		&& a.PrimaryPhosphor == b.PrimaryPhosphor
		&& a.SecondaryPhosphor == b.SecondaryPhosphor
		&& a.FrameColorIndex == b.FrameColorIndex
		&& a.BackPrimaryColorIndex == b.BackPrimaryColorIndex
		&& a.BackSecondaryColorIndex == b.BackSecondaryColorIndex
		&& a.BackPrimaryPhosphor == b.BackPrimaryPhosphor
		&& a.BackSecondaryPhosphor == b.BackSecondaryPhosphor;

	private static bool PicturesEqual(SignConfigMessage a, SignConfigMessage b) =>
		a.FrontPictureSource == b.FrontPictureSource
		&& a.FrontPictureIndex == b.FrontPictureIndex
		&& Same(a.FrontPictureHash, b.FrontPictureHash)
		&& a.BackPictureSource == b.BackPictureSource
		&& a.BackPictureIndex == b.BackPictureIndex
		&& Same(a.BackPictureHash, b.BackPictureHash);

	private static bool Same(string a, string b) =>
		string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.Ordinal);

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
		BadgeColorIndex = TransitPalette.IsValid(badgeColor) ? badgeColor : -1,
		BadgeCode = ClampString(badgeCode, MaxBadgeCodeLength),
		BorderStyle = borderStyleRaw >= 0 && borderStyleRaw <= byte.MaxValue && Enum.IsDefined(typeof(SignBorderStyle), (byte)borderStyleRaw)
			? (SignBorderStyle)borderStyleRaw
			: SignBorderStyle.None
	};

	private static SignPictureFaceState SanitizePictureFace(int rawSource, int builtinIndex, string rawHash, bool allowNone = false) {
		PictureSourceKind source = PictureSanitiser.SanitizeSourceKind(rawSource);
		int index = allowNone && source == PictureSourceKind.Builtin && builtinIndex < 0
			? -1
			: Math.Max(0, builtinIndex);
		string hash = source switch {
			PictureSourceKind.CustomBlob => PictureSanitiser.IsValidHash(rawHash) ? rawHash : string.Empty,
			PictureSourceKind.ModArtwork => IconRegistry.SanitizeKey(rawHash),
			_ => string.Empty
		};
		if ((source == PictureSourceKind.CustomBlob || source == PictureSourceKind.ModArtwork) && string.IsNullOrEmpty(hash)) {
			source = PictureSourceKind.Builtin;
			if (allowNone) index = -1;
		}
		return new SignPictureFaceState {
			Source = source,
			BuiltinIndex = index,
			ImageHash = hash
		};
	}

	private static int SanitizeColorIndex(int raw, int defaultSentinel) =>
		raw >= defaultSentinel && raw <= MaxColorIndex ? raw : defaultSentinel;

	private static float ClampBatteryCharge(float raw, float max) =>
		ThingLifetime.SanitizeFloat(raw, 0f, 0f, max);

	private static string ClampString(string value, int maxLen) {
		if (string.IsNullOrEmpty(value)) return string.Empty;
		return value.Length > maxLen ? value.Substring(0, maxLen) : value;
	}
}
