// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

#pragma warning disable S101, S1104, S1186, S2094, S2325 // Unity and Stationeers type/member stubs

using System;
using System.IO;
using Signage.Paint;
using Signage.Pictures;
using Signage.Signs;

namespace UnityEngine {
	public class Object {
		public static void Destroy(Object obj) { }
	}

	public class MonoBehaviour : Object {
		public Transform transform { get; set; }
	}

	public class Transform : Object {
		public Vector3 position;
		public Vector3 forward;
	}

	public class Camera : MonoBehaviour {
		public static Camera main { get; set; }
	}

	public struct Color {
		public float r;
		public float g;
		public float b;
		public float a;

		public Color(float r, float g, float b, float a = 1f) {
			this.r = r;
			this.g = g;
			this.b = b;
			this.a = a;
		}
	}

	public struct Color32 {
		public byte r;
		public byte g;
		public byte b;
		public byte a;
	}

	public struct RectInt : IEquatable<RectInt> {
		public int x;
		public int y;
		public int width;
		public int height;

		public RectInt(int x, int y, int width, int height) {
			this.x = x;
			this.y = y;
			this.width = width;
			this.height = height;
		}

		public int xMin => x;
		public int xMax => x + width;
		public int yMin => y;
		public int yMax => y + height;

		public bool Equals(RectInt other) =>
			x == other.x && y == other.y && width == other.width && height == other.height;

		public override bool Equals(object obj) => obj is RectInt other && Equals(other);
		public override int GetHashCode() => HashCode.Combine(x, y, width, height);
		public override string ToString() => $"(x:{x}, y:{y}, w:{width}, h:{height})";
	}

	public struct Vector3 {
		public float x;
		public float y;
		public float z;

		public Vector3(float x, float y, float z) {
			this.x = x;
			this.y = y;
			this.z = z;
		}

		public float sqrMagnitude => x * x + y * y + z * z;

		public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
		public static Vector3 operator -(Vector3 a) => new(-a.x, -a.y, -a.z);
		public static Vector3 operator /(Vector3 a, float d) => new(a.x / d, a.y / d, a.z / d);

		public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
	}

	public static class Mathf {
		public static float Abs(float f) => MathF.Abs(f);
		public static float Sqrt(float f) => MathF.Sqrt(f);
		public static float Exp(float power) => MathF.Exp(power);
		public static float Pow(float f, float p) => MathF.Pow(f, p);
		public static int Min(int a, int b) => Math.Min(a, b);
		public static int Max(int a, int b) => Math.Max(a, b);
		public static float Max(float a, float b) => MathF.Max(a, b);
		public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
		public static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);
		public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
		public static int RoundToInt(float f) => (int)MathF.Round(f, MidpointRounding.ToEven);
	}

	public static class Physics {
		public static Func<Vector3, Vector3, float, bool> RaycastOverride;

		public static bool Raycast(Vector3 origin, Vector3 direction, float maxDistance) =>
			RaycastOverride != null && RaycastOverride(origin, direction, maxDistance);
	}

	public enum TextureFormat {
		RGBA32 = 4
	}

	public class Texture2D : Object {
		public int width { get; }
		public int height { get; }

		public Texture2D(int width, int height, TextureFormat format, bool mipChain) {
			this.width = width;
			this.height = height;
		}

		public Color32[] GetPixels32() => Array.Empty<Color32>();
		public void LoadRawTextureData(byte[] data) { }
		public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
	}

	public static class ImageConversion {
		public static bool LoadImage(Texture2D tex, byte[] data, bool markNonReadable) => false;
		public static byte[] EncodeToPNG(Texture2D tex) => Array.Empty<byte>();
		public static byte[] EncodeToJPG(Texture2D tex, int quality) => Array.Empty<byte>();
	}
}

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

namespace TMPro {
	public enum TextAlignmentOptions {
		Center = 514,
		MidlineLeft = 513,
		MidlineRight = 516
	}
}

namespace DLC {
	[Flags]
	public enum DLCType {
		None = 0,
		MetallicPaints = 1
	}

	public static class DLCManager {
		public static DLCType GetOwnedDLC() => DLCType.None;
	}
}

namespace Assets.Scripts {
	using Assets.Scripts.Objects;

	public class GameManager {
		public static GameManager Instance => null;
		public static int ColorCount => 12;
		public static bool IsValidColor(int index) => false;
		public static ColorSwatch GetColorSwatch(int index) => null;
	}
}

namespace Assets.Scripts.Objects {
	using UnityEngine;

	public class ColorSwatch {
		public Color Color;
	}

	public class StructureSaveData { }

	public class PictureFrameSaveData { }

	public class Thing : MonoBehaviour {
		public bool BeingDestroyed;
		public bool IsOccluded;

		public static T Find<T>(long referenceId) where T : Thing => null;
	}

	public class Structure {
		public long ReferenceId;
	}
}

namespace Assets.Scripts.Networking {
	public sealed class RocketBinaryWriter : IDisposable {
		private readonly BinaryWriter _writer;

		public RocketBinaryWriter(Stream stream) => _writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);

		public void WriteBoolean(bool value) => _writer.Write(value);
		public void WriteByte(byte value) => _writer.Write(value);
		public void WriteInt32(int value) => _writer.Write(value);
		public void WriteInt64(long value) => _writer.Write(value);
		public void WriteSingle(float value) => _writer.Write(value);
		public void WriteString(string value) => _writer.Write(value ?? string.Empty);

		public void Dispose() => _writer.Dispose();
	}

	public sealed class RocketBinaryReader : IDisposable {
		private readonly BinaryReader _reader;

		public RocketBinaryReader(Stream stream) => _reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);

		public bool ReadBoolean() => _reader.ReadBoolean();
		public byte ReadByte() => _reader.ReadByte();
		public int ReadInt32() => _reader.ReadInt32();
		public long ReadInt64() => _reader.ReadInt64();
		public float ReadSingle() => _reader.ReadSingle();
		public string ReadString() => _reader.ReadString();

		public void Dispose() => _reader.Dispose();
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

namespace Signage.Config {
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
		public bool IsStripLabel => LayoutMode == SignLayoutMode.StripLabel;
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
			FrontFace = front;
			BackFace = back;
			SecondaryColorIndex = secondaryColorIndex;
			LastBroadcastFlag = broadcast;
		}
	}
}
