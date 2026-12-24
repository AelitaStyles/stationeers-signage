// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// GPU playback handle for a decoded animated GIF, owning a single reusable RGBA32 <see cref="Texture2D"/>
/// that updates in place on frame boundaries to minimise VRAM usage.
/// </summary>
public sealed class AnimatedPicture : IDisposable {
	private byte[][] _frames;
	private float[] _delays;
	private readonly int _loopCount;

	private int _frameIndex;
	private float _elapsed;
	private int _completedLoops;
	private bool _finished;
	private int _lastAdvanceFrame = -1;
	private bool _disposed;

	/// <summary>Shared GPU texture displaying the current animation frame.</summary>
	public Texture2D Texture { get; private set; }

	/// <summary>Total number of decoded frames.</summary>
	public int FrameCount => _frames?.Length ?? 0;

	/// <summary>True when a finite-loop GIF has finished its configured repeats and is resting on the last frame.</summary>
	public bool HasFinished => _finished;

	/// <summary>True when the GIF has a finite loop count rather than looping infinitely.</summary>
	public bool IsFiniteLoop => _loopCount != 0;

	/// <summary>
	/// Creates a GPU-backed <see cref="AnimatedPicture"/> from a pre-decoded <see cref="DecodedGif"/>.
	/// Must be called on the Unity main thread.
	/// </summary>
	public AnimatedPicture(DecodedGif decoded) {
		if (decoded == null || decoded.Frames == null || decoded.Frames.Length == 0) {
			throw new ArgumentException("Decoded GIF must contain at least one frame.", nameof(decoded));
		}

		_frames = decoded.Frames;
		_delays = decoded.FrameDelaysSeconds;
		_loopCount = decoded.LoopCount;

		Texture2D tex = new(decoded.Width, decoded.Height, TextureFormat.RGBA32, mipChain: false) {
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear,
			hideFlags = HideFlags.HideAndDontSave
		};
		tex.LoadRawTextureData(_frames[0]);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
		Texture = tex;
	}

	/// <summary>
	/// Advances playback by <paramref name="deltaTime"/> seconds (at most once per Unity render frame
	/// so multiple consoles displaying the same GIF stay at normal speed).
	/// </summary>
	public void Advance(float deltaTime) {
		if (!CanAdvance(deltaTime)) return;

		int currentRenderFrame = Time.frameCount;
		if (_lastAdvanceFrame == currentRenderFrame) return;
		_lastAdvanceFrame = currentRenderFrame;

		_elapsed += deltaTime;
		int prevIndex = _frameIndex;

		// Cap steps per frame so a long hitch cannot spin through hundreds of frames in one tick
		int safetySteps = 0;
		while (_elapsed >= _delays[_frameIndex] && safetySteps < 8 && !_finished) {
			_elapsed -= _delays[_frameIndex];
			safetySteps++;
			StepFrameIndex();
		}

		if (safetySteps >= 8 && _elapsed > _delays[_frameIndex]) {
			_elapsed = 0f;
		}

		if (_frameIndex != prevIndex) {
			UploadCurrentFrame();
		}
	}

	private bool CanAdvance(float deltaTime) =>
		!_disposed && Texture != null && _frames != null && _frames.Length > 1 && !_finished && deltaTime > 0f;

	private void StepFrameIndex() {
		if (_frameIndex + 1 < _frames.Length) {
			_frameIndex++;
			return;
		}

		// Reached end of a full pass: check NETSCAPE2.0 / ANIMEXTS1.0 loop policy
		// LoopCount == 0 => infinite; -1 => play once; N > 0 => repeat N times after initial play
		if (_loopCount == 0) {
			_frameIndex = 0;
		} else if (_loopCount > 0 && _completedLoops < _loopCount) {
			_completedLoops++;
			_frameIndex = 0;
		} else {
			_finished = true;
			_elapsed = 0f;
		}
	}

	/// <summary>
	/// Resets playback to frame 0 so finite-loop GIFs replay cleanly when a slide is re-entered.
	/// </summary>
	public void ResetToFirstFrame() {
		if (_disposed || Texture == null || _frames == null || _frames.Length == 0) return;

		bool needsUpload = _frameIndex != 0;
		_frameIndex = 0;
		_elapsed = 0f;
		_completedLoops = 0;
		_finished = false;
		_lastAdvanceFrame = -1;

		if (needsUpload) {
			UploadCurrentFrame();
		}
	}

	private void UploadCurrentFrame() {
		if (Texture == null || _frames == null || _frameIndex < 0 || _frameIndex >= _frames.Length) return;
		Texture.LoadRawTextureData(_frames[_frameIndex]);
		Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
	}

	/// <inheritdoc />
	public void Dispose() {
		if (_disposed) return;
		_disposed = true;
		if (Texture != null) {
			UnityEngine.Object.Destroy(Texture);
			Texture = null;
		}
		_frames = null;
		_delays = null;
	}
}
