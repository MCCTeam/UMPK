using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Relative move (<c>minecraft:move_entity_pos</c> / 1.8 <c>move_entity_position</c>).</summary>
        public static readonly PacketType<ClientboundMoveEntityPosPacket> MoveEntityPos =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("move_entity_pos"));
    }
}

/// <summary>Relative move. 1.8 sends signed-byte deltas in 1/32-block units; 1.9+ sends signed shorts in 1/4096-block units. The record holds raw wire deltas; the entity applier selects the native coordinate scale and quantization.</summary>
public sealed record ClientboundMoveEntityPosPacket(int EntityId, short DeltaX, short DeltaY, short DeltaZ, bool OnGround) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.MoveEntityPos;

    /// <summary>The 26.3+ stepped deltas. Empty on older eras (and on 26.3 zero-step frames); the legacy delta fields mirror the first step where one exists so era-blind consumers keep working.</summary>
    public IReadOnlyList<EntityMoveStep> Steps { get; init; } = [];

    /// <summary>The 26.4+ flag that makes the receiver start the stepped path at once instead of finishing the one in progress. Always false on older eras and on zero-step frames, which do not carry it.</summary>
    public bool StartImmediately { get; init; }
}
