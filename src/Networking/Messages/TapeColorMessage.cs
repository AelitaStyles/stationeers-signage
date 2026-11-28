using System;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using LaunchPadBooster.Networking;
using Signage.Paint;
using Signage.Tape;

namespace Signage.Networking.Messages;

/// <summary>
/// Network message synchronising secondary stripe colour and phosphor channels on tape strips and rolls.
/// </summary>
public sealed class TapeColorMessage : INetworkMessage {
	public long ThingId;
	public int SecondaryColorIndex = -1;
	public byte PrimaryPhosphor;
	public byte SecondaryPhosphor;

	public void Serialize(RocketBinaryWriter writer) {
		writer.WriteInt64(ThingId);
		writer.WriteInt32(SecondaryColorIndex);
		writer.WriteByte(PrimaryPhosphor);
		writer.WriteByte(SecondaryPhosphor);
	}

	public void Deserialize(RocketBinaryReader reader) {
		ThingId = reader.ReadInt64();
		SecondaryColorIndex = reader.ReadInt32();
		PrimaryPhosphor = reader.ReadByte();
		SecondaryPhosphor = reader.ReadByte();
	}

	public void Process(long hostId) {
		Thing thing = Thing.Find<Thing>(ThingId);
		ITapeColorChannels target = thing != null ? thing.GetComponent<ITapeColorChannels>() : null;
		if (target == null) return;

		int secIdx = target.SupportsSecondary ? SecondaryColorIndex : -1;
		PhosphorColorId p1 = Enum.IsDefined(typeof(PhosphorColorId), PrimaryPhosphor) ? (PhosphorColorId)PrimaryPhosphor : PhosphorColorId.None;
		PhosphorColorId p2 = target.SupportsSecondary && Enum.IsDefined(typeof(PhosphorColorId), SecondaryPhosphor)
			? (PhosphorColorId)SecondaryPhosphor
			: PhosphorColorId.None;

		target.SecondaryColorIndex = secIdx;
		target.PrimaryPhosphor = p1;
		target.SecondaryPhosphor = p2;
		target.RefreshColors();

		if (NetworkManager.IsServer) {
			SecondaryColorIndex = secIdx;
			PrimaryPhosphor = (byte)p1;
			SecondaryPhosphor = (byte)p2;
			this.SendAll(hostId);
		}
	}
}
