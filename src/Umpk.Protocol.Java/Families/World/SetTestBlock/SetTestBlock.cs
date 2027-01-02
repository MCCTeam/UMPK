using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Configure a test block (<c>minecraft:set_test_block</c>).</summary>
        public static readonly PacketType<ServerboundSetTestBlockPacket> SetTestBlock =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_test_block"));
    }
}

/// <summary>Configure a test block.</summary>
/// <param name="Position">The test block position.</param>
/// <param name="Mode">The mode: 0 start, 1 log, 2 fail, 3 accept.</param>
/// <param name="Message">The message of the block.</param>
public sealed record ServerboundSetTestBlockPacket(BlockPos Position, int Mode, string Message) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.SetTestBlock;
}
