// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;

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
		var (urlValid, uri, err) = await UniTask.RunOnThreadPool(() => {
			bool valid = PictureSanitizer.TryValidateImportUrl(url, out Uri parsed, out string validationErr);
			return (valid, parsed, validationErr);
		});
		await UniTask.SwitchToMainThread();
		if (!urlValid) {
			return (false, null, null, err);
		}

		using UnityWebRequest req = UnityWebRequest.Get(uri);
		req.timeout = 15;
		req.redirectLimit = 3;

		UnityWebRequestAsyncOperation op = req.SendWebRequest();
		while (!op.isDone) {
			if (req.downloadedBytes > (ulong)PictureSanitizer.MaxRawSourceBytes) {
				req.Abort();
				return (false, null, null, $"Image too large (max {PictureSanitizer.MaxRawSourceBytes / (1024 * 1024)} MB).");
			}
			await UniTask.Yield();
		}

		if (req.result != UnityWebRequest.Result.Success) {
			return (false, null, null, $"Download failed: {req.error}");
		}

		byte[] raw = req.downloadHandler?.data;
		if (raw == null || raw.Length == 0) {
			return (false, null, null, "Empty response.");
		}

		if (!PictureSanitizer.TrySanitizeForUpload(raw, preferAlpha, out byte[] sanitized, out string hash, out string sanErr, allowGif: allowGif)) {
			return (false, null, null, sanErr);
		}

		PictureCache.StoreValidatedBlob(hash, sanitized);
		return (true, sanitized, hash, null);
	}
}
