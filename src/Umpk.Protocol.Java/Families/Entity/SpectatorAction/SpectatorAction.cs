namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Serverbound
    {
        /// <summary>Spectate an entity, or stop (<c>minecraft:spectator_action</c>).</summary>
        public static readonly PacketType<ServerboundSpectatorActionPacket> SpectatorAction =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("spectator_action"));
    }
}

/// <summary>Spectate an entity, or stop.</summary>
/// <param name="EntityId">The entity to spectate, or null to stop.</param>
public sealed record ServerboundSpectatorActionPacket(int? EntityId) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Serverbound.SpectatorAction;
}
