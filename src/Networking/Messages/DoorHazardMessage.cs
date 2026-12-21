// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Structures;
using LaunchPadBooster.Networking;
using Signage.Doors;
using Signage.Paint;
using Stationeers.ModKit;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising per-side Hazard Tape overlays on supported doors.
/// </summary>
public sealed class DoorHazardMessage : INetworkMessage {
	/// <summary>Reference ID of the target door.</summary>
	public long ThingId { get; set; }

	/// <summary>Whether hazard tape is enabled on the front face.</summary>
	public bool FrontEnabled { get; set; }

	/// <summary>Front primary stripe colour swatch index.</summary>
	public int FrontPrimaryColor { get; set; } = -1;

	/// <summary>Front secondary stripe colour swatch index.</summary>
	public int FrontSecondaryColor { get; set; } = -1;

	/// <summary>Front primary stripe phosphor variant.</summary>
	public byte FrontPrimaryPhosphor { get; set; }

	/// <summary>Front secondary stripe phosphor variant.</summary>
	public byte FrontSecondaryPhosphor { get; set; }

	/// <summary>Whether hazard tape is enabled on the back face.</summary>
	public bool BackEnabled { get; set; }

	/// <summary>Back primary stripe colour swatch index.</summary>
	public int BackPrimaryColor { get; set; } = -1;

	/// <summary>Back secondary stripe colour swatch index.</summary>
	public int BackSecondaryColor { get; set; } = -1;

	/// <summary>Back primary stripe phosphor variant.</summary>
	public byte BackPrimaryPhosphor { get; set; }

	/// <summary>Back secondary stripe phosphor variant.</summary>
	public byte BackSecondaryPhosphor { get; set; }

	/// <inheritdoc />
	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteBoolean(FrontEnabled);
		writer.WriteInt32(FrontPrimaryColor);
		writer.WriteInt32(FrontSecondaryColor);
		writer.WriteByte(FrontPrimaryPhosphor);
		writer.WriteByte(FrontSecondaryPhosphor);
		writer.WriteBoolean(BackEnabled);
		writer.WriteInt32(BackPrimaryColor);
		writer.WriteInt32(BackSecondaryColor);
		writer.WriteByte(BackPrimaryPhosphor);
		writer.WriteByte(BackSecondaryPhosphor);
	}

	/// <inheritdoc />
	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		FrontEnabled = reader.ReadBoolean();
		FrontPrimaryColor = reader.ReadInt32();
		FrontSecondaryColor = reader.ReadInt32();
		FrontPrimaryPhosphor = reader.ReadByte();
		FrontSecondaryPhosphor = reader.ReadByte();
		BackEnabled = reader.ReadBoolean();
		BackPrimaryColor = reader.ReadInt32();
		BackSecondaryColor = reader.ReadInt32();
		BackPrimaryPhosphor = reader.ReadByte();
		BackSecondaryPhosphor = reader.ReadByte();
	}

	/// <inheritdoc />
	public void Process(long clientId) {
		if (NetworkManager.IsServer) {
			return;
		}
		if (!ThingLifetime.TryFindAlive(ThingId, out Door door) || !DoorHazardOverlay.IsSupported(door)) {
			return;
		}

		DoorHazardState state = new() {
			Front = new DoorHazardSideState {
				Enabled = FrontEnabled,
				PrimaryColor = DoorHazardSideState.SanitiseColorIndex(FrontPrimaryColor),
				SecondaryColor = DoorHazardSideState.SanitiseColorIndex(FrontSecondaryColor),
				PrimaryPhosphor = PhosphorPalette.Sanitize(FrontPrimaryPhosphor),
				SecondaryPhosphor = PhosphorPalette.Sanitize(FrontSecondaryPhosphor)
			},
			Back = new DoorHazardSideState {
				Enabled = BackEnabled,
				PrimaryColor = DoorHazardSideState.SanitiseColorIndex(BackPrimaryColor),
				SecondaryColor = DoorHazardSideState.SanitiseColorIndex(BackSecondaryColor),
				PrimaryPhosphor = PhosphorPalette.Sanitize(BackPrimaryPhosphor),
				SecondaryPhosphor = PhosphorPalette.Sanitize(BackSecondaryPhosphor)
			}
		};

		DoorHazardOverlay.Set(door, state, broadcast: false);
	}
}
