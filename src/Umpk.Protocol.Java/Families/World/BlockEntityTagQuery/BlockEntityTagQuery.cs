using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Ask for the NBT of a block entity (<c>minecraft:block_entity_tag_query</c>).</summary>
        public static readonly PacketType<ServerboundBlockEntityTagQueryPacket> BlockEntityTagQuery =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("block_entity_tag_query"));
    }
}

/// <summary>Ask for the NBT of a block entity.</summary>
/// <param name="TransactionId">The id that the reply repeats.</param>
/// <param name="Position">The block position.</param>
public sealed record ServerboundBlockEntityTagQueryPacket(int TransactionId, BlockPos Position) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.BlockEntityTagQuery;
}
