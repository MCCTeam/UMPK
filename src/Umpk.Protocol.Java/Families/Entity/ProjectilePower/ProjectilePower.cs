namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Change the acceleration of a projectile (<c>minecraft:projectile_power</c>).</summary>
        public static readonly PacketType<ClientboundProjectilePowerPacket> ProjectilePower =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("projectile_power"));
    }
}

/// <summary>Change the acceleration of a projectile.</summary>
/// <param name="EntityId">The projectile entity id.</param>
/// <param name="AccelerationPower">The acceleration per tick.</param>
public sealed record ClientboundProjectilePowerPacket(int EntityId, double AccelerationPower) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.ProjectilePower;
}
