// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using Cysharp.Threading.Tasks;
using Signage.Pictures;
using Stationeers.ScreenKit;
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
			await UniTask.Delay(600, DelayType.UnscaledDeltaTime);
			if (IsStale(gen)) return;
		}

		ShowLoadingStatus();

		var (ok, bytes, hash, error) = await PictureCache.DownloadAndSanitizeUrlAsync(url, _preferAlpha(), _allowGif());
		if (IsStale(gen)) return;

		if (!ok || bytes == null) {
			FailPreview(error);
			return;
		}

		var (preview, decodeError) = await DecodePreviewTextureAsync(gen, bytes);
		if (IsStale(gen)) {
			DisposeOrphanPreview(preview);
			return;
		}
		if (preview == null) {
			FailPreview(decodeError);
			return;
		}

		ShowReadyPreview(url, hash, bytes, preview);
	}

	private bool IsStale(int gen) => gen != _generation || !_isActive();

	private void ShowLoadingStatus() {
		_previewStatus.text = "Loading...";
		_previewStatus.gameObject.SetActive(true);
		_previewImage.enabled = false;
	}

	private void FailPreview(string message) {
		_previewStatus.text = message;
		_onStateChanged();
	}

	private async UniTask<(Texture2D texture, string error)> DecodePreviewTextureAsync(int gen, byte[] bytes) {
		DetectedImageFormat fmt = PictureSanitiser.DetectFormat(bytes);
		if (fmt == DetectedImageFormat.Gif || fmt == DetectedImageFormat.WebP) {
			DecodedGif decoded = await UniTask.RunOnThreadPool(() => PictureBlobDecoder.DecodeAnimation(bytes, fmt));
			await UniTask.SwitchToMainThread();
			if (IsStale(gen)) return (null, null);
			if (decoded == null) {
				return (null, fmt == DetectedImageFormat.WebP ? "Invalid WebP." : "Invalid GIF.");
			}
			_previewAnimation = new AnimatedPicture(decoded);
			return (_previewAnimation.Texture, null);
		}

		Texture2D tex = PictureBlobDecoder.DecodeStaticTexture(bytes, "UrlPreview");
		if (tex == null) return (null, "Invalid image.");
		_previewTexture = tex;
		return (tex, null);
	}

	private void DisposeOrphanPreview(Texture2D preview) {
		if (_previewAnimation != null) {
			_previewAnimation.Dispose();
			_previewAnimation = null;
		} else if (preview != null) {
			Object.Destroy(preview);
			if (_previewTexture == preview) _previewTexture = null;
		}
	}

	private void ShowReadyPreview(string url, string hash, byte[] bytes, Texture2D preview) {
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
