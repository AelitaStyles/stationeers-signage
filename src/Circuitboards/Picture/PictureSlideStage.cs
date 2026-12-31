// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Pictures;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Renders and crossfades live slides, animations, and streamed texture bindings for <see cref="PictureCircuitboard"/>.
/// </summary>
internal sealed class PictureSlideStage {
	/// <summary>The layer showing the current slide.</summary>
	private RawImage _baseImage;
	/// <summary>The layer fading in the incoming slide during a crossfade.</summary>
	private RawImage _fadeImage;
	/// <summary>Placeholder text shown when there are no slides.</summary>
	private TextMeshProUGUI _emptyLabel;
	/// <summary>Width-to-height ratio of the viewport, used to crop slides to cover it.</summary>
	private float _viewportAspect = 1f;
	/// <summary>Index of the slide on the base layer, or -1 if none.</summary>
	private int _baseSlideIndex = -1;
	/// <summary>Index of the slide on the fade layer, or -1 if none.</summary>
	private int _fadeSlideIndex = -1;
	/// <summary>Whether a crossfade is currently in progress.</summary>
	private bool _fading;
	/// <summary>Seconds elapsed in the current crossfade.</summary>
	private float _fadeElapsed;

	/// <summary>Creates the masked stage, slide layers and empty-state label inside the viewport.</summary>
	public void Build(RectTransform viewport) {
		var (stage, _) = ScreenBuilder.CreateRoundedSurface(viewport, new Color(0.05f, 0.06f, 0.08f, 1f), "Stage");
		UnityEngine.UI.Mask mask = stage.gameObject.AddComponent<UnityEngine.UI.Mask>();
		mask.showMaskGraphic = true;

		_baseImage = CreateSlideLayer(stage, "SlideBase");
		_fadeImage = CreateSlideLayer(stage, "SlideFade");

		_emptyLabel = UiPrimitives.CreateLabel(stage, "NO PICTURES", 28f, new Color(0.45f, 0.50f, 0.56f, 1f), FontStyles.Bold);
		_emptyLabel.alignment = TextAlignmentOptions.Center;
		_emptyLabel.raycastTarget = false;
		UiPrimitives.StretchFull(_emptyLabel.rectTransform, paddingX: 20f, paddingY: 20f);
	}

	/// <summary>Updates the viewport aspect ratio and re-crops both layers.</summary>
	public void UpdateAspect(float aspect) {
		_viewportAspect = aspect;
		ApplyCoverUv(_baseImage);
		ApplyCoverUv(_fadeImage);
	}

	/// <summary>Clears both layers and shows the empty-state label.</summary>
	public void ShowEmpty() {
		_fading = false;
		_fadeElapsed = 0f;
		_baseSlideIndex = -1;
		_fadeSlideIndex = -1;
		if (_baseImage != null) _baseImage.gameObject.SetActive(false);
		if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(true);
	}

	/// <summary>Shows the target slide immediately, cancelling any crossfade.</summary>
	public void SnapToSlide(IReadOnlyList<PictureSlide> slides, int targetIndex) {
		_fading = false;
		_fadeElapsed = 0f;
		_fadeSlideIndex = -1;
		_baseSlideIndex = targetIndex;
		ShowImmediate(slides[targetIndex]);
	}

	/// <summary>Moves to the target slide, crossfading when allowed and possible.</summary>
	public void TransitionToSlide(IReadOnlyList<PictureSlide> slides, int targetIndex, bool allowCrossfade) {
		if (_fading) FinishCrossfade();
		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);

		bool useFade = allowCrossfade && _baseImage != null && _baseImage.gameObject.activeSelf && _fadeImage != null;
		if (!useFade) {
			_baseSlideIndex = targetIndex;
			ShowImmediate(slides[targetIndex]);
			return;
		}

		_fadeSlideIndex = targetIndex;
		_fadeElapsed = 0f;
		_fading = true;
		BindSlideToImage(_fadeImage, slides[targetIndex], alpha: 0f);
		_fadeImage.gameObject.SetActive(true);
	}

	/// <summary>Advances slide animations and the crossfade by the elapsed frame time.</summary>
	public void TickAnimationsAndCrossfade(IReadOnlyList<PictureSlide> slides, float deltaTime) {
		AdvanceSlideAnimation(slides, _baseSlideIndex, deltaTime);
		if (!_fading) return;

		AdvanceSlideAnimation(slides, _fadeSlideIndex, deltaTime);
		_fadeElapsed += deltaTime;
		float t = Mathf.Clamp01(_fadeElapsed / PictureBoardState.CrossfadeDurationSeconds);
		float smooth = t * t * (3f - 2f * t);
		if (_fadeImage != null) _fadeImage.color = new Color(1f, 1f, 1f, smooth);
		if (_fadeElapsed >= PictureBoardState.CrossfadeDurationSeconds) FinishCrossfade();
	}

	/// <summary>Applies a newly streamed-in texture to any layer showing that picture.</summary>
	public void OnStreamedTextureAvailable(IReadOnlyList<PictureSlide> slides, string hash, Texture2D tex) {
		TryApplyStreamedTexture(slides, _baseImage, _baseSlideIndex, hash, tex);
		if (_fading) TryApplyStreamedTexture(slides, _fadeImage, _fadeSlideIndex, hash, tex);
	}

	/// <summary>Swaps layers showing custom pictures back to the placeholder after streaming out.</summary>
	public void OnStreamedOut(IReadOnlyList<PictureSlide> slides) {
		Texture2D placeholder = PictureCache.GetPlaceholderTexture();
		TryResetLayer(slides, _baseImage, _baseSlideIndex, placeholder);
		if (_fading) TryResetLayer(slides, _fadeImage, _fadeSlideIndex, placeholder);
	}

	/// <summary>Finds the texture for a slide, falling back to the placeholder.</summary>
	internal static Texture2D ResolveSlideTexture(PictureSlide slide) {
		Texture2D tex = slide.Source switch {
			PictureSourceKind.CustomBlob => ResolveCustomBlobTexture(slide.Key),
			PictureSourceKind.ModArtwork => BuiltinPictureRegistry.GetModArtworkTexture(slide.Key),
			_ => BuiltinPictureRegistry.GetBuiltinTexture(slide.BuiltinIndex)
		};
		return tex != null ? tex : PictureCache.GetPlaceholderTexture();
	}

	/// <summary>Finds the loaded animation or still texture for a custom picture key.</summary>
	private static Texture2D ResolveCustomBlobTexture(string key) {
		AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(key);
		if (anim != null && anim.Texture != null) return anim.Texture;
		return PictureCache.TryGetLoadedTexture(key);
	}

	/// <summary>Creates a hidden, non-interactive full-size image layer.</summary>
	private static RawImage CreateSlideLayer(Transform parent, string name) {
		GameObject go = UiPrimitives.CreateChild(parent, name, typeof(RectTransform), typeof(RawImage));
		UiPrimitives.StretchFull(go.GetComponent<RectTransform>());
		RawImage img = go.GetComponent<RawImage>();
		img.raycastTarget = false;
		go.SetActive(false);
		return img;
	}

	/// <summary>Binds a slide to the base layer and hides the fade layer and empty label.</summary>
	private void ShowImmediate(PictureSlide slide) {
		if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(false);
		if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
		if (_baseImage != null) {
			BindSlideToImage(_baseImage, slide, alpha: 1f);
			_baseImage.gameObject.SetActive(true);
		}
	}

	/// <summary>Promotes the fade layer to the base layer and ends the crossfade.</summary>
	private void FinishCrossfade() {
		_fading = false;
		_fadeElapsed = 0f;
		if (_fadeImage != null && _baseImage != null && _fadeSlideIndex >= 0) {
			_baseSlideIndex = _fadeSlideIndex;
			_baseImage.texture = _fadeImage.texture;
			_baseImage.uvRect = _fadeImage.uvRect;
			_baseImage.color = Color.white;
			_baseImage.gameObject.SetActive(true);
		}
		_fadeSlideIndex = -1;
		if (_fadeImage != null) _fadeImage.gameObject.SetActive(false);
	}

	/// <summary>Assigns a slide's texture and opacity to a layer, restarting finished loops.</summary>
	private void BindSlideToImage(RawImage img, PictureSlide slide, float alpha) {
		if (img == null) return;
		if (slide.Source == PictureSourceKind.CustomBlob) {
			AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(slide.Key);
			if (anim != null && anim.IsFiniteLoop && anim.HasFinished) anim.ResetToFirstFrame();
		}
		img.texture = ResolveSlideTexture(slide);
		img.color = new Color(1f, 1f, 1f, alpha);
		ApplyCoverUv(img);
	}

	/// <summary>Steps the animation of the slide at the given index, if it is animated.</summary>
	private static void AdvanceSlideAnimation(IReadOnlyList<PictureSlide> slides, int slideIndex, float deltaTime) {
		if (slideIndex < 0 || slideIndex >= slides.Count) return;
		PictureSlide slide = slides[slideIndex];
		if (slide.Source == PictureSourceKind.CustomBlob) {
			PictureCache.TryGetLoadedAnimation(slide.Key)?.Advance(deltaTime);
		}
	}

	/// <summary>Applies a streamed texture to a layer if it shows the matching picture.</summary>
	private void TryApplyStreamedTexture(IReadOnlyList<PictureSlide> slides, RawImage img, int slideIndex, string hash, Texture2D tex) {
		if (img == null || slideIndex < 0 || slideIndex >= slides.Count) return;
		PictureSlide s = slides[slideIndex];
		if (s.Source == PictureSourceKind.CustomBlob && s.Key == hash && img.texture != tex) {
			img.texture = tex;
			ApplyCoverUv(img);
		}
	}

	/// <summary>Resets a layer to the placeholder if it shows a custom picture.</summary>
	private void TryResetLayer(IReadOnlyList<PictureSlide> slides, RawImage img, int slideIndex, Texture2D placeholder) {
		if (img == null || slideIndex < 0 || slideIndex >= slides.Count) return;
		if (slides[slideIndex].Source == PictureSourceKind.CustomBlob) {
			img.texture = placeholder;
			ApplyCoverUv(img);
		}
	}

	/// <summary>Crops a layer's image to cover the viewport at the current aspect ratio.</summary>
	private void ApplyCoverUv(RawImage img) => UiPrimitives.ApplyCoverUv(img, _viewportAspect);
}
