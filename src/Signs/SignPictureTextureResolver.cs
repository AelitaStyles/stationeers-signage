// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Signage.Pictures;
using UnityEngine;

namespace Signage.Signs;

/// <summary>Resolves picture face textures and placeholder fallbacks for sign faces.</summary>
internal static class SignPictureTextureResolver {
	/// <summary>Picks the texture for a picture face, falling back to the placeholder while it loads.</summary>
	internal static Texture2D ResolvePictureFaceTexture(SignPictureFaceState face) {
		Texture2D tex;
		if (IsCustomBlobPicture(face)) {
			tex = PictureCache.TryGetLoadedTexture(face.ImageHash);
		} else if (face.Source == PictureSourceKind.ModArtwork) {
			tex = BuiltinPictureRegistry.GetModArtworkTexture(face.ImageHash);
		} else {
			tex = BuiltinPictureRegistry.GetBuiltinTexture(face.BuiltinIndex);
		}
		return tex != null ? tex : GetPlaceholderTexture();
	}

	/// <summary>True when the face shows a valid user-uploaded picture that may need streaming.</summary>
	internal static bool IsCustomBlobPicture(SignPictureFaceState face) =>
		face.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(face.ImageHash);

	/// <summary>Texture shown while a picture is loading or missing.</summary>
	internal static Texture2D GetPlaceholderTexture() => PictureCache.GetPlaceholderTexture();
}
