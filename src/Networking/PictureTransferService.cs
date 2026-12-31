// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Cysharp.Threading.Tasks;
using LaunchPadBooster.Networking;
using Signage.Core;
using Signage.Networking.Messages;
using Signage.Pictures;
using Signage.Signs;
using Stationeers.ModKit;

namespace Signage.Networking;

/// <summary>
/// Handles RPC-backed custom picture uploads, host blob fetches, upload rate limiting, and live policy broadcasts.
/// </summary>
internal static class PictureTransferService {
	/// <summary>
	/// Uploads a validated custom picture blob to the host via RPC when running as a remote client,
	/// then stores it in the local cache once accepted.
	/// </summary>
	internal static async UniTask<(bool ok, string error)> StoreAndUploadBlobAsync(string sha256Hex, byte[] sanitizedBytes) {
		if (!PictureSanitiser.IsValidHash(sha256Hex) || sanitizedBytes == null) {
			return (false, "Invalid image data.");
		}

		if (NetworkManager.IsClient && !NetworkManager.IsServer) {
			if (!SignageConfig.EffectiveAllowCustomUploads) {
				return (false, "Custom uploads disabled on this server.");
			}

			PictureBlobUploadRpc rpc = new() {
				ImageHash = sha256Hex,
				Bytes = sanitizedBytes
			};

			try {
				await rpc.CallHost();
			} catch (Exception ex) {
				SignagePlugin.Log?.LogWarning($"Picture upload RPC failed: {ex.Message}");
				return (false, "Upload timed out or failed.");
			}

			if (!rpc.Accepted) {
				return (false, string.IsNullOrEmpty(rpc.Error) ? "Upload rejected by server." : rpc.Error);
			}
		}

		PictureCache.StoreValidatedBlob(sha256Hex, sanitizedBytes);
		return (true, null);
	}

	/// <summary>Uploads/stores a custom picture blob and applies it to a Picture Frame or Decal once accepted.</summary>
	internal static async UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(
		PictureFrame frame,
		string sha256Hex,
		byte[] sanitizedBytes
	) {
		if (!frame.IsAlive()) return (false, "Target no longer exists.");
		var (ok, error) = await StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);
		if (!ok) return (false, error);
		if (!frame.IsAlive()) return (false, "Target no longer exists.");
		if (frame.TryGetComponent(out PictureFrameController controller)) {
			controller.SetCustomBlob(sha256Hex, broadcast: true);
		}
		return (true, null);
	}

	/// <summary>Uploads/stores a custom picture blob and applies it to a Picture Sign face once accepted.</summary>
	internal static async UniTask<(bool ok, string error)> UploadAndApplyCustomPictureAsync(
		SignController sign,
		bool backFace,
		string sha256Hex,
		byte[] sanitizedBytes
	) {
		if (sign == null || !sign.OwnerStructure.IsAlive()) return (false, "Target no longer exists.");
		var (ok, error) = await StoreAndUploadBlobAsync(sha256Hex, sanitizedBytes);
		if (!ok) return (false, error);
		if (sign == null || !sign.OwnerStructure.IsAlive()) return (false, "Target no longer exists.");
		sign.SetPictureFace(backFace, PictureSourceKind.CustomBlob, 0, sha256Hex, broadcast: true);
		return (true, null);
	}

	/// <summary>Requests a missing custom picture blob from the host via RPC.</summary>
	internal static void RequestPictureBlob(string sha256Hex) {
		if (!PictureSanitiser.IsValidHash(sha256Hex)) return;
		if (!NetworkManager.IsClient || NetworkManager.IsServer) return;
		if (!PictureCache.MarkRequestInFlight(sha256Hex)) return;

		FetchPictureBlobAsync(sha256Hex).Forget();
	}

	private static async UniTaskVoid FetchPictureBlobAsync(string sha256Hex) {
		try {
			PictureBlobFetchRpc rpc = new() { ImageHash = sha256Hex };
			await rpc.CallHost();

			if (!rpc.Found || rpc.Bytes == null || rpc.Bytes.Length == 0) {
				return;
			}

			if (!PictureSanitiser.ValidateUploadedBlob(rpc.Bytes, sha256Hex, out string err, useProtocolCaps: true)) {
				SignagePlugin.Log?.LogWarning($"Ignored invalid relayed picture blob: {err}");
				return;
			}

			PictureCache.StoreValidatedBlob(sha256Hex, rpc.Bytes);
		} catch (Exception ex) {
			SignagePlugin.Log?.LogWarning($"Picture fetch RPC failed for {sha256Hex}: {ex.Message}");
		} finally {
			PictureCache.ClearRequestInFlight(sha256Hex);
		}
	}
}

/// <summary>
/// Manages per-client picture upload policy broadcasts and rolling 1-minute upload/fetch rate limits.
/// </summary>
internal static class PicturePolicySync {
	private const int MaxFetchesPerMinute = 60;
	private const int PruneThreshold = 32;

	private static readonly RpcSessionScope SessionScope = new();
	private static readonly SlidingWindowRateLimiter<long> FetchLimiter = new(MaxFetchesPerMinute, 60.0, PruneThreshold);
	private static SlidingWindowRateLimiter<long> _uploadLimiter;

	/// <summary>Monotonically increasing counter incremented on each world unload or session reset.</summary>
	internal static int SessionGeneration => SessionScope.CurrentGeneration;

	/// <summary>Clears server picture policy overrides and per-host upload/fetch rate-limit windows on world unload.</summary>
	internal static void ClearSessionState() {
		SessionScope.Invalidate();
		SignageConfig.ClearServerPicturePolicy();
		_uploadLimiter?.Clear();
		FetchLimiter.Clear();
	}

	/// <summary>Sends each connected remote client its current effective upload policy.</summary>
	internal static void BroadcastClientPolicies() {
		if (!NetworkManager.IsServer) return;
		foreach (Client client in NetworkBase.Clients) {
			if (client == null || client.IsHost || client.state == ClientState.Disconnected) continue;
			SendPolicyToClient(client);
		}
	}

	/// <summary>Sends a single remote client its current effective upload policy.</summary>
	internal static void SendPolicyToClient(Client client) {
		if (!NetworkManager.IsServer || client == null || client.IsHost) return;
		new PicturePolicyMessage {
			AllowCustomUploads = SignageConfig.IsClientAllowedToUpload(client),
			MaxUploadBytes = SignageConfig.MaxUploadBytes.Value,
			MaxTextureDimension = SignageConfig.MaxTextureDimension.Value
		}.SendToClient(client);
	}

	/// <summary>Checks and records a per-client custom picture upload against the rolling 1-minute rate limit.</summary>
	internal static bool CheckUploadRateLimit(long clientId) {
		int maxPerMinute = Math.Max(1, SignageConfig.MaxUploadsPerMinute.Value);
		if (_uploadLimiter == null || _uploadLimiter.MaxEventsPerWindow != maxPerMinute) {
			_uploadLimiter = new SlidingWindowRateLimiter<long>(maxPerMinute, 60.0, PruneThreshold);
		}
		return _uploadLimiter.TryAcquire(clientId);
	}

	/// <summary>Checks and records a per-client picture blob fetch against the rolling 1-minute rate limit.</summary>
	internal static bool CheckFetchRateLimit(long clientId) => FetchLimiter.TryAcquire(clientId);
}
