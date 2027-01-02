using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Animation (<c>minecraft:animate</c>).</summary>
        public static readonly PacketType<ClientboundAnimatePacket> Animate =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("animate"));
    }
}

// Events

/// <summary>Animation: entity id, unsigned action byte.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="Action">The action: 0 main-hand swing, 2 wake up, 3 off-hand swing, 4 critical hit, 5 magic critical hit. The numbers mean the same on every protocol. The codec translates the renumbered ids of 26.3, which has no swing actions.</param>
public sealed record ClientboundAnimatePacket(int EntityId, byte Action) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.Animate;
}
