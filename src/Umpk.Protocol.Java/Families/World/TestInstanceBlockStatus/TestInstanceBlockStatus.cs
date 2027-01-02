using Umpk.Geometry;
using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>Status text of a game test instance block (<c>minecraft:test_instance_block_status</c>).</summary>
        public static readonly PacketType<ClientboundTestInstanceBlockStatusPacket> TestInstanceBlockStatus =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("test_instance_block_status"));
    }
}

/// <summary>Status text of a game test instance block.</summary>
/// <param name="Status">The status text.</param>
/// <param name="Size">The structure size, or null when it is unknown.</param>
public sealed record ClientboundTestInstanceBlockStatusPacket(Component Status, BlockPos? Size) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.TestInstanceBlockStatus;
}
