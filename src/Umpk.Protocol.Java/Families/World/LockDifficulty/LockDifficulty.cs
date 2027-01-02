namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Lock or unlock the difficulty (<c>minecraft:lock_difficulty</c>).</summary>
        public static readonly PacketType<ServerboundLockDifficultyPacket> LockDifficulty =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("lock_difficulty"));
    }
}

/// <summary>Lock or unlock the difficulty.</summary>
/// <param name="Locked">Whether the difficulty is locked.</param>
public sealed record ServerboundLockDifficultyPacket(bool Locked) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.LockDifficulty;
}
