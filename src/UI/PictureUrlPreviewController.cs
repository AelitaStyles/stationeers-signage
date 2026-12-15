// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Cysharp.Threading.Tasks;
using Signage.Pictures;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Signage.UI;

/// <summary>
/// Manages debounced HTTP/HTTPS image downloading and live cover-filled preview state for
/// the URL tab inside <see cref="PicturePickerUI"/>.
/// </summary>
internal sealed class PictureUrlPreviewController {
	private const float DefaultPreviewAspect = 560f / 260f;

	private readonly RawImage _previewImage;
	private readonly TextMeshProUGUI _previewStatus;
	private readonly Action<string> _setFooterStatus;
	private readonly Action _onStateChanged;
	private readonly Func<bool> _isActive;
	private readonly Func<bool> _preferAlpha;
	private readonly Func<bool> _allowGif;

	private int _generation;
	private Texture2D _previewTexture;
	private AnimatedPicture _previewAnimation;

	public string PreviewedUrl { get; private set; }
	public string PreviewedHash { get; private set; }
	public byte[] PreviewedBytes { get; private set; }

	public PictureUrlPreviewController(
		RawImage previewImage,
		TextMeshProUGUI previewStatus,
		Action<string> setFooterStatus,
		Action onStateChanged,
		Func<bool> isActive,
		Func<bool> preferAlpha,
		Func<bool> allowGif
	) {
		_previewImage = previewImage;
		_previewStatus = previewStatus;
		_setFooterStatus = setFooterStatus;
		_onStateChanged = onStateChanged;
		_isActive = isActive;
		_preferAlpha = preferAlpha;
		_allowGif = allowGif;
	}

	/// <summary>
	/// Returns true when <paramref name="url"/> is an absolute HTTP or HTTPS URL with a host.
	/// </summary>
	public static bool IsValidHttpUrl(string url) {
		if (string.IsNullOrWhiteSpace(url)) return false;
		return Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri)
			&& (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
			&& !string.IsNullOrEmpty(uri.Host);
	}

	/// <summary>
	/// Returns true when sanitised image bytes are already downloaded and ready for <paramref name="url"/>.
	/// </summary>
	public bool HasReadyPreviewFor(string url) =>
		string.Equals((url ?? string.Empty).Trim(), PreviewedUrl, StringComparison.Ordinal)
		&& PreviewedBytes != null
		&& !string.IsNullOrEmpty(PreviewedHash);

	/// <summary>
	/// Cancels any in-flight preview download and clears the current preview texture.
	/// </summary>
	public void CancelAndClear() {
		_generation++;
		ClearPreviewVisuals();
	}

	/// <summary>
	/// Starts a debounced (or immediate) preview fetch for <paramref name="rawUrl"/>.
	/// </summary>
	public void Trigger(string rawUrl, bool immediate) {
		_generation++;
		int gen = _generation;
		string trimmed = (rawUrl ?? string.Empty).Trim();

		if (HasReadyPreviewFor(trimmed)) {
			_onStateChanged();
			return;
		}

		ClearPreviewVisuals();
		_onStateChanged();

		if (!IsValidHttpUrl(trimmed)) {
			if (!string.IsNullOrEmpty(trimmed) && _previewStatus != null) {
				_previewStatus.text = "Invalid URL.";
			}
			return;
		}

		FetchPreviewAsync(gen, trimmed, immediate).Forget();
	}

	/// <summary>
	/// Advances live animated GIF preview playback while the URL tab is visible.
	/// </summary>
	public void Tick(float deltaTime) {
		_previewAnimation?.Advance(deltaTime);
	}

	private void ClearPreviewVisuals() {
		PreviewedUrl = null;
		PreviewedHash = null;
		PreviewedBytes = null;
		if (_previewAnimation != null) {
			_previewAnimation.Dispose();
			_previewAnimation = null;
		}
		if (_previewTexture != null) {
			Object.Destroy(_previewTexture);
			_previewTexture = null;
		}
		if (_previewImage != null) {
			_previewImage.texture = null;
			_previewImage.enabled = false;
		}
		if (_previewStatus != null) {
			_previewStatus.text = "Preview";
			_previewStatus.gameObject.SetActive(true);
		}
	}

	private async UniTaskVoid FetchPreviewAsync(int gen, string url, bool immediate) {
		if (!immediate) {
			await UniTask.Delay(600);
			if (gen != _generation || !_isActive()) return;
		}

		_previewStatus.text = "Loading...";
		_previewStatus.gameObject.SetActive(true);
		_previewImage.enabled = false;

		var (ok, bytes, hash, error) = await PictureCache.DownloadAndSanitizeUrlAsync(url, _preferAlpha(), _allowGif());
		if (gen != _generation || !_isActive()) return;

		if (!ok || bytes == null) {
			_previewStatus.text = error;
			_onStateChanged();
			return;
		}

		Texture2D preview;
		DetectedImageFormat fmt = PictureSanitizer.DetectFormat(bytes);
		if (fmt == DetectedImageFormat.Gif || fmt == DetectedImageFormat.WebP) {
			DecodedGif decoded = await UniTask.RunOnThreadPool(() => {
				bool decodedOk = fmt == DetectedImageFormat.Gif
					? GifDecoder.TryDecode(
						bytes,
						PictureSanitizer.MaxGifDimension,
						PictureSanitizer.MaxGifFrames,
						PictureSanitizer.MaxGifTotalPixels,
						out DecodedGif gif,
						out _
					)
					: WebPDecoder.TryDecodeAnimation(
						bytes,
						PictureSanitizer.MaxGifDimension,
						PictureSanitizer.MaxGifFrames,
						PictureSanitizer.MaxGifTotalPixels,
						out gif,
						out _
					);
				return decodedOk ? gif : null;
			});
			if (gen != _generation || !_isActive()) return;
			if (decoded == null) {
				_previewStatus.text = fmt == DetectedImageFormat.WebP ? "Invalid WebP." : "Invalid GIF.";
				_onStateChanged();
				return;
			}
			_previewAnimation = new AnimatedPicture(decoded);
			preview = _previewAnimation.Texture;
		} else {
			preview = new Texture2D(2, 2, TextureFormat.RGBA32, false);
			if (!ImageConversion.LoadImage(preview, bytes, false)) {
				Object.Destroy(preview);
				_previewStatus.text = "Invalid image.";
				_onStateChanged();
				return;
			}
			preview.wrapMode = TextureWrapMode.Clamp;
			preview.filterMode = FilterMode.Bilinear;
			preview.Apply(false, true);
			_previewTexture = preview;
		}

		PreviewedUrl = url;
		PreviewedHash = hash;
		PreviewedBytes = bytes;

		_previewImage.texture = preview;
		RectTransform prt = _previewImage.rectTransform;
		float aspect = prt.rect.height > 1f ? prt.rect.width / prt.rect.height : DefaultPreviewAspect;
		TileBuilder.ApplyCoverUvRect(_previewImage, preview, aspect);
		_previewImage.enabled = true;
		_previewStatus.gameObject.SetActive(false);
		_setFooterStatus($"{bytes.Length / 1024} KB");
		_onStateChanged();
	}
}
