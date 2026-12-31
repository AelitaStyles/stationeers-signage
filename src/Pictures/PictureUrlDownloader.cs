// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Cysharp.Threading.Tasks;
using Stationeers.MediaKit;

namespace Signage.Pictures;

/// <summary>
/// Downloads remote HTTP/HTTPS artwork on the client, enforces size and SSRF limits,
/// sanitises the image, and stores the validated blob in <see cref="PictureCache"/>.
/// </summary>
internal static class PictureUrlDownloader {
	/// <summary>Validates, downloads, sanitises, and caches an artwork image from an HTTP/HTTPS URL.</summary>
	internal static async UniTask<(bool ok, byte[] bytes, string hash, string error)> DownloadAndSanitizeUrlAsync(
		string url,
		bool preferAlpha,
		bool allowGif
	) {
		SafeDownloadResult downloaded = await SafeHttpDownloader.DownloadBytesAsync(
			url,
			PictureSanitiser.MaxRawSourceBytes,
			timeoutSeconds: 15,
			tooLargeLabel: "Image"
		);
		if (!downloaded.Ok) {
			return (false, null, null, downloaded.Error);
		}

		if (!PictureSanitiser.TrySanitizeForUpload(
			downloaded.Bytes,
			preferAlpha,
			out byte[] sanitized,
			out string hash,
			out string sanErr,
			allowGif: allowGif
		)) {
			return (false, null, null, sanErr);
		}

		PictureCache.StoreValidatedBlob(hash, sanitized);
		return (true, sanitized, hash, null);
	}
}
