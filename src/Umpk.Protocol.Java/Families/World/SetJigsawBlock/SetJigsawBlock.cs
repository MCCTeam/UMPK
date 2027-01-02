using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Configure a jigsaw block (<c>minecraft:set_jigsaw_block</c>).</summary>
        public static readonly PacketType<ServerboundSetJigsawBlockPacket> SetJigsawBlock =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_jigsaw_block"));
    }
}

/// <summary>Configure a jigsaw block.</summary>
/// <param name="Position">The jigsaw block position.</param>
/// <param name="Name">The name of this jigsaw.</param>
/// <param name="Target">The name of the jigsaw to attach to.</param>
/// <param name="Pool">The template pool.</param>
/// <param name="FinalState">The block state that replaces the jigsaw.</param>
/// <param name="Joint">The joint type: <c>rollable</c> or <c>aligned</c>.</param>
/// <param name="SelectionPriority">The selection priority.</param>
/// <param name="PlacementPriority">The placement priority.</param>
public sealed record ServerboundSetJigsawBlockPacket(BlockPos Position, Identifier Name, Identifier Target, Identifier Pool, string FinalState, string Joint, int SelectionPriority, int PlacementPriority) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.SetJigsawBlock;
}
