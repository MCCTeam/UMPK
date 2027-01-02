using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Generate the structure of a jigsaw block (<c>minecraft:jigsaw_generate</c>).</summary>
        public static readonly PacketType<ServerboundJigsawGeneratePacket> JigsawGenerate =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("jigsaw_generate"));
    }
}

/// <summary>Generate the structure of a jigsaw block.</summary>
/// <param name="Position">The jigsaw block position.</param>
/// <param name="Levels">The maximum depth.</param>
/// <param name="KeepJigsaws">Whether the jigsaw blocks stay.</param>
public sealed record ServerboundJigsawGeneratePacket(BlockPos Position, int Levels, bool KeepJigsaws) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.JigsawGenerate;
}
