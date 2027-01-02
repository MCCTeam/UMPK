using Umpk.Geometry;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Configure a structure block (<c>minecraft:set_structure_block</c>).</summary>
        public static readonly PacketType<ServerboundSetStructureBlockPacket> SetStructureBlock =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_structure_block"));
    }
}

/// <summary>Configure a structure block.</summary>
/// <param name="Position">The structure block position.</param>
/// <param name="Action">What to do: 0 update, 1 save, 2 load, 3 scan.</param>
/// <param name="Mode">The mode: 0 save, 1 load, 2 corner, 3 data.</param>
/// <param name="Name">The structure name.</param>
/// <param name="Offset">The structure offset, from -48 to 48 on each axis.</param>
/// <param name="Size">The structure size, from 0 to 48 on each axis.</param>
/// <param name="Mirror">The mirror: 0 none, 1 left-right, 2 front-back.</param>
/// <param name="Rotation">The rotation in clockwise quarter turns.</param>
/// <param name="Data">The data tag, at most 128 characters.</param>
/// <param name="IgnoreEntities">Whether entities are left out.</param>
/// <param name="ShowAir">Whether invisible blocks show.</param>
/// <param name="ShowBoundingBox">Whether the outline shows.</param>
/// <param name="Strict">Whether placement skips block updates.</param>
/// <param name="Integrity">The share of blocks that is placed, from 0 to 1.</param>
/// <param name="Seed">The seed for the integrity choice.</param>
public sealed record ServerboundSetStructureBlockPacket(BlockPos Position, int Action, int Mode, string Name, BlockPos Offset, BlockPos Size, int Mirror, int Rotation, string Data, bool IgnoreEntities, bool ShowAir, bool ShowBoundingBox, bool Strict, float Integrity, long Seed) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.SetStructureBlock;
}
