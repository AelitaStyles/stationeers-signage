// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.IO;
using Assets.Scripts.Networking;
using Signage.Icons;
using Signage.Networking.Messages;
using Signage.Paint;
using Signage.Pictures;
using Signage.Signs;
using Xunit;

namespace Signage.Tests;

public sealed class SignSerializationTests {
	private static SignController CreateSampleSign(bool isFlag = true, bool isPicture = true) {
		SignController sign = new() {
			MountMode = isFlag ? SignMountMode.Flag : SignMountMode.Flat,
			LayoutMode = isPicture ? SignLayoutMode.Picture2x1 : SignLayoutMode.Station2x1,
			OwnerStructure = { ReferenceId = 424242L },
			FrontFace = new SignFaceState {
				Enabled = true,
				IconKey = IconRegistry.CircleKey,
				Arrow = ArrowDirection.UpRight,
				Text = "HYDRO-01",
				BadgeColorIndex = 4,
				BadgeCode = "L1|CENTRAL",
				BorderStyle = SignBorderStyle.Hazard
			},
			BackFace = new SignFaceState {
				Enabled = false,
				IconKey = IconRegistry.ToKey(SignIconId.Airlock),
				Arrow = ArrowDirection.DownLeft,
				Text = "AIRLOCK B",
				BadgeColorIndex = 2,
				BadgeCode = "A2",
				BorderStyle = SignBorderStyle.Solid
			},
			SecondaryColorIndex = 5,
			PrimaryPhosphor = PhosphorColorId.Green,
			SecondaryPhosphor = PhosphorColorId.Amber,
			FrameColorIndex = 1,
			BackPrimaryColorIndex = 4,
			BackSecondaryColorIndex = 6,
			BackPrimaryPhosphor = PhosphorColorId.Blue,
			BackSecondaryPhosphor = PhosphorColorId.None,
			FrontPicture = new SignPictureFaceState {
				Source = PictureSourceKind.CustomBlob,
				BuiltinIndex = 3,
				ImageHash = new string('a', 64)
			},
			BackPicture = new SignPictureFaceState {
				Source = PictureSourceKind.Builtin,
				BuiltinIndex = 7,
				ImageHash = string.Empty
			}
		};
		sign.BacklitPower.InternalBatteryCharge = 1234.5f;
		return sign;
	}

	[Fact]
	public void SaveData_RoundTrip_PreservesFullStateAndSetsPaletteVersion() {
		SignController source = CreateSampleSign(isFlag: true, isPicture: true);
		SignSaveData data = new();

		SignSerialization.WriteToSaveData(source, data);

		Assert.Equal(1, data.BadgePaletteVersion);

		SignController restored = new() { MountMode = SignMountMode.Flag, LayoutMode = SignLayoutMode.Picture2x1 };
		SignSerialization.ReadFromSaveData(restored, data);

		Assert.Equal(source.FrontFace, restored.FrontFace);
		Assert.Equal(source.BackFace, restored.BackFace);
		Assert.Equal(source.BacklitPower.InternalBatteryCharge, restored.BacklitPower.InternalBatteryCharge);
		Assert.Equal(source.SecondaryColorIndex, restored.SecondaryColorIndex);
		Assert.Equal(source.PrimaryPhosphor, restored.PrimaryPhosphor);
		Assert.Equal(source.SecondaryPhosphor, restored.SecondaryPhosphor);
		Assert.Equal(source.FrameColorIndex, restored.FrameColorIndex);
		Assert.Equal(source.BackPrimaryColorIndex, restored.BackPrimaryColorIndex);
		Assert.Equal(source.BackSecondaryColorIndex, restored.BackSecondaryColorIndex);
		Assert.Equal(source.BackPrimaryPhosphor, restored.BackPrimaryPhosphor);
		Assert.Equal(source.BackSecondaryPhosphor, restored.BackSecondaryPhosphor);
		Assert.Equal(source.FrontPicture, restored.FrontPicture);
		Assert.Equal(source.BackPicture, restored.BackPicture);
	}

	[Theory]
	[InlineData(0, 4)]   // Red -> Red
	[InlineData(1, 3)]   // Orange -> Orange
	[InlineData(2, 5)]   // Yellow -> Yellow
	[InlineData(3, 2)]   // Green -> Green
	[InlineData(4, 0)]   // Cyan -> Blue
	[InlineData(5, 0)]   // Blue -> Blue
	[InlineData(6, 0)]   // Indigo -> Blue
	[InlineData(7, 11)]  // Purple -> Purple
	[InlineData(8, 10)]  // Pink -> Pink
	[InlineData(9, 8)]   // Brown -> Brown
	[InlineData(10, 1)]  // Grey -> Gray
	[InlineData(11, 6)]  // White -> White
	[InlineData(-1, -1)]
	[InlineData(12, -1)]
	[InlineData(999, -1)]
	[InlineData(int.MinValue, -1)]
	public void TransitPalette_MigrateLegacyIndex_MapsV100Indices(int legacyIndex, int expectedVanilla) {
		Assert.Equal(expectedVanilla, TransitPalette.MigrateLegacyIndex(legacyIndex));
	}

	[Fact]
	public void ReadFromSaveData_V1Save_MigratesLegacyIconIdsAndPreservesCustomKeys() {
		SignSaveData legacy = new() {
			BadgePaletteVersion = 1,
			FrontIconId = (int)SignIconId.Airlock,
			BackIconKey = "mymod:reactor",
			FrontPictureSource = (int)PictureSourceKind.ModArtwork,
			FrontPictureHash = "mymod:poster"
		};
		SignController sign = new() { MountMode = SignMountMode.Flag, LayoutMode = SignLayoutMode.Picture2x1 };

		SignSerialization.ReadFromSaveData(sign, legacy);

		Assert.Equal("signage:Airlock", sign.FrontFace.IconKey);
		Assert.Equal("mymod:reactor", sign.BackFace.IconKey);
		Assert.Equal(PictureSourceKind.ModArtwork, sign.FrontPicture.Source);
		Assert.Equal("mymod:poster", sign.FrontPicture.ImageHash);

		SignSaveData rewritten = new();
		SignSerialization.WriteToSaveData(sign, rewritten);
		Assert.Equal(0, rewritten.FrontIconId);
		Assert.Equal("signage:Airlock", rewritten.FrontIconKey);
		Assert.Equal("mymod:reactor", rewritten.BackIconKey);
	}

	[Fact]
	public void ReadFromSaveData_V100Save_MigratesLegacyBadgeColours() {
		SignSaveData legacy = new() {
			BadgePaletteVersion = 0,
			FrontBadgeColor = 0, // v1.0.0 Red -> vanilla Red (4)
			BackBadgeColor = 10  // v1.0.0 Grey -> vanilla Gray (1)
		};
		SignController sign = new();

		SignSerialization.ReadFromSaveData(sign, legacy);

		Assert.Equal(4, sign.FrontFace.BadgeColorIndex);
		Assert.Equal(1, sign.BackFace.BadgeColorIndex);
	}

	[Fact]
	public void ReadFromSaveData_V1Save_DoesNotRemapBadgeColours() {
		SignSaveData modern = new() {
			BadgePaletteVersion = 1,
			FrontBadgeColor = 0, // vanilla Blue stays 0
			BackBadgeColor = 10  // vanilla Pink stays 10
		};
		SignController sign = new();

		SignSerialization.ReadFromSaveData(sign, modern);

		Assert.Equal(0, sign.FrontFace.BadgeColorIndex);
		Assert.Equal(10, sign.BackFace.BadgeColorIndex);
		Assert.Equal(SignController.InheritColorIndex, sign.FrameColorIndex);
		Assert.Equal(SignController.InheritColorIndex, sign.BackPrimaryColorIndex);
		Assert.Equal(SignController.InheritColorIndex, sign.BackSecondaryColorIndex);
	}

	[Fact]
	public void ReadFromSaveData_ClampsStringsEnumsPhosphorsAndBattery() {
		SignSaveData malformed = new() {
			BadgePaletteVersion = 1,
			FrontEnabled = false,
			FrontIconId = 99999,
			FrontArrow = -42,
			FrontText = new string('X', 200),
			FrontBadgeCode = new string('B', 100),
			FrontBorderStyle = 300,
			BackIconId = -1,
			BackArrow = 99,
			BackText = null,
			BackBadgeCode = null,
			BackBorderStyle = -5,
			InternalBatteryCharge = 999_999f,
			PrimaryPhosphor = 250,
			SecondaryPhosphor = -3,
			FrontPictureSource = 99,
			BackPictureSource = -1,
			FrontPictureHash = null,
			BackPictureHash = null
		};

		SignController flatSign = new() { MountMode = SignMountMode.Flat };
		SignSerialization.ReadFromSaveData(flatSign, malformed);

		Assert.True(flatSign.FrontFace.Enabled); // Non-flag signs force front enabled
		Assert.Equal(string.Empty, flatSign.FrontFace.IconKey);
		Assert.Equal(ArrowDirection.None, flatSign.FrontFace.Arrow);
		Assert.Equal(128, flatSign.FrontFace.Text.Length);
		Assert.Equal(64, flatSign.FrontFace.BadgeCode.Length);
		Assert.Equal(SignBorderStyle.None, flatSign.FrontFace.BorderStyle);

		Assert.Equal(string.Empty, flatSign.BackFace.IconKey);
		Assert.Equal(ArrowDirection.None, flatSign.BackFace.Arrow);
		Assert.Equal(string.Empty, flatSign.BackFace.Text);
		Assert.Equal(string.Empty, flatSign.BackFace.BadgeCode);
		Assert.Equal(SignBorderStyle.None, flatSign.BackFace.BorderStyle);

		Assert.Equal(flatSign.BacklitPower.MaxBatteryCharge, flatSign.BacklitPower.InternalBatteryCharge);
		Assert.Equal(PhosphorColorId.None, flatSign.PrimaryPhosphor);
		Assert.Equal(PhosphorColorId.None, flatSign.SecondaryPhosphor);
		Assert.Equal(PictureSourceKind.Builtin, flatSign.FrontPicture.Source);
		Assert.Equal(PictureSourceKind.Builtin, flatSign.BackPicture.Source);
		Assert.Equal(string.Empty, flatSign.FrontPicture.ImageHash);
		Assert.Equal(string.Empty, flatSign.BackPicture.ImageHash);
	}

	[Theory]
	[InlineData(float.NaN, 0f)]
	[InlineData(float.PositiveInfinity, 0f)]
	[InlineData(float.NegativeInfinity, 0f)]
	[InlineData(-50f, 0f)]
	[InlineData(5000f, 3600f)]
	[InlineData(1800f, 1800f)]
	public void ReadFromSaveData_ClampsBatteryEdgeValues(float rawCharge, float expectedCharge) {
		SignSaveData data = new() { InternalBatteryCharge = rawCharge, BadgePaletteVersion = 1 };
		SignController sign = new();

		SignSerialization.ReadFromSaveData(sign, data);

		Assert.Equal(expectedCharge, sign.BacklitPower.InternalBatteryCharge);
	}

	[Fact]
	public void JoinStream_WriteReadAndSkip_PreserveExactAlignment() {
		SignController first = CreateSampleSign(isFlag: true, isPicture: true);
		SignController second = CreateSampleSign(isFlag: false, isPicture: true);
		second.FrontFace.Text = "SECOND SIGN";
		second.FrontFace.Enabled = false;
		second.PrimaryPhosphor = PhosphorColorId.Blue;
		second.BacklitPower.InternalBatteryCharge = 42f;

		using MemoryStream ms = new();
		using (RocketBinaryWriter writer = new(ms)) {
			SignSerialization.WriteJoinStream(first, writer);
			SignSerialization.WriteJoinStream(second, writer);
		}

		// Read both sequentially
		ms.Position = 0;
		using (RocketBinaryReader reader = new(ms)) {
			SignController readFirst = new() { MountMode = SignMountMode.Flag };
			SignController readSecond = new() { MountMode = SignMountMode.Flat };
			SignSerialization.ReadJoinStream(readFirst, reader);
			SignSerialization.ReadJoinStream(readSecond, reader);

			Assert.Equal(first.FrontFace, readFirst.FrontFace);
			Assert.Equal(first.BackFace, readFirst.BackFace);
			Assert.Equal(first.FrontPicture, readFirst.FrontPicture);
			Assert.Equal(first.FrameColorIndex, readFirst.FrameColorIndex);
			Assert.Equal(first.BackPrimaryColorIndex, readFirst.BackPrimaryColorIndex);
			Assert.Equal(first.BackSecondaryColorIndex, readFirst.BackSecondaryColorIndex);
			Assert.Equal(first.BackPrimaryPhosphor, readFirst.BackPrimaryPhosphor);
			Assert.Equal(first.BackSecondaryPhosphor, readFirst.BackSecondaryPhosphor);
			Assert.Equal("SECOND SIGN", readSecond.FrontFace.Text);
			Assert.True(readSecond.FrontFace.Enabled); // Flat sign forces front enabled
			Assert.Equal(PhosphorColorId.Blue, readSecond.PrimaryPhosphor);
			Assert.Equal(42f, readSecond.BacklitPower.InternalBatteryCharge);
			Assert.Equal(ms.Length, ms.Position);
		}

		// Skip first, then read second
		ms.Position = 0;
		using (RocketBinaryReader reader = new(ms)) {
			SignSerialization.SkipJoinStream(reader);
			SignController readSecond = new() { MountMode = SignMountMode.Flat };
			SignSerialization.ReadJoinStream(readSecond, reader);

			Assert.Equal("SECOND SIGN", readSecond.FrontFace.Text);
			Assert.Equal(PhosphorColorId.Blue, readSecond.PrimaryPhosphor);
			Assert.Equal(ms.Length, ms.Position);
		}
	}

	[Fact]
	public void Message_CreateAndApply_RoundTripsAndRespectsIsPictureSign() {
		SignController source = CreateSampleSign(isFlag: true, isPicture: true);
		SignConfigMessage msg = SignSerialization.CreateMessage(source);

		Assert.Equal(424242L, msg.ThingId);

		SignController pictureTarget = new() { MountMode = SignMountMode.Flag, LayoutMode = SignLayoutMode.Picture2x1 };
		SignSerialization.ApplyMessage(pictureTarget, msg);

		Assert.Equal(source.FrontFace, pictureTarget.FrontFace);
		Assert.Equal(source.BackFace, pictureTarget.BackFace);
		Assert.Equal(source.FrontPicture, pictureTarget.FrontPicture);
		Assert.Equal(source.BackPicture, pictureTarget.BackPicture);
		Assert.Equal(source.PrimaryPhosphor, pictureTarget.PrimaryPhosphor);
		Assert.Equal(source.SecondaryPhosphor, pictureTarget.SecondaryPhosphor);
		Assert.Equal(source.FrameColorIndex, pictureTarget.FrameColorIndex);
		Assert.Equal(source.BackPrimaryColorIndex, pictureTarget.BackPrimaryColorIndex);
		Assert.Equal(source.BackSecondaryColorIndex, pictureTarget.BackSecondaryColorIndex);
		Assert.Equal(source.BackPrimaryPhosphor, pictureTarget.BackPrimaryPhosphor);
		Assert.Equal(source.BackSecondaryPhosphor, pictureTarget.BackSecondaryPhosphor);
		Assert.False(pictureTarget.LastBroadcastFlag);

		// Non-picture sign should ignore picture fields in the message
		SignController textTarget = new() { MountMode = SignMountMode.Flag, LayoutMode = SignLayoutMode.Text2x1 };
		SignSerialization.ApplyMessage(textTarget, msg);

		Assert.Equal(SignPictureFaceState.Default, textTarget.FrontPicture);
		Assert.Equal(SignPictureFaceState.Default, textTarget.BackPicture);
	}

	[Fact]
	public void SaveData_NullArguments_DoNotThrow() {
		System.Exception ex = Record.Exception(() => {
			SignSerialization.WriteToSaveData(null, new SignSaveData());
			SignSerialization.WriteToSaveData(new SignController(), null);
			SignSerialization.ReadFromSaveData(null, new SignSaveData());
			SignSerialization.ReadFromSaveData(new SignController(), null);
		});
		Assert.Null(ex);
	}

	[Theory]
	[InlineData("L1", "NORTH", "L1|NORTH", "L1", "NORTH")]
	[InlineData("", "NORTH", "NORTH", "", "NORTH")]
	[InlineData("L1", "", "L1|", "L1", "")]
	[InlineData("", "", "", "", "")]
	[InlineData("A|B", "C|D", "AB|CD", "AB", "CD")]
	public void StationBadgeCode_PackAndSplit_RoundTrips(
		string circleIn,
		string labelIn,
		string expectedPacked,
		string expectedCircle,
		string expectedLabel
	) {
		string packed = SignFaceState.PackStationBadgeCode(circleIn, labelIn);
		Assert.Equal(expectedPacked, packed);

		SignFaceState.SplitStationBadgeCode(packed, out string circleOut, out string labelOut);
		Assert.Equal(expectedCircle, circleOut);
		Assert.Equal(expectedLabel, labelOut);
	}

	[Theory]
	[InlineData(ArrowDirection.Left, ArrowDirection.Right)]
	[InlineData(ArrowDirection.Right, ArrowDirection.Left)]
	[InlineData(ArrowDirection.UpLeft, ArrowDirection.UpRight)]
	[InlineData(ArrowDirection.UpRight, ArrowDirection.UpLeft)]
	[InlineData(ArrowDirection.DownLeft, ArrowDirection.DownRight)]
	[InlineData(ArrowDirection.DownRight, ArrowDirection.DownLeft)]
	[InlineData(ArrowDirection.Up, ArrowDirection.Up)]
	[InlineData(ArrowDirection.Down, ArrowDirection.Down)]
	[InlineData(ArrowDirection.None, ArrowDirection.None)]
	public void SignFaceState_Mirrored_FlipsHorizontalArrowsOnly(ArrowDirection input, ArrowDirection expected) {
		SignFaceState face = SignFaceState.Blank;
		face.Arrow = input;
		face.Text = "EXIT";

		SignFaceState mirrored = face.Mirrored();

		Assert.Equal(expected, mirrored.Arrow);
		Assert.Equal("EXIT", mirrored.Text);
	}

	[Fact]
	public void ReadFromSaveDataAndApplyMessage_SanitiseOutOfRangeColorIndices() {
		SignSaveData badSave = new() {
			BadgePaletteVersion = 1,
			SecondaryColorIndex = 9999,
			FrameColorIndex = -50,
			BackPrimaryColorIndex = 500,
			BackSecondaryColorIndex = -99
		};
		SignController fromSave = new() { MountMode = SignMountMode.Flag };
		SignSerialization.ReadFromSaveData(fromSave, badSave);

		Assert.Equal(-1, fromSave.SecondaryColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromSave.FrameColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromSave.BackPrimaryColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromSave.BackSecondaryColorIndex);

		SignConfigMessage badMsg = new() {
			SecondaryColorIndex = -2,
			FrameColorIndex = 99999,
			BackPrimaryColorIndex = 99999,
			BackSecondaryColorIndex = -10
		};
		SignController fromMsg = new() { MountMode = SignMountMode.Flag };
		SignSerialization.ApplyMessage(fromMsg, badMsg);

		Assert.Equal(-1, fromMsg.SecondaryColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromMsg.FrameColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromMsg.BackPrimaryColorIndex);
		Assert.Equal(SignController.InheritColorIndex, fromMsg.BackSecondaryColorIndex);
	}

	[Fact]
	public void ReadFromSaveData_SanitisesOutOfRangeBadgeColorIndex() {
		SignSaveData badSave = new() {
			BadgePaletteVersion = 1,
			FrontBadgeColor = 99,
			BackBadgeColor = -5
		};
		SignController sign = new() { MountMode = SignMountMode.Flag };
		SignSerialization.ReadFromSaveData(sign, badSave);

		Assert.Equal(-1, sign.FrontFace.BadgeColorIndex);
		Assert.Equal(-1, sign.BackFace.BadgeColorIndex);
	}

	[Fact]
	public void ApplyClientMessage_PreservesServerAuthoritativePaintPhosphorFrameAndBorders() {
		SignController sign = CreateSampleSign(isFlag: true, isPicture: false);
		SignConfigMessage spoofed = SignSerialization.CreateMessage(sign);
		spoofed.FrontText = "UPDATED FRONT";
		spoofed.BackText = "UPDATED BACK";
		spoofed.FrontBorderStyle = (byte)SignBorderStyle.None;
		spoofed.BackBorderStyle = (byte)SignBorderStyle.Hazard;
		spoofed.SecondaryColorIndex = 11;
		spoofed.PrimaryPhosphor = (byte)PhosphorColorId.Red;
		spoofed.SecondaryPhosphor = (byte)PhosphorColorId.Aqua;
		spoofed.FrameColorIndex = 9;
		spoofed.BackPrimaryColorIndex = 8;
		spoofed.BackSecondaryColorIndex = 7;
		spoofed.BackPrimaryPhosphor = (byte)PhosphorColorId.White;
		spoofed.BackSecondaryPhosphor = (byte)PhosphorColorId.Green;

		bool applied = SignSerialization.ApplyClientMessage(sign, spoofed);

		Assert.True(applied);
		Assert.Equal("UPDATED FRONT", sign.FrontFace.Text);
		Assert.Equal("UPDATED BACK", sign.BackFace.Text);
		Assert.Equal(SignBorderStyle.Hazard, sign.FrontFace.BorderStyle);
		Assert.Equal(SignBorderStyle.Solid, sign.BackFace.BorderStyle);
		Assert.Equal(5, sign.SecondaryColorIndex);
		Assert.Equal(PhosphorColorId.Green, sign.PrimaryPhosphor);
		Assert.Equal(PhosphorColorId.Amber, sign.SecondaryPhosphor);
		Assert.Equal(1, sign.FrameColorIndex);
		Assert.Equal(4, sign.BackPrimaryColorIndex);
		Assert.Equal(6, sign.BackSecondaryColorIndex);
		Assert.Equal(PhosphorColorId.Blue, sign.BackPrimaryPhosphor);
		Assert.Equal(PhosphorColorId.None, sign.BackSecondaryPhosphor);
		Assert.False(SignSerialization.MessagesEqual(spoofed, SignSerialization.CreateMessage(sign)));
	}

	[Fact]
	public void ApplyClientMessage_PictureSign_UpdatesPicturesOnlyAndSanitisesInvalidValues() {
		SignController sign = CreateSampleSign(isFlag: true, isPicture: true);
		string originalFrontText = sign.FrontFace.Text;

		SignConfigMessage msg = SignSerialization.CreateMessage(sign);
		msg.FrontText = "SPOOFED";
		msg.FrontBorderStyle = (byte)SignBorderStyle.None;
		msg.FrontPictureSource = (byte)PictureSourceKind.Builtin;
		msg.FrontPictureIndex = -7;
		msg.BackPictureSource = (byte)PictureSourceKind.ModArtwork;
		msg.BackPictureHash = "invalid key without colon";

		bool applied = SignSerialization.ApplyClientMessage(sign, msg);

		Assert.True(applied);
		Assert.Equal(originalFrontText, sign.FrontFace.Text);
		Assert.Equal(SignBorderStyle.Hazard, sign.FrontFace.BorderStyle);
		Assert.Equal(PictureSourceKind.Builtin, sign.FrontPicture.Source);
		Assert.Equal(0, sign.FrontPicture.BuiltinIndex);
		Assert.Equal(PictureSourceKind.Builtin, sign.BackPicture.Source);
		Assert.Equal(string.Empty, sign.BackPicture.ImageHash);
	}

	[Fact]
	public void ApplyClientMessage_FlatPlainTextSign_IsRejected() {
		SignController sign = new() {
			MountMode = SignMountMode.Flat,
			LayoutMode = SignLayoutMode.Text1x1,
			FrontFace = new SignFaceState { Enabled = true, Text = "ORIGINAL", BorderStyle = SignBorderStyle.Solid }
		};
		SignConfigMessage msg = SignSerialization.CreateMessage(sign);
		msg.FrontText = "SPOOFED";
		msg.FrontBorderStyle = (byte)SignBorderStyle.Hazard;

		bool applied = SignSerialization.ApplyClientMessage(sign, msg);

		Assert.False(applied);
		Assert.Equal("ORIGINAL", sign.FrontFace.Text);
		Assert.Equal(SignBorderStyle.Solid, sign.FrontFace.BorderStyle);
	}

	[Fact]
	public void IsPictureFaceUnchanged_MatchesIdenticalFacesAndDetectsChanges() {
		string hashA = new('a', 64);
		string hashB = new('b', 64);
		SignPictureFaceState customFace = new() {
			Source = PictureSourceKind.CustomBlob,
			BuiltinIndex = 0,
			ImageHash = hashA
		};
		SignPictureFaceState builtinFace = new() {
			Source = PictureSourceKind.Builtin,
			BuiltinIndex = 4,
			ImageHash = string.Empty
		};

		Assert.True(SignSerialization.IsPictureFaceUnchanged(customFace, (byte)PictureSourceKind.CustomBlob, 0, hashA));
		Assert.False(SignSerialization.IsPictureFaceUnchanged(customFace, (byte)PictureSourceKind.CustomBlob, 0, hashB));
		Assert.False(SignSerialization.IsPictureFaceUnchanged(customFace, (byte)PictureSourceKind.Builtin, 0, string.Empty));
		Assert.True(SignSerialization.IsPictureFaceUnchanged(builtinFace, (byte)PictureSourceKind.Builtin, 4, string.Empty));
		Assert.False(SignSerialization.IsPictureFaceUnchanged(builtinFace, (byte)PictureSourceKind.Builtin, 5, string.Empty));
		Assert.False(SignSerialization.IsPictureFaceUnchanged(builtinFace, (byte)PictureSourceKind.CustomBlob, 0, hashA));
	}

	[Theory]
	[InlineData(float.NaN, 1f)]
	[InlineData(float.PositiveInfinity, 1f)]
	[InlineData(float.NegativeInfinity, 1f)]
	[InlineData(0f, 1f)]
	[InlineData(-2f, 1f)]
	[InlineData(0.1f, 0.25f)]
	[InlineData(2.5f, 2.5f)]
	[InlineData(6.0f, 6.0f)]
	[InlineData(9.5f, 6.0f)]
	public void ClampDecalScale_EnforcesValidRangeUpTo6x(float raw, float expected) {
		Assert.Equal(expected, SignSerialization.ClampDecalScale(raw));
	}

	[Fact]
	public void DecalScale_RoundTripsOnDecalsAndResetsOnNonDecals() {
		SignController decal = new() {
			LayoutMode = SignLayoutMode.TextDecal,
			DecalScale = 5.5f,
			FrontFace = new SignFaceState { Enabled = true, Text = "HANGAR 01" }
		};
		SignSaveData data = new();
		SignSerialization.WriteToSaveData(decal, data);
		Assert.Equal(5.5f, data.DecalScale);

		SignController restoredDecal = new() { LayoutMode = SignLayoutMode.TextDecal };
		SignSerialization.ReadFromSaveData(restoredDecal, data);
		Assert.Equal(5.5f, restoredDecal.DecalScale);

		SignController nonDecal = new() { LayoutMode = SignLayoutMode.Text2x1 };
		SignSerialization.ReadFromSaveData(nonDecal, data);
		Assert.Equal(1f, nonDecal.DecalScale);
	}

	[Fact]
	public void ApplyClientMessage_TextDecal_StripsExtrasClampsScaleAndRejectsBlank() {
		SignController decal = new() {
			LayoutMode = SignLayoutMode.TextDecal,
			FrontFace = new SignFaceState { Enabled = true, Text = "TEXT" }
		};
		SignConfigMessage msg = SignSerialization.CreateMessage(decal);
		msg.FrontText = "SECTOR 7G";
		msg.FrontIconKey = IconRegistry.ToKey(SignIconId.Airlock);
		msg.FrontArrow = (int)ArrowDirection.Right;
		msg.FrontBadgeColor = 4;
		msg.FrontBadgeCode = "X";
		msg.FrontBorderStyle = (byte)SignBorderStyle.Hazard;
		msg.DecalScale = 10f;

		Assert.True(SignSerialization.ApplyClientMessage(decal, msg));
		Assert.Equal("SECTOR 7G", decal.FrontFace.Text);
		Assert.Equal(string.Empty, decal.FrontFace.IconKey);
		Assert.Equal(ArrowDirection.None, decal.FrontFace.Arrow);
		Assert.Equal(-1, decal.FrontFace.BadgeColorIndex);
		Assert.Equal(string.Empty, decal.FrontFace.BadgeCode);
		Assert.Equal(SignBorderStyle.None, decal.FrontFace.BorderStyle);
		Assert.Equal(6.0f, decal.DecalScale);

		// Blank text decal update is rejected so the decal never turns invisible
		msg.FrontText = "   ";
		Assert.False(SignSerialization.ApplyClientMessage(decal, msg));
		Assert.Equal("SECTOR 7G", decal.FrontFace.Text);
	}

	[Fact]
	public void ApplyClientMessage_IconArrowDecal_AcceptsIconTextArrowAndRejectsCompletelyEmpty() {
		SignController decal = new() {
			LayoutMode = SignLayoutMode.IconArrowDecal,
			FrontFace = new SignFaceState { Enabled = true, IconKey = IconRegistry.ToKey(SignIconId.IsoW001), Text = "CAUTION" }
		};
		SignConfigMessage msg = SignSerialization.CreateMessage(decal);
		msg.FrontIconKey = IconRegistry.ToKey(SignIconId.Airlock);
		msg.FrontText = "EVA";
		msg.FrontArrow = (int)ArrowDirection.Left;
		msg.DecalScale = 4.5f;

		Assert.True(SignSerialization.ApplyClientMessage(decal, msg));
		Assert.Equal(IconRegistry.ToKey(SignIconId.Airlock), decal.FrontFace.IconKey);
		Assert.Equal("EVA", decal.FrontFace.Text);
		Assert.Equal(ArrowDirection.Left, decal.FrontFace.Arrow);
		Assert.Equal(4.5f, decal.DecalScale);

		msg.FrontIconKey = string.Empty;
		msg.FrontText = string.Empty;
		msg.FrontArrow = (int)ArrowDirection.None;
		msg.FrontBadgeColor = -1;
		Assert.False(SignSerialization.ApplyClientMessage(decal, msg));
	}

	[Fact]
	public void DecalAspect_RoundTripsAndSanitisesAcrossSaveAndClientMessage() {
		SignController banner = new() {
			LayoutMode = SignLayoutMode.TextDecal,
			DecalScale = 2.0f,
			DecalAspect = SignDecalAspect.Ratio1x3,
			FrontFace = new SignFaceState { Enabled = true, Text = "HYDROPONICS" }
		};
		SignSaveData data = new();
		SignSerialization.WriteToSaveData(banner, data);
		Assert.Equal((int)SignDecalAspect.Ratio1x3, data.DecalAspect);

		SignController restored = new() { LayoutMode = SignLayoutMode.TextDecal };
		SignSerialization.ReadFromSaveData(restored, data);
		Assert.Equal(SignDecalAspect.Ratio1x3, restored.DecalAspect);

		// Legacy save with default -1 falls back to layout default (1x2 for TextDecal, 1x1 for IconDecal)
		SignSaveData legacy = new() { BadgePaletteVersion = 1 };
		SignController legacyText = new() { LayoutMode = SignLayoutMode.TextDecal };
		SignController legacyIcon = new() { LayoutMode = SignLayoutMode.IconDecal };
		SignSerialization.ReadFromSaveData(legacyText, legacy);
		SignSerialization.ReadFromSaveData(legacyIcon, legacy);
		Assert.Equal(SignDecalAspect.Ratio1x2, legacyText.DecalAspect);
		Assert.Equal(SignDecalAspect.Ratio1x1, legacyIcon.DecalAspect);
	}

	[Fact]
	public void ApplyClientMessage_IconDecal_StripsTextAndArrowAndForces1x1() {
		SignController decal = new() {
			LayoutMode = SignLayoutMode.IconDecal,
			DecalAspect = SignDecalAspect.Ratio1x1,
			FrontFace = new SignFaceState { Enabled = true, IconKey = IconRegistry.ToKey(SignIconId.IsoW001) }
		};
		SignConfigMessage msg = SignSerialization.CreateMessage(decal);
		msg.FrontIconKey = IconRegistry.ToKey(SignIconId.Airlock);
		msg.FrontText = "SPOOFED";
		msg.FrontArrow = (int)ArrowDirection.Left;
		msg.DecalAspect = (byte)SignDecalAspect.Ratio1x3;
		msg.DecalScale = 3.5f;

		Assert.True(SignSerialization.ApplyClientMessage(decal, msg));
		Assert.Equal(IconRegistry.ToKey(SignIconId.Airlock), decal.FrontFace.IconKey);
		Assert.Equal(string.Empty, decal.FrontFace.Text);
		Assert.Equal(ArrowDirection.None, decal.FrontFace.Arrow);
		Assert.Equal(SignDecalAspect.Ratio1x1, decal.DecalAspect);
		Assert.Equal(3.5f, decal.DecalScale);

		msg.FrontIconKey = string.Empty;
		msg.FrontBadgeColor = -1;
		Assert.False(SignSerialization.ApplyClientMessage(decal, msg));
	}
}
