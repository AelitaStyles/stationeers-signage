// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Signage.Pictures;

/// <summary>
/// Manages off-thread blob reads and frame-budgeted GPU texture uploads for <see cref="PictureStreamManager"/>.
/// </summary>
internal static class PictureDecodeQueue {
	private static readonly Queue<(string hash, byte[] bytes, DecodedGif decodedGif)> ReadyToDecode = new();
	private static readonly HashSet<string> InFlightReads = new();
	private static int _decodeCooldownFrames;
	private static int _generation;

	/// <summary>Clears queued decodes, in-flight disk reads, and the frame cooldown on world unload.</summary>
	internal static void Clear() {
		_generation++;
		ReadyToDecode.Clear();
		InFlightReads.Clear();
		_decodeCooldownFrames = 0;
	}

	/// <summary>Starts a background thread-pool read for <paramref name="sha256Hex"/> if not already in flight.</summary>
	internal static void StartRead(string sha256Hex, HashSet<string> nearbyHashes) {
		if (!InFlightReads.Add(sha256Hex)) return;
		ReadBlobAsync(sha256Hex, nearbyHashes, _generation).Forget();
	}

	/// <summary>Uploads at most one ready decoded texture per cooldown window and binds it to nearby targets.</summary>
	internal static void Tick(
		int framesBetweenDecodes,
		HashSet<string> nearbyHashes,
		Action<string, Texture2D> bindTargets,
		Action<string, Texture2D> bindBoards
	) {
		if (_decodeCooldownFrames > 0) {
			_decodeCooldownFrames--;
			return;
		}
		if (ReadyToDecode.Count == 0) return;

		var (hash, bytes, decodedGif) = ReadyToDecode.Dequeue();
		InFlightReads.Remove(hash);
		if (!nearbyHashes.Contains(hash)) return;

		if (CommitDecodedPayload(hash, bytes, decodedGif, bindTargets, bindBoards)) {
			_decodeCooldownFrames = framesBetweenDecodes;
		}
	}

	private static async UniTaskVoid ReadBlobAsync(string sha256Hex, HashSet<string> nearbyHashes, int generation) {
		try {
			var (bytes, decodedGif) = await UniTask.RunOnThreadPool(() => PictureBlobDecoder.ReadAndDecodeOnThreadPool(sha256Hex));
			await UniTask.SwitchToMainThread();
			if (generation != _generation) return;

			if ((bytes != null || decodedGif != null) && nearbyHashes.Contains(sha256Hex)) {
				ReadyToDecode.Enqueue((sha256Hex, bytes, decodedGif));
			} else {
				InFlightReads.Remove(sha256Hex);
			}
		} catch {
			await UniTask.SwitchToMainThread();
			if (generation != _generation) return;
			InFlightReads.Remove(sha256Hex);
		}
	}

	private static bool CommitDecodedPayload(
		string hash,
		byte[] bytes,
		DecodedGif decodedGif,
		Action<string, Texture2D> bindTargets,
		Action<string, Texture2D> bindBoards
	) {
		if (decodedGif != null) {
			AnimatedPicture anim = PictureCache.CacheDecodedAnimation(hash, decodedGif);
			if (anim != null && anim.Texture != null) {
				bindBoards(hash, anim.Texture);
				return true;
			}
			return false;
		}

		if (bytes != null) {
			Texture2D tex = PictureCache.DecodeAndCacheTexture(hash, bytes);
			if (tex != null) {
				bindTargets(hash, tex);
				return true;
			}
		}
		return false;
	}
}
