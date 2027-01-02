using Umpk.Geometry;
using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Run an action of a test instance block (<c>minecraft:test_instance_block_action</c>).</summary>
        public static readonly PacketType<ServerboundTestInstanceBlockActionPacket> TestInstanceBlockAction =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("test_instance_block_action"));
    }
}

/// <summary>Run an action of a test instance block.</summary>
/// <param name="Position">The test instance block position.</param>
/// <param name="Action">The action: 0 init, 1 query, 2 set, 3 reset, 4 save, 5 export, 6 run.</param>
/// <param name="Test">The test instance, or null for none.</param>
/// <param name="Size">The structure size.</param>
/// <param name="Rotation">The rotation in clockwise quarter turns.</param>
/// <param name="IgnoreEntities">Whether entities are left out.</param>
/// <param name="Status">The test status: 0 cleared, 1 running, 2 finished.</param>
/// <param name="ErrorMessage">The error message, or null for none.</param>
public sealed record ServerboundTestInstanceBlockActionPacket(BlockPos Position, int Action, Identifier? Test, BlockPos Size, int Rotation, bool IgnoreEntities, int Status, Component? ErrorMessage) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.TestInstanceBlockAction;
}
