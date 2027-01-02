using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>Highlight a position of a game test (<c>minecraft:game_test_highlight_pos</c>).</summary>
        public static readonly PacketType<ClientboundGameTestHighlightPosPacket> GameTestHighlightPos =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("game_test_highlight_pos"));
    }
}

/// <summary>Highlight a position of a game test.</summary>
/// <param name="AbsolutePos">The world position.</param>
/// <param name="RelativePos">The position relative to the test structure.</param>
public sealed record ClientboundGameTestHighlightPosPacket(BlockPos AbsolutePos, BlockPos RelativePos) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.GameTestHighlightPos;
}
