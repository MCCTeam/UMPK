namespace Umpk.Protocol.Java.Packets;

public static partial class ItemPackets
{
    public static partial class Serverbound
    {
        /// <summary>Choose the effects of a beacon (<c>minecraft:set_beacon</c>).</summary>
        public static readonly PacketType<ServerboundSetBeaconPacket> SetBeacon =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_beacon"));
    }
}

/// <summary>Choose the effects of a beacon.</summary>
/// <param name="PrimaryEffectId">The primary effect registry id, or null for none.</param>
/// <param name="SecondaryEffectId">The secondary effect registry id, or null for none.</param>
public sealed record ServerboundSetBeaconPacket(int? PrimaryEffectId, int? SecondaryEffectId) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => ItemPackets.Serverbound.SetBeacon;
}
