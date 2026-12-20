// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using Signage.Config;

namespace Signage.Networking;

/// <summary>
/// Serialises and applies per-client custom picture upload policy during the multiplayer join prefix.
/// </summary>
internal sealed class JoinPolicySerializer : IJoinPrefixSerializer {
	/// <inheritdoc />
	public void SerializeJoinPrefix(RocketBinaryWriter writer) {
		bool allowUploads = NetworkServer.JoiningClients.Count > 0
			? SignageConfig.IsClientAllowedToUpload(NetworkServer.JoiningClients.Peek())
			: SignageConfig.CustomUploadMode.Value != CustomUploadMode.Disabled;
		writer.WriteBoolean(allowUploads);
		writer.WriteInt32(SignageConfig.MaxUploadBytes.Value);
		writer.WriteInt32(SignageConfig.MaxTextureDimension.Value);
	}

	/// <inheritdoc />
	public void DeserializeJoinPrefix(RocketBinaryReader reader) {
		bool allowUploads = reader.ReadBoolean();
		int maxBytes = reader.ReadInt32();
		int maxDim = reader.ReadInt32();
		SignageConfig.ApplyServerPicturePolicy(allowUploads, maxBytes, maxDim);
	}
}
