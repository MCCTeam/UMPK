using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    private const int StructureDataMaxLength = 128;

    private const int MaxStructureExtent = 48;

    private static BlockPos ReadClampedBytes(ref PacketReader r, int min) => new(
        Math.Clamp(r.ReadSByte(), min, MaxStructureExtent),
        Math.Clamp(r.ReadSByte(), min, MaxStructureExtent),
        Math.Clamp(r.ReadSByte(), min, MaxStructureExtent));

    private static void WriteSignedBytes(ref PacketWriter w, BlockPos value)
    {
        w.WriteSByte(checked((sbyte)value.X));
        w.WriteSByte(checked((sbyte)value.Y));
        w.WriteSByte(checked((sbyte)value.Z));
    }

    /// <summary>Structure block edit (26.3+): the position, action, mode, name, offset and size as signed bytes, mirror, rotation, data, integrity, seed and a flags byte (ignore entities 1, show air 2, show bounding box 4, strict 8). Vanilla clamps the offset, size and integrity, wraps the rotation around and refuses an unknown action, mode or mirror.</summary>
    internal static readonly PacketCodec<ServerboundSetStructureBlockPacket> SetStructureBlockV26_3 =
        PacketCodec<ServerboundSetStructureBlockPacket>.Of(
            static (ref PacketWriter w, ServerboundSetStructureBlockPacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteVarInt(p.Action);
                w.WriteVarInt(p.Mode);
                w.WriteString(p.Name);
                WriteSignedBytes(ref w, p.Offset);
                WriteSignedBytes(ref w, p.Size);
                w.WriteVarInt(p.Mirror);
                w.WriteVarInt(p.Rotation);
                w.WriteString(p.Data, StructureDataMaxLength);
                w.WriteFloat(p.Integrity);
                w.WriteVarLong(p.Seed);
                w.WriteByte((byte)((p.IgnoreEntities ? 1 : 0) | (p.ShowAir ? 2 : 0) | (p.ShowBoundingBox ? 4 : 0) | (p.Strict ? 8 : 0)));
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos position = r.ReadBlockPos(BlockPosLayout.Packed114);
                int action = r.ReadOrdinal(4);
                int mode = r.ReadOrdinal(4);
                string name = r.ReadString();
                BlockPos offset = ReadClampedBytes(ref r, -MaxStructureExtent);
                BlockPos size = ReadClampedBytes(ref r, 0);
                int mirror = r.ReadOrdinal(3);
                int rotation = r.ReadWrappedId(4);
                string data = r.ReadString(StructureDataMaxLength);
                float integrity = Math.Clamp(r.ReadFloat(), 0f, 1f);
                long seed = r.ReadVarLong();
                byte flags = r.ReadByte();
                return new ServerboundSetStructureBlockPacket(
                    position, action, mode, name, offset, size, mirror, rotation, data,
                    IgnoreEntities: (flags & 1) != 0, ShowAir: (flags & 2) != 0, ShowBoundingBox: (flags & 4) != 0, Strict: (flags & 8) != 0,
                    integrity, seed);
            },
            WireShape.Of("block_pos,2*varint,string,3*sbyte,3*sbyte,2*varint,string128,float,varlong,byte"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetStructureBlock(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.SetStructureBlock)
            .From(JavaProtocols.V26_3, WorldBlockCodecs.SetStructureBlockV26_3);
    }
}
