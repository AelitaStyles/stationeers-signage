// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Cysharp.Threading.Tasks;
using Signage.Circuitboards;
using Signage.Networking;
using Signage.Signs;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Proximity lazy loader for custom artwork on Picture Frames, Decals, Picture Signs, and Picture Circuitboards.
/// Reads cached blobs off the main thread, decodes at most one texture every two frames,
/// requests missing blobs from the server only within 30 m, and evicts textures beyond 45 m.
/// </summary>
public sealed class PictureStreamManager : MonoBehaviour {
	private const float LoadDistanceSq = 30f * 30f;
	private const float UnloadDistanceSq = 45f * 45f;
	private const float ScanIntervalSeconds = 0.25f;
	private const int FramesBetweenDecodes = 2;

	private static PictureStreamManager _instance;
	private static readonly List<PictureFrameController> ActiveFrames = new();
	private static readonly List<SignController> ActivePictureSigns = new();
	private static readonly List<PictureCircuitboard> ActivePictureBoards = new();
	private static readonly HashSet<string> NearbyHashes = new();

	private float _nextScanTime;

	/// <summary>
	/// Registers a Picture Frame or Decal for proximity artwork streaming.
	/// </summary>
	public static void RegisterFrame(PictureFrameController frame) {
		if (GameManager.IsBatchMode || frame == null) return;
		EnsureInstance();
		if (!ActiveFrames.Contains(frame)) {
			ActiveFrames.Add(frame);
		}
	}

	/// <summary>
	/// Unregisters a destroyed Picture Frame or Decal from proximity streaming.
	/// </summary>
	public static void UnregisterFrame(PictureFrameController frame) => ActiveFrames.Remove(frame);

	/// <summary>
	/// Registers a Picture Sign for proximity artwork streaming.
	/// </summary>
	public static void RegisterSign(SignController sign) {
		if (GameManager.IsBatchMode || sign == null) return;
		EnsureInstance();
		if (!ActivePictureSigns.Contains(sign)) {
			ActivePictureSigns.Add(sign);
		}
	}

	/// <summary>
	/// Unregisters a destroyed Picture Sign from proximity streaming.
	/// </summary>
	public static void UnregisterSign(SignController sign) => ActivePictureSigns.Remove(sign);

	/// <summary>
	/// Registers a Picture Circuitboard for proximity custom-artwork streaming.
	/// </summary>
	internal static void RegisterBoard(PictureCircuitboard board) {
		if (GameManager.IsBatchMode || board == null) return;
		EnsureInstance();
		if (!ActivePictureBoards.Contains(board)) {
			ActivePictureBoards.Add(board);
		}
	}

	/// <summary>
	/// Unregisters a destroyed Picture Circuitboard from proximity streaming.
	/// </summary>
	internal static void UnregisterBoard(PictureCircuitboard board) => ActivePictureBoards.Remove(board);

	/// <summary>
	/// Triggers an immediate async disk read if <paramref name="sha256Hex"/> is currently needed by a nearby target.
	/// </summary>
	public static void NotifyBlobReady(string sha256Hex) {
		if (GameManager.IsBatchMode || !PictureSanitizer.IsValidHash(sha256Hex)) return;
		if (NearbyHashes.Contains(sha256Hex)) {
			StartAsyncDiskRead(sha256Hex);
		}
	}

	/// <summary>
	/// Schedules a proximity scan on the next Update frame.
	/// </summary>
	public static void RequestImmediateCheck() {
		if (_instance != null) {
			_instance._nextScanTime = 0f;
		}
	}

	/// <summary>
	/// Clears tracked frames, signs, circuitboards, pending decode queues, and cached VRAM textures on world unload.
	/// </summary>
	internal static void ClearSessionState() {
		ActiveFrames.Clear();
		ActivePictureSigns.Clear();
		ActivePictureBoards.Clear();
		PictureDecodeQueue.Clear();
		NearbyHashes.Clear();
		PictureCache.ClearSessionState();
		if (_instance != null) {
			_instance._nextScanTime = 0f;
		}
	}

	/// <summary>
	/// Clears session state, releases cached textures, and destroys the persistent runner GameObject on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		PictureCache.OnBlobAvailable -= NotifyBlobReady;
		ClearSessionState();
		PictureCache.Shutdown();
		if (_instance != null) {
			PictureStreamManager runner = _instance;
			_instance = null;
			Destroy(runner.gameObject);
		}
	}

	private static void EnsureInstance() {
		if (_instance != null) return;
		GameObject go = new GameObject("Signage_PictureStreamManager");
		DontDestroyOnLoad(go);
		_instance = go.AddComponent<PictureStreamManager>();
		PictureCache.OnBlobAvailable -= NotifyBlobReady;
		PictureCache.OnBlobAvailable += NotifyBlobReady;
	}

	private static void StartAsyncDiskRead(string sha256Hex) =>
		PictureDecodeQueue.StartRead(sha256Hex, NearbyHashes);

	private void Update() {
		if (GameManager.IsBatchMode) return;

		PictureDecodeQueue.Tick(FramesBetweenDecodes, NearbyHashes, BindTextureToNearbyTargets, BindTextureToNearbyBoards);

		if (Time.unscaledTime < _nextScanTime) return;
		_nextScanTime = Time.unscaledTime + ScanIntervalSeconds;

		ScanProximity();
	}

	private static void ScanProximity() {
		Camera cam = Camera.main;
		if (cam == null) return;

		Vector3 camPos = cam.transform.position;
		NearbyHashes.Clear();

		ScanFrames(camPos);
		ScanPictureSigns(camPos);
		ScanPictureBoards(camPos);

		PictureCache.EvictUnusedTextures(NearbyHashes);
	}

	private static void ScanFrames(Vector3 camPos) {
		for (int i = ActiveFrames.Count - 1; i >= 0; i--) {
			PictureFrameController frame = ActiveFrames[i];
			if (frame == null) {
				ActiveFrames.RemoveAt(i);
				continue;
			}
			if (frame.SourceKind != PictureSourceKind.CustomBlob || !PictureSanitizer.IsValidHash(frame.ImageHash)) {
				frame.IsStreamedIn = false;
				continue;
			}
			if (UpdateHysteresis(frame.transform.position, camPos, ref frame.IsStreamedIn, frame.BindStreamedPlaceholder)) {
				EnsureHashLoaded(frame.ImageHash, frame.BindStreamedPicture, frame.BindStreamedPlaceholder);
			}
		}
	}

	private static void ScanPictureSigns(Vector3 camPos) {
		for (int i = ActivePictureSigns.Count - 1; i >= 0; i--) {
			SignController sign = ActivePictureSigns[i];
			if (sign == null) {
				ActivePictureSigns.RemoveAt(i);
				continue;
			}
			ScanSinglePictureSign(sign, camPos);
		}
	}

	private static void ScanSinglePictureSign(SignController sign, Vector3 camPos) {
		bool hasFrontBlob = IsCustomBlobPicture(sign.FrontPicture);
		bool hasBackBlob = sign.IsFlagSign && IsCustomBlobPicture(sign.BackPicture);
		if (!hasFrontBlob && !hasBackBlob) {
			sign.IsStreamedIn = false;
			return;
		}
		if (!UpdateHysteresis(sign.transform.position, camPos, ref sign.IsStreamedIn, () => sign.BindStreamedPlaceholder())) {
			return;
		}

		StreamPictureSignFaces(sign, hasFrontBlob, hasBackBlob);
	}

	private static void StreamPictureSignFaces(SignController sign, bool hasFrontBlob, bool hasBackBlob) {
		if (hasFrontBlob) {
			string h = sign.FrontPicture.ImageHash;
			bool sameBack = hasBackBlob && sign.BackPicture.ImageHash == h;
			EnsureHashLoaded(h, tex => sign.BindStreamedPicture(h, tex), () => sign.BindStreamedPlaceholder(sameBack ? null : false));
		}
		if (hasBackBlob && (!hasFrontBlob || sign.BackPicture.ImageHash != sign.FrontPicture.ImageHash)) {
			string h = sign.BackPicture.ImageHash;
			EnsureHashLoaded(h, tex => sign.BindStreamedPicture(h, tex), () => sign.BindStreamedPlaceholder(backFace: true));
		}
	}

	private static bool IsCustomBlobPicture(SignPictureFaceState face) =>
		face.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(face.ImageHash);

	private static void ScanPictureBoards(Vector3 camPos) {
		for (int i = ActivePictureBoards.Count - 1; i >= 0; i--) {
			PictureCircuitboard board = ActivePictureBoards[i];
			if (board == null) {
				ActivePictureBoards.RemoveAt(i);
				continue;
			}
			if (!board.HasCustomBlobSlides) {
				board.IsStreamedIn = false;
				continue;
			}
			if (UpdateHysteresis(board.StreamPosition, camPos, ref board.IsStreamedIn, board.OnStreamedOut)) {
				EnsureBoardSlidesLoaded(board);
			}
		}
	}

	private static void EnsureBoardSlidesLoaded(PictureCircuitboard board) {
		for (int s = 0; s < board.Slides.Count; s++) {
			PictureSlide slide = board.Slides[s];
			if (slide.Source != PictureSourceKind.CustomBlob || !PictureSanitizer.IsValidHash(slide.Key)) continue;
			string h = slide.Key;
			EnsureHashLoaded(h, tex => board.OnStreamedTextureAvailable(h, tex), allowAnimated: true);
		}
	}

	private static bool UpdateHysteresis(Vector3 pos, Vector3 camPos, ref bool isStreamedIn, Action onUnload) {
		float distSq = (pos - camPos).sqrMagnitude;
		if (!isStreamedIn && distSq <= LoadDistanceSq) {
			isStreamedIn = true;
		} else if (isStreamedIn && distSq > UnloadDistanceSq) {
			isStreamedIn = false;
			onUnload();
		}
		return isStreamedIn;
	}

	private static void EnsureHashLoaded(string hash, Action<Texture2D> bindTexture, Action bindPlaceholder = null, bool allowAnimated = false) {
		NearbyHashes.Add(hash);
		Texture2D loaded = TryGetCachedTexture(hash, allowAnimated);
		if (loaded != null) {
			bindTexture(loaded);
			return;
		}

		bindPlaceholder?.Invoke();
		RequestOrReadBlob(hash, allowAnimated);
	}

	private static Texture2D TryGetCachedTexture(string hash, bool allowAnimated) {
		if (allowAnimated) {
			AnimatedPicture anim = PictureCache.TryGetLoadedAnimation(hash);
			if (anim != null && anim.Texture != null) return anim.Texture;
		}
		return PictureCache.TryGetLoadedTexture(hash);
	}

	private static void RequestOrReadBlob(string hash, bool allowAnimated) {
		if (PictureCache.HasCachedBlob(hash)) {
			if (allowAnimated || !PictureCache.IsCachedBlobGif(hash)) {
				StartAsyncDiskRead(hash);
			}
		} else if (NetworkManager.IsClient && !NetworkManager.IsServer) {
			SignageNetwork.RequestPictureBlob(hash);
		}
	}

	private static void BindTextureToNearbyBoards(string hash, Texture2D tex) {
		for (int i = 0; i < ActivePictureBoards.Count; i++) {
			PictureCircuitboard board = ActivePictureBoards[i];
			if (board != null && board.IsStreamedIn) {
				board.OnStreamedTextureAvailable(hash, tex);
			}
		}
	}

	private static void BindTextureToNearbyTargets(string hash, Texture2D tex) {
		BindTextureToNearbyFrames(hash, tex);
		BindTextureToNearbySigns(hash, tex);
		BindTextureToNearbyBoards(hash, tex);
	}

	private static void BindTextureToNearbyFrames(string hash, Texture2D tex) {
		for (int i = 0; i < ActiveFrames.Count; i++) {
			PictureFrameController frame = ActiveFrames[i];
			if (frame != null && frame.IsStreamedIn
				&& frame.SourceKind == PictureSourceKind.CustomBlob
				&& frame.ImageHash == hash) {
				frame.BindStreamedPicture(tex);
			}
		}
	}

	private static void BindTextureToNearbySigns(string hash, Texture2D tex) {
		for (int i = 0; i < ActivePictureSigns.Count; i++) {
			SignController sign = ActivePictureSigns[i];
			if (sign != null && sign.IsStreamedIn) {
				sign.BindStreamedPicture(hash, tex);
			}
		}
	}
}
