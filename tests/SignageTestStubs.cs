// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

#pragma warning disable S101, S1104, S1186, S2094, S2325 // Signage test-only domain stubs

using System;
using Signage.Paint;
using Signage.Pictures;
using Signage.Signs;

namespace Signage.Pictures {
	public static class WebPDecoder {
		public static bool IsAvailable => false;
		public static bool TryDecodeFirstFrame(byte[] data, int maxDimension, out int width, out int height, out byte[] rgba32BottomUp) {
			width = 0;
			height = 0;
			rgba32BottomUp = null;
			return false;
		}
	}
}

namespace Signage.Icons {
	public enum SignIconId {
		None = 0,
		Airlock = 8,
		Battery = 12,
		Storage = 13,
		Food = 14,
		Workshop = 15,
		Info = 21,
		Recycle = 22,
		EvaSuit = 26,
		Circle = 28,
		IsoE001 = 100,
		IsoF001 = 120,
		IsoM001 = 130,
		IsoP001 = 150,
		IsoW001 = 170,
		Solar = 400,
		ChemO2 = 450,
		ChemWaspaloy = 489
	}

	public enum ArrowDirection {
		None = 0,
		Left = 1,
		Right = 2,
		Up = 3,
		Down = 4,
		UpLeft = 5,
		UpRight = 6,
		DownLeft = 7,
		DownRight = 8
	}

	public static class IconRegistry {
		public const string BuiltinPrefix = "signage:";
		public const string CircleKey = "signage:Circle";
		public const int MaxKeyLength = 96;

		public static string ToKey(SignIconId id) => id == SignIconId.None ? string.Empty : BuiltinPrefix + id;

		public static string FromLegacyId(int legacyId) =>
			legacyId > 0 && Enum.IsDefined(typeof(SignIconId), legacyId) ? ToKey((SignIconId)legacyId) : string.Empty;

		public static string SanitizeKey(string raw) {
			if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
			string trimmed = raw.Trim();
			if (trimmed.Length > MaxKeyLength) trimmed = trimmed.Substring(0, MaxKeyLength);
			int colon = trimmed.IndexOf(':');
			if (colon <= 0 || colon >= trimmed.Length - 1) return string.Empty;
			for (int i = 0; i < trimmed.Length; i++) {
				char c = trimmed[i];
				if (char.IsControl(c) || c == '|' || c == ',' || char.IsWhiteSpace(c)) return string.Empty;
			}
			return trimmed;
		}

		public static ArrowDirection MirrorHorizontal(ArrowDirection dir) => dir switch {
			ArrowDirection.Left => ArrowDirection.Right,
			ArrowDirection.Right => ArrowDirection.Left,
			ArrowDirection.UpLeft => ArrowDirection.UpRight,
			ArrowDirection.UpRight => ArrowDirection.UpLeft,
			ArrowDirection.DownLeft => ArrowDirection.DownRight,
			ArrowDirection.DownRight => ArrowDirection.DownLeft,
			_ => dir
		};
	}
}

namespace Signage.Core {
	public sealed class TestConfigValue<T> {
		public T Value { get; set; }
		public TestConfigValue(T value) => Value = value;
	}

	public static class SignageConfig {
		public static TestConfigValue<int> MaxUploadBytes { get; } = new(512 * 1024);
		public static TestConfigValue<int> MaxTextureDimension { get; } = new(1024);
		public static int EffectiveMaxUploadBytes => MaxUploadBytes.Value;
		public static int EffectiveMaxTextureDimension => MaxTextureDimension.Value;
	}
}

namespace Stationeers.PrefabKit {
	using UnityEngine;

	public static class PrefabTextureHelper {
		public static Texture2D ResizeIfLarger(Texture2D src, int maxDim) => src;
	}
}

namespace Signage.Paint {
	using UnityEngine;

	public sealed class PhosphorSimulationManager {
		public struct CachedLight {
			public Vector3 Position;
			public Vector3 Forward;
			public float RangeSq;
			public float InvRange;
			public float Intensity;
			public float SpotCosThreshold;
		}
	}
}

namespace Signage.Networking.Messages {
	public sealed class SignConfigMessage {
		public long ThingId;
		public bool FrontEnabled;
		public string FrontIconKey;
		public int FrontArrow;
		public string FrontText;
		public int FrontBadgeColor = -1;
		public string FrontBadgeCode;
		public byte FrontBorderStyle;
		public bool BackEnabled;
		public string BackIconKey;
		public int BackArrow;
		public string BackText;
		public int BackBadgeColor = -1;
		public string BackBadgeCode;
		public byte BackBorderStyle;
		public int SecondaryColorIndex = -1;
		public byte PrimaryPhosphor;
		public byte SecondaryPhosphor;
		public int FrameColorIndex = Signs.SignController.InheritColorIndex;
		public int BackPrimaryColorIndex = Signs.SignController.InheritColorIndex;
		public int BackSecondaryColorIndex = Signs.SignController.InheritColorIndex;
		public byte BackPrimaryPhosphor;
		public byte BackSecondaryPhosphor;
		public byte FrontPictureSource;
		public int FrontPictureIndex;
		public string FrontPictureHash;
		public byte BackPictureSource;
		public int BackPictureIndex;
		public string BackPictureHash;
		public float DecalScale = 1f;
		public byte DecalAspect = (byte)Signs.SignDecalAspect.Ratio1x2;
	}
}

namespace Signage.Signs {
	using Assets.Scripts.Objects;

	public sealed class SignBacklitPower {
		public float InternalBatteryCharge;
		public float MaxBatteryCharge = 3600f;
	}

	public sealed class SignController {
		public const int InheritColorIndex = -2;

		public SignMountMode MountMode = SignMountMode.Flat;
		public SignLayoutMode LayoutMode = SignLayoutMode.Text1x1;
		public bool IsFlagSign => MountMode == SignMountMode.Flag;
		public bool IsIconSign => LayoutMode is SignLayoutMode.Icon1x1 or SignLayoutMode.IconArrow2x1;
		public bool IsTextDecal => LayoutMode == SignLayoutMode.TextDecal;
		public bool IsIconArrowDecal => LayoutMode == SignLayoutMode.IconArrowDecal;
		public bool IsIconDecal => LayoutMode == SignLayoutMode.IconDecal;
		public bool IsDecal => LayoutMode is SignLayoutMode.TextDecal or SignLayoutMode.IconArrowDecal or SignLayoutMode.IconDecal;
		public bool IsPictureSign => LayoutMode is SignLayoutMode.Picture1x1 or SignLayoutMode.Picture2x1;
		public bool IsStationSign => LayoutMode == SignLayoutMode.Station2x1;
		public bool AllowsArrows { get; set; } = true;
		public bool IsStripLabel => LayoutMode == SignLayoutMode.StripLabel;
		public bool IsBanner => LayoutMode == SignLayoutMode.Banner;
		public float DecalScale = 1f;
		public SignDecalAspect DecalAspect = SignDecalAspect.Ratio1x2;

		public Structure OwnerStructure = new();
		public SignFaceState FrontFace = SignFaceState.Blank;
		public SignFaceState BackFace = SignFaceState.Blank;
		public SignPictureFaceState FrontPicture = SignPictureFaceState.Default;
		public SignPictureFaceState BackPicture = SignPictureFaceState.Default;
		public readonly SignBacklitPower BacklitPower = new();

		public int SecondaryColorIndex = -1;
		public PhosphorColorId PrimaryPhosphor = PhosphorColorId.None;
		public PhosphorColorId SecondaryPhosphor = PhosphorColorId.None;
		public int FrameColorIndex = InheritColorIndex;
		public int BackPrimaryColorIndex = InheritColorIndex;
		public int BackSecondaryColorIndex = InheritColorIndex;
		public PhosphorColorId BackPrimaryPhosphor = PhosphorColorId.None;
		public PhosphorColorId BackSecondaryPhosphor = PhosphorColorId.None;

		public bool LastBroadcastFlag;

		public void ApplyConfig(SignFaceState front, SignFaceState back, int secondaryColorIndex, bool broadcast) {
			if (!AllowsArrows) {
				front.Arrow = Icons.ArrowDirection.None;
				back.Arrow = Icons.ArrowDirection.None;
			}
			FrontFace = front;
			BackFace = back;
			SecondaryColorIndex = secondaryColorIndex;
			LastBroadcastFlag = broadcast;
		}
	}
}
