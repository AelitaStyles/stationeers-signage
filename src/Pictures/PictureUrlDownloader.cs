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
	private const int MaxRedirects = 3;

	/// <summary>Validates, downloads, sanitises, and caches an artwork image from an HTTP/HTTPS URL.</summary>
	internal static async UniTask<(bool ok, byte[] bytes, string hash, string error)> DownloadAndSanitizeUrlAsync(
		string url,
		bool preferAlpha,
		bool allowGif
	) {
		var (downloadOk, raw, downloadErr) = await DownloadWithValidatedRedirectsAsync(url);
		if (!downloadOk) {
			return (false, null, null, downloadErr);
		}

		if (!PictureSanitizer.TrySanitizeForUpload(raw, preferAlpha, out byte[] sanitized, out string hash, out string sanErr, allowGif: allowGif)) {
			return (false, null, null, sanErr);
		}

		PictureCache.StoreValidatedBlob(hash, sanitized);
		return (true, sanitized, hash, null);
	}

	private static async UniTask<(bool ok, byte[] bytes, string error)> DownloadWithValidatedRedirectsAsync(string initialUrl) {
		string currentUrl = initialUrl;

		for (int hop = 0; hop <= MaxRedirects; hop++) {
			var (urlValid, uri, validationErr) = await ValidateUrlOnThreadPoolAsync(currentUrl);
			if (!urlValid) {
				return (false, null, validationErr);
			}

			var step = await SendSingleRequestAsync(uri);
			if (step.redirectLocation != null) {
				if (hop >= MaxRedirects) {
					return (false, null, "Too many redirects.");
				}
				if (!Uri.TryCreate(uri, step.redirectLocation, out Uri nextUri)) {
					return (false, null, "Invalid redirect URL.");
				}
				currentUrl = nextUri.AbsoluteUri;
				continue;
			}

			return (step.ok, step.bytes, step.error);
		}

		return (false, null, "Too many redirects.");
	}

	private static async UniTask<(bool valid, Uri uri, string error)> ValidateUrlOnThreadPoolAsync(string url) {
		var result = await UniTask.RunOnThreadPool(() => {
			bool valid = PictureSanitizer.TryValidateImportUrl(url, out Uri parsed, out string validationErr);
			return (valid, parsed, validationErr);
		});
		await UniTask.SwitchToMainThread();
		return result;
	}

	private static async UniTask<(bool ok, byte[] bytes, string error, string redirectLocation)> SendSingleRequestAsync(Uri uri) {
		using UnityWebRequest req = UnityWebRequest.Get(uri);
		req.timeout = 15;
		// Follow redirects manually so every redirect target is re-validated against SSRF rules.
		req.redirectLimit = 0;

		UnityWebRequestAsyncOperation op = req.SendWebRequest();
		while (!op.isDone) {
			if (req.downloadedBytes > (ulong)PictureSanitizer.MaxRawSourceBytes) {
				req.Abort();
				return (false, null, $"Image too large (max {PictureSanitizer.MaxRawSourceBytes / (1024 * 1024)} MB).", null);
			}
			await UniTask.Yield();
		}

		if (IsRedirectStatusCode(req.responseCode)) {
			string location = req.GetResponseHeader("Location");
			if (!string.IsNullOrWhiteSpace(location)) {
				return (false, null, null, location.Trim());
			}
		}

		if (req.result != UnityWebRequest.Result.Success) {
			return (false, null, $"Download failed: {req.error}", null);
		}

		byte[] raw = req.downloadHandler?.data;
		if (raw == null || raw.Length == 0) {
			return (false, null, "Empty response.", null);
		}

		return (true, raw, null, null);
	}

	private static bool IsRedirectStatusCode(long code) =>
		code is 301 or 302 or 303 or 307 or 308;
}
