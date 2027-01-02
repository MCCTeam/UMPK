using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>A debug value of a chunk (<c>minecraft:debug/chunk_value</c>).</summary>
        public static readonly PacketType<ClientboundDebugChunkValuePacket> DebugChunkValue =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("debug/chunk_value"));
    }
}

/// <summary>A debug value of a chunk.</summary>
/// <param name="Position">The chunk position.</param>
/// <param name="SubscriptionId">The id in the <c>minecraft:debug_subscription</c> registry.</param>
/// <param name="Value">The undecoded value, whose form depends on the subscription, or null when the server cleared it.</param>
public sealed record ClientboundDebugChunkValuePacket(ChunkPos Position, int SubscriptionId, byte[]? Value) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.DebugChunkValue;
}
