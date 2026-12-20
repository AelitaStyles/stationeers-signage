// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Xml.Serialization;
using Assets.Scripts.Objects;

namespace Signage.Pictures;

/// <summary>
/// Source type for a picture displayed on a Picture Frame, Decal, or Picture Sign.
/// </summary>
public enum PictureSourceKind : byte {
	Builtin = 0,
	CustomBlob = 1,
	ModArtwork = 2
}

/// <summary>
/// Persisted XML save data for enhanced Picture Frames and flush-mounted Picture Decals.
/// Extends <see cref="PictureFrameSaveData"/> so vanilla PictureFrame save/load casts succeed.
/// </summary>
[XmlInclude(typeof(PictureFrameSaveData))]
public class SignagePictureSaveData : PictureFrameSaveData {
	/// <summary>Serialised <see cref="PictureSourceKind"/> value.</summary>
	[XmlElement]
	public int SourceKind { get; set; }

	/// <summary>Custom blob SHA-256 hash or mod artwork key.</summary>
	[XmlElement]
	public string ImageHash { get; set; } = string.Empty;

	/// <summary>Uniform scale factor for flush-mounted picture decals.</summary>
	[XmlElement]
	public float DecalScale { get; set; } = 1f;
}
