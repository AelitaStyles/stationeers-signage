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
	private static readonly Queue<(string hash, byte[] bytes, DecodedGif decodedGif)> ReadyToDecode = new();
	private static readonly HashSet<string> InFlightReads = new();
	private static readonly HashSet<string> NearbyHashes = new();

	private float _nextScanTime;
	private int _decodeCooldownFrames;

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
		ReadyToDecode.Clear();
		InFlightReads.Clear();
		NearbyHashes.Clear();
		PictureCache.ClearSessionState();
		if (_instance != null) {
			_instance._nextScanTime = 0f;
			_instance._decodeCooldownFrames = 0;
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

	private static void StartAsyncDiskRead(string sha256Hex) {
		if (!InFlightReads.Add(sha256Hex)) return;
		ReadBlobAsync(sha256Hex).Forget();
	}

	private static async UniTaskVoid ReadBlobAsync(string sha256Hex) {
		try {
			var (bytes, decodedGif) = await UniTask.RunOnThreadPool(() => {
				if (!PictureCache.TryReadCachedBlob(sha256Hex, out byte[] data) || data == null || data.Length == 0) {
					return ((byte[])null, (DecodedGif)null);
				}
				DetectedImageFormat fmt = PictureSanitizer.DetectFormat(data);
				if (fmt == DetectedImageFormat.Gif) {
					bool ok = GifDecoder.TryDecode(
						data,
						PictureSanitizer.MaxGifDimension,
						PictureSanitizer.MaxGifFrames,
						PictureSanitizer.MaxGifTotalPixels,
						out DecodedGif gif,
						out _
					);
					return ok ? ((byte[])null, gif) : ((byte[])null, (DecodedGif)null);
				}
				if (fmt == DetectedImageFormat.WebP) {
					bool ok = WebPDecoder.TryDecodeAnimation(
						data,
						PictureSanitizer.MaxGifDimension,
						PictureSanitizer.MaxGifFrames,
						PictureSanitizer.MaxGifTotalPixels,
						out DecodedGif webp,
						out _
					);
					return ok ? ((byte[])null, webp) : ((byte[])null, (DecodedGif)null);
				}
				return (data, (DecodedGif)null);
			});
			await UniTask.SwitchToMainThread();
			if ((bytes != null || decodedGif != null) && NearbyHashes.Contains(sha256Hex)) {
				ReadyToDecode.Enqueue((sha256Hex, bytes, decodedGif));
			} else {
				InFlightReads.Remove(sha256Hex);
			}
		} catch {
			await UniTask.SwitchToMainThread();
			InFlightReads.Remove(sha256Hex);
		}
	}

	private void Update() {
		if (GameManager.IsBatchMode) return;

		if (_decodeCooldownFrames > 0) {
			_decodeCooldownFrames--;
		} else if (ReadyToDecode.Count > 0) {
			var (hash, bytes, decodedGif) = ReadyToDecode.Dequeue();
			InFlightReads.Remove(hash);

			if (NearbyHashes.Contains(hash)) {
				if (decodedGif != null) {
					AnimatedPicture anim = PictureCache.CacheDecodedAnimation(hash, decodedGif);
					if (anim != null && anim.Texture != null) {
						BindTextureToNearbyBoards(hash, anim.Texture);
						_decodeCooldownFrames = FramesBetweenDecodes;
					}
				} else if (bytes != null) {
					Texture2D tex = PictureCache.DecodeAndCacheTexture(hash, bytes);
					if (tex != null) {
						BindTextureToNearbyTargets(hash, tex);
						_decodeCooldownFrames = FramesBetweenDecodes;
					}
				}
			}
		}

		if (Time.unscaledTime < _nextScanTime) return;
		_nextScanTime = Time.unscaledTime + ScanIntervalSeconds;

		ScanProximity();
	}

	private void ScanProximity() {
		Camera cam = Camera.main;
		if (cam == null) return;

		Vector3 camPos = cam.transform.position;
		NearbyHashes.Clear();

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

			if (!UpdateHysteresis(frame.transform.position, camPos, ref frame.IsStreamedIn, frame.BindStreamedPlaceholder)) {
				continue;
			}

			EnsureHashLoaded(frame.ImageHash, frame.BindStreamedPicture, frame.BindStreamedPlaceholder);
		}

		for (int i = ActivePictureSigns.Count - 1; i >= 0; i--) {
			SignController sign = ActivePictureSigns[i];
			if (sign == null) {
				ActivePictureSigns.RemoveAt(i);
				continue;
			}
			bool hasFrontBlob = sign.FrontPicture.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(sign.FrontPicture.ImageHash);
			bool hasBackBlob = sign.IsFlagSign && sign.BackPicture.Source == PictureSourceKind.CustomBlob && PictureSanitizer.IsValidHash(sign.BackPicture.ImageHash);
			if (!hasFrontBlob && !hasBackBlob) {
				sign.IsStreamedIn = false;
				continue;
			}

			if (!UpdateHysteresis(sign.transform.position, camPos, ref sign.IsStreamedIn, () => sign.BindStreamedPlaceholder())) {
				continue;
			}

			if (hasFrontBlob) {
				string h = sign.FrontPicture.ImageHash;
				bool sameBack = hasBackBlob && sign.BackPicture.ImageHash == h;
				EnsureHashLoaded(
					h,
					tex => sign.BindStreamedPicture(h, tex),
					() => sign.BindStreamedPlaceholder(sameBack ? null : false)
				);
			}
			if (hasBackBlob && (!hasFrontBlob || sign.BackPicture.ImageHash != sign.FrontPicture.ImageHash)) {
				string h = sign.BackPicture.ImageHash;
				EnsureHashLoaded(
					h,
					tex => sign.BindStreamedPicture(h, tex),
					() => sign.BindStreamedPlaceholder(backFace: true)
				);
			}
		}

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

			if (!UpdateHysteresis(board.StreamPosition, camPos, ref board.IsStreamedIn, board.OnStreamedOut)) {
				continue;
			}

			for (int s = 0; s < board.Slides.Count; s++) {
				PictureSlide slide = board.Slides[s];
				if (slide.Source != PictureSourceKind.CustomBlob || !PictureSanitizer.IsValidHash(slide.Key)) {
					continue;
				}
				string h = slide.Key;
				EnsureHashLoaded(
					h,
					tex => board.OnStreamedTextureAvailable(h, tex),
					allowAnimated: true
				);
			}
		}

		PictureCache.EvictUnusedTextures(NearbyHashes);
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
		Texture2D loaded = allowAnimated
			? (PictureCache.TryGetLoadedAnimation(hash)?.Texture ?? PictureCache.TryGetLoadedTexture(hash))
			: PictureCache.TryGetLoadedTexture(hash);
		if (loaded != null) {
			bindTexture(loaded);
		} else {
			bindPlaceholder?.Invoke();
			if (PictureCache.HasCachedBlob(hash)) {
				if (allowAnimated || !PictureCache.IsCachedBlobGif(hash)) {
					StartAsyncDiskRead(hash);
				}
			} else if (NetworkManager.IsClient && !NetworkManager.IsServer) {
				SignageNetwork.RequestPictureBlob(hash);
			}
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
		for (int i = 0; i < ActiveFrames.Count; i++) {
			PictureFrameController frame = ActiveFrames[i];
			if (frame != null && frame.IsStreamedIn
				&& frame.SourceKind == PictureSourceKind.CustomBlob
				&& frame.ImageHash == hash) {
				frame.BindStreamedPicture(tex);
			}
		}
		for (int i = 0; i < ActivePictureSigns.Count; i++) {
			SignController sign = ActivePictureSigns[i];
			if (sign != null && sign.IsStreamedIn) {
				sign.BindStreamedPicture(hash, tex);
			}
		}
		for (int i = 0; i < ActivePictureBoards.Count; i++) {
			PictureCircuitboard board = ActivePictureBoards[i];
			if (board != null && board.IsStreamedIn) {
				board.OnStreamedTextureAvailable(hash, tex);
			}
		}
	}
}
