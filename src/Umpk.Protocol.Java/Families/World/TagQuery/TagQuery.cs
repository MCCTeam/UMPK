using Umpk.Nbt;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>The NBT that answers a block entity or entity query (<c>minecraft:tag_query</c>).</summary>
        public static readonly PacketType<ClientboundTagQueryPacket> TagQuery =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("tag_query"));
    }
}

/// <summary>The NBT that answers a block entity or entity query.</summary>
/// <param name="TransactionId">The id from the query.</param>
/// <param name="Tag">The NBT, or null when the target has none.</param>
public sealed record ClientboundTagQueryPacket(int TransactionId, NbtCompound? Tag) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.TagQuery;
}
