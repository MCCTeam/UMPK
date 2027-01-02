using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Steps that a minecart moves through on its track (<c>minecraft:move_minecart_along_track</c>).</summary>
        public static readonly PacketType<ClientboundMoveMinecartAlongTrackPacket> MoveMinecartAlongTrack =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("move_minecart_along_track"));
    }
}

/// <summary>Steps that a minecart moves through on its track.</summary>
/// <param name="EntityId">The minecart entity id.</param>
/// <param name="Steps">The steps in travel order.</param>
public sealed record ClientboundMoveMinecartAlongTrackPacket(int EntityId, IReadOnlyList<MinecartStep> Steps) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.MoveMinecartAlongTrack;
}

/// <summary>One step of a minecart's movement along its track.</summary>
/// <param name="Position">The position at this step.</param>
/// <param name="Movement">The velocity at this step.</param>
/// <param name="Yaw">The yaw in degrees.</param>
/// <param name="Pitch">The pitch in degrees.</param>
/// <param name="Weight">The share of the interpolation time that this step takes.</param>
public sealed record MinecartStep(Vec3d Position, Vec3d Movement, float Yaw, float Pitch, float Weight);
