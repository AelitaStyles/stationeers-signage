// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using Signage.Circuitboards;
using Signage.Networking;
using Signage.Pictures;
using Signage.Signs;
using Stationeers.ModKit;

namespace Signage.UI;

/// <summary>
/// Unified target adapter allowing <see cref="PicturePickerUI"/> to edit Picture Frames,
/// Flush Decals, Picture Signs, double-sided Picture Flag Signs, and Picture Circuitboard slides
/// through one code path.
/// </summary>
internal interface IPicturePickerTarget {
	bool IsAlive { get; }
	string WindowTitle { get; }
	bool HasMultipleFaces { get; }
	bool EditingBackFace { get; set; }
	bool IsDecal { get; }
	bool AllowAnimatedImages { get; }
	float DecalScale { get; }
	string BuiltinGroupKey { get; }
	SignController BannerSign { get; }

	/// <summary>Returns the built-in picture list for this target.</summary>
	IReadOnlyList<byte[]> GetBuiltinPictures();
	/// <summary>Returns the currently selected built-in picture index, or <c>-1</c>.</summary>
	int GetCurrentBuiltinIndex();
	/// <summary>Returns the currently selected mod artwork key, or an empty string.</summary>
	string GetCurrentModArtworkKey();
	/// <summary>Applies a built-in picture selection to this target.</summary>
	void ApplyBuiltinPicture(int index, float decalScale);
	/// <summary>Applies a mod artwork selection to this target.</summary>
	void ApplyModArtwork(string artworkKey, float decalScale);
	/// <summary>Uploads and applies a sanitised custom picture blob to this target.</summary>
	UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale);
	/// <summary>Applies only a decal scale change without altering the image.</summary>
	void ApplyDecalScaleOnly(float decalScale);
}

/// <summary>
/// Adapts a vanilla <see cref="PictureFrame"/> or Signage Picture Decal to <see cref="IPicturePickerTarget"/>.
/// </summary>
internal sealed class PictureFramePickerTarget : IPicturePickerTarget {
	private readonly PictureFrame _frame;
	private readonly PictureFrameController _controller;

	public PictureFramePickerTarget(PictureFrame frame) {
		_frame = frame;
		_controller = ComponentLookup.GetOrAdd<PictureFrameController>(frame.gameObject);
	}

	public bool IsAlive => _frame.IsAlive() && _controller != null;
	public string WindowTitle => _controller.IsDecal ? "PICTURE DECAL" : "PICTURE FRAME";
	public bool HasMultipleFaces => false;
	public bool EditingBackFace { get => false; set => _ = value; }
	public bool IsDecal => _controller.IsDecal;
	public bool AllowAnimatedImages => false;
	public float DecalScale => _controller.DecalScale > 0f ? _controller.DecalScale : 1f;
	public string BuiltinGroupKey => _frame.Orientation.ToString();
	public SignController BannerSign => null;

	/// <inheritdoc />
	public IReadOnlyList<byte[]> GetBuiltinPictures() => BuiltinPictureRegistry.GetAllBuiltinPictures(_frame);

	/// <inheritdoc />
	public int GetCurrentBuiltinIndex() =>
		_controller.SourceKind == PictureSourceKind.Builtin ? _frame.CurrentPictureIndex : -1;

	/// <inheritdoc />
	public string GetCurrentModArtworkKey() =>
		_controller.SourceKind == PictureSourceKind.ModArtwork ? (_controller.ImageHash ?? string.Empty) : string.Empty;

	/// <inheritdoc />
	public void ApplyBuiltinPicture(int index, float decalScale) {
		if (!_frame.IsAlive() || _controller == null) return;
		if (_controller.IsDecal) _controller.DecalScale = decalScale;
		_controller.SetBuiltinPicture(index, broadcast: true);
	}

	/// <inheritdoc />
	public void ApplyModArtwork(string artworkKey, float decalScale) {
		if (!_frame.IsAlive() || _controller == null) return;
		if (_controller.IsDecal) _controller.DecalScale = decalScale;
		_controller.SetModArtwork(artworkKey, broadcast: true);
	}

	/// <inheritdoc />
	public async UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale) {
		if (!_frame.IsAlive() || _controller == null) return (false, "Target no longer exists.");
		float previousScale = _controller.DecalScale;
		if (_controller.IsDecal) _controller.DecalScale = decalScale;
		var result = await SignageNetwork.UploadAndApplyCustomPictureAsync(_frame, sha256Hex, sanitizedBytes);
		if (!result.ok && _controller != null && _controller.IsDecal) {
			_controller.DecalScale = previousScale;
		}
		return result;
	}

	/// <inheritdoc />
	public void ApplyDecalScaleOnly(float decalScale) {
		if (_frame.IsAlive() && _controller != null && _controller.IsDecal) {
			_controller.SetDecalScale(decalScale, broadcast: true);
		}
	}
}

/// <summary>
/// Adapts a Signage Picture Sign (flat or double-sided flag) to <see cref="IPicturePickerTarget"/>.
/// </summary>
internal sealed class PictureSignPickerTarget : IPicturePickerTarget {
	private readonly SignController _sign;

	public PictureSignPickerTarget(SignController sign, bool startOnBackFace) {
		_sign = sign;
		EditingBackFace = sign.IsFlagSign && startOnBackFace;
	}

	public bool IsAlive => _sign != null && _sign.OwnerStructure.IsAlive();
	public string WindowTitle {
		get {
			if (_sign.IsBanner) return "BANNER PICTURE";
			return _sign.IsFlagSign ? "PICTURE FLAG SIGN" : "PICTURE SIGN";
		}
	}
	public bool HasMultipleFaces => _sign.IsFlagSign;
	public bool EditingBackFace { get; set; }
	public bool IsDecal => false;
	public bool AllowAnimatedImages => false;
	public float DecalScale => 1f;
	public string BuiltinGroupKey => "Sign";
	public SignController BannerSign => _sign != null && _sign.IsBanner ? _sign : null;

	/// <inheritdoc />
	public IReadOnlyList<byte[]> GetBuiltinPictures() => BuiltinPictureRegistry.GetAllBuiltinPictures();

	/// <inheritdoc />
	public int GetCurrentBuiltinIndex() {
		SignPictureFaceState face = EditingBackFace ? _sign.BackPicture : _sign.FrontPicture;
		return face.Source == PictureSourceKind.Builtin ? face.BuiltinIndex : -1;
	}

	/// <inheritdoc />
	public string GetCurrentModArtworkKey() {
		SignPictureFaceState face = EditingBackFace ? _sign.BackPicture : _sign.FrontPicture;
		return face.Source == PictureSourceKind.ModArtwork ? (face.ImageHash ?? string.Empty) : string.Empty;
	}

	/// <inheritdoc />
	public void ApplyBuiltinPicture(int index, float decalScale) {
		if (_sign == null || !_sign.OwnerStructure.IsAlive()) return;
		_sign.SetPictureFace(EditingBackFace, PictureSourceKind.Builtin, index, string.Empty, broadcast: true);
	}

	/// <inheritdoc />
	public void ApplyModArtwork(string artworkKey, float decalScale) {
		if (_sign == null || !_sign.OwnerStructure.IsAlive()) return;
		_sign.SetPictureFace(EditingBackFace, PictureSourceKind.ModArtwork, 0, artworkKey ?? string.Empty, broadcast: true);
	}

	/// <inheritdoc />
	public UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale) =>
		SignageNetwork.UploadAndApplyCustomPictureAsync(_sign, EditingBackFace, sha256Hex, sanitizedBytes);

	/// <inheritdoc />
	public void ApplyDecalScaleOnly(float decalScale) { }
}

/// <summary>
/// Adapts a <see cref="PictureCircuitboard"/> slide slot (or new-slide append when <c>slideIndex &lt; 0</c>)
/// to <see cref="IPicturePickerTarget"/> so slides reuse <see cref="PicturePickerUI"/> directly.
/// </summary>
internal sealed class PictureSlidePickerTarget : IPicturePickerTarget {
	private readonly PictureCircuitboard _board;
	private readonly int _slideIndex;

	public PictureSlidePickerTarget(PictureCircuitboard board, int slideIndex) {
		_board = board;
		_slideIndex = slideIndex;
	}

	public bool IsAlive => _board != null && _board.Board.IsAlive();
	public string WindowTitle => _slideIndex < 0 ? "ADD SLIDE" : $"EDIT SLIDE {_slideIndex + 1}";
	public bool HasMultipleFaces => false;
	public bool EditingBackFace { get => false; set => _ = value; }
	public bool IsDecal => false;
	public bool AllowAnimatedImages => true;
	public float DecalScale => 1f;
	public string BuiltinGroupKey => "PictureBoard";
	public SignController BannerSign => null;

	/// <inheritdoc />
	public IReadOnlyList<byte[]> GetBuiltinPictures() => BuiltinPictureRegistry.GetAllBuiltinPictures();

	/// <inheritdoc />
	public int GetCurrentBuiltinIndex() {
		if (!IsAlive || _slideIndex < 0 || _slideIndex >= _board.Slides.Count) return -1;
		PictureSlide slide = _board.Slides[_slideIndex];
		return slide.Source == PictureSourceKind.Builtin ? slide.BuiltinIndex : -1;
	}

	/// <inheritdoc />
	public string GetCurrentModArtworkKey() {
		if (!IsAlive || _slideIndex < 0 || _slideIndex >= _board.Slides.Count) return string.Empty;
		PictureSlide slide = _board.Slides[_slideIndex];
		return slide.Source == PictureSourceKind.ModArtwork ? (slide.Key ?? string.Empty) : string.Empty;
	}

	/// <inheritdoc />
	public void ApplyBuiltinPicture(int index, float decalScale) {
		if (!IsAlive) return;
		_board.ApplyPickedSlide(_slideIndex, PictureSlide.FromBuiltin(index));
	}

	/// <inheritdoc />
	public void ApplyModArtwork(string artworkKey, float decalScale) {
		if (!IsAlive) return;
		_board.ApplyPickedSlide(_slideIndex, PictureSlide.FromModArtwork(artworkKey));
	}

	/// <inheritdoc />
	public async UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale) {
		if (!IsAlive) return (false, "Target no longer exists.");
		var (ok, error) = await SignageNetwork.StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);
		if (!ok) return (false, error);
		if (!IsAlive) return (false, "Target no longer exists.");
		_board.ApplyPickedSlide(_slideIndex, PictureSlide.FromCustomBlob(sha256Hex));
		return (true, null);
	}

	/// <inheritdoc />
	public void ApplyDecalScaleOnly(float decalScale) { }
}
