// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using Signage.Networking;
using Signage.Pictures;
using Signage.Signs;

namespace Signage.UI;

/// <summary>
/// Unified target adapter allowing <see cref="PicturePickerUI"/> to edit Picture Frames,
/// Flush Decals, Picture Signs, and double-sided Picture Flag Signs through one code path.
/// </summary>
internal interface IPicturePickerTarget {
	string WindowTitle { get; }
	bool HasMultipleFaces { get; }
	bool EditingBackFace { get; set; }
	bool IsDecal { get; }
	float DecalScale { get; }
	string BuiltinGroupKey { get; }

	IReadOnlyList<byte[]> GetBuiltinPictures();
	int GetCurrentBuiltinIndex();
	void ApplyBuiltinPicture(int index, float decalScale);
	UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale);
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
		_controller = frame.GetComponent<PictureFrameController>() ?? frame.gameObject.AddComponent<PictureFrameController>();
	}

	public string WindowTitle => _controller.IsDecal ? "PICTURE DECAL" : "PICTURE FRAME";
	public bool HasMultipleFaces => false;
	public bool EditingBackFace { get => false; set { } }
	public bool IsDecal => _controller.IsDecal;
	public float DecalScale => _controller.DecalScale > 0f ? _controller.DecalScale : 1f;
	public string BuiltinGroupKey => _frame.Orientation.ToString();

	public IReadOnlyList<byte[]> GetBuiltinPictures() => BuiltinPictureRegistry.GetAllBuiltinPictures(_frame);

	public int GetCurrentBuiltinIndex() =>
		_controller.SourceKind == PictureSourceKind.Builtin ? _frame.CurrentPictureIndex : -1;

	public void ApplyBuiltinPicture(int index, float decalScale) {
		if (_frame == null || _frame.BeingDestroyed || _controller == null) return;
		if (_controller.IsDecal) _controller.DecalScale = decalScale;
		_controller.SetBuiltinPicture(index, broadcast: true);
	}

	public async UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale) {
		if (_frame == null || _frame.BeingDestroyed || _controller == null) return (false, "Target no longer exists.");
		float previousScale = _controller.DecalScale;
		if (_controller.IsDecal) _controller.DecalScale = decalScale;
		var result = await SignageNetwork.UploadAndApplyCustomPictureAsync(_frame, sha256Hex, sanitizedBytes);
		if (!result.ok && _controller != null && _controller.IsDecal) {
			_controller.DecalScale = previousScale;
		}
		return result;
	}

	public void ApplyDecalScaleOnly(float decalScale) {
		if (_frame != null && !_frame.BeingDestroyed && _controller != null && _controller.IsDecal) {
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

	public string WindowTitle => _sign.IsFlagSign ? "PICTURE FLAG SIGN" : "PICTURE SIGN";
	public bool HasMultipleFaces => _sign.IsFlagSign;
	public bool EditingBackFace { get; set; }
	public bool IsDecal => false;
	public float DecalScale => 1f;
	public string BuiltinGroupKey => "Sign";

	public IReadOnlyList<byte[]> GetBuiltinPictures() => BuiltinPictureRegistry.GetAllBuiltinPictures();

	public int GetCurrentBuiltinIndex() {
		SignPictureFaceState face = EditingBackFace ? _sign.BackPicture : _sign.FrontPicture;
		return face.Source == PictureSourceKind.Builtin ? face.BuiltinIndex : -1;
	}

	public void ApplyBuiltinPicture(int index, float decalScale) {
		if (_sign == null || _sign.OwnerStructure == null || _sign.OwnerStructure.BeingDestroyed) return;
		_sign.SetPictureFace(EditingBackFace, PictureSourceKind.Builtin, index, string.Empty, broadcast: true);
	}

	public UniTask<(bool ok, string error)> ApplyCustomPictureAsync(string sha256Hex, byte[] sanitizedBytes, float decalScale) =>
		SignageNetwork.UploadAndApplyCustomPictureAsync(_sign, EditingBackFace, sha256Hex, sanitizedBytes);

	public void ApplyDecalScaleOnly(float decalScale) { }
}
