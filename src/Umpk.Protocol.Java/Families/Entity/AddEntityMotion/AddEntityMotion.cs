namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Velocity impulse (<c>minecraft:add_entity_motion</c>, 26.4+).</summary>
        public static readonly PacketType<ClientboundAddEntityMotionPacket> AddEntityMotion =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("add_entity_motion"));
    }
}

/// <summary>Velocity impulse (26.4+). Vanilla adds it to the entity's current velocity, unlike <see cref="ClientboundSetEntityMotionPacket"/>, which replaces it. Explosion knockback arrives this way from 26.4.</summary>
/// <param name="EntityId">The entity to push.</param>
/// <param name="ImpulseRaw">The impulse in blocks per tick, as the raw low-precision vector block that <see cref="ClientboundSetEntityMotionPacket.ModernVelocityRaw"/> also carries.</param>
public sealed record ClientboundAddEntityMotionPacket(int EntityId, byte[] ImpulseRaw) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.AddEntityMotion;
}
