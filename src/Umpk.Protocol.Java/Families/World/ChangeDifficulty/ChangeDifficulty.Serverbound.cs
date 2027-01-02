namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Ask for another difficulty (<c>minecraft:change_difficulty</c>).</summary>
        public static readonly PacketType<ServerboundChangeDifficultyPacket> ChangeDifficulty =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("change_difficulty"));
    }
}

/// <summary>Ask for another difficulty.</summary>
/// <param name="Difficulty">The difficulty: 0 peaceful, 1 easy, 2 normal, 3 hard.</param>
public sealed record ServerboundChangeDifficultyPacket(byte Difficulty) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.ChangeDifficulty;
}
