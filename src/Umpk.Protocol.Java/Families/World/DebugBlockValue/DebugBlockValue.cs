using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>A debug value of a block position (<c>minecraft:debug/block_value</c>).</summary>
        public static readonly PacketType<ClientboundDebugBlockValuePacket> DebugBlockValue =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("debug/block_value"));
    }
}

/// <summary>A debug value of a block position.</summary>
/// <param name="Position">The block position.</param>
/// <param name="SubscriptionId">The id in the <c>minecraft:debug_subscription</c> registry.</param>
/// <param name="Value">The undecoded value, whose form depends on the subscription, or null when the server cleared it.</param>
public sealed record ClientboundDebugBlockValuePacket(BlockPos Position, int SubscriptionId, byte[]? Value) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.DebugBlockValue;
}
