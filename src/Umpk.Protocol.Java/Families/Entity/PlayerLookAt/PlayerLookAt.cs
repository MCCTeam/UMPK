using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Turn the player toward a point or an entity (<c>minecraft:player_look_at</c>).</summary>
        public static readonly PacketType<ClientboundPlayerLookAtPacket> PlayerLookAt =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("player_look_at"));
    }
}

/// <summary>Turn the player toward a point or an entity.</summary>
/// <param name="FromAnchor">The part of the player that faces the target.</param>
/// <param name="Target">The target point. It is also the fallback when the entity is unknown.</param>
/// <param name="EntityId">The entity to face, or null to face the point.</param>
/// <param name="EntityAnchor">The part of the entity to face. <see cref="LookAnchor.Feet"/> when there is no entity.</param>
public sealed record ClientboundPlayerLookAtPacket(LookAnchor FromAnchor, Vec3d Target, int? EntityId, LookAnchor EntityAnchor) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.PlayerLookAt;
}

/// <summary>The point of an entity that a look direction starts from or ends at.</summary>
public enum LookAnchor
{
    /// <summary>The entity position, at its feet.</summary>
    Feet = 0,

    /// <summary>The eye position.</summary>
    Eyes = 1,
}
