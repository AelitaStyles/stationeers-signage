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
	[XmlElement]
	public int SourceKind;

	[XmlElement]
	public string ImageHash = string.Empty;

	[XmlElement]
	public float DecalScale = 1f;
}
