using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    /// <summary>Test instance action (26.3+): the position, the action, then the block data: optional test id, size, rotation, ignore-entities flag, status and optional error. Vanilla reads an unknown action or status as the first one and wraps the rotation around.</summary>
    internal static readonly PacketCodec<ServerboundTestInstanceBlockActionPacket> TestInstanceBlockActionV26_3 =
        PacketCodec<ServerboundTestInstanceBlockActionPacket>.Of(
            static (ref PacketWriter w, ServerboundTestInstanceBlockActionPacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteVarInt(p.Action);
                w.WriteOptionalStruct(p.Test, static (ref PacketWriter tw, Identifier test) => tw.WriteString(test.ToString()));
                w.WriteVarInt(p.Size.X);
                w.WriteVarInt(p.Size.Y);
                w.WriteVarInt(p.Size.Z);
                w.WriteVarInt(p.Rotation);
                w.WriteBool(p.IgnoreEntities);
                w.WriteVarInt(p.Status);
                w.WriteOptional(p.ErrorMessage, static (ref PacketWriter mw, Component message) => mw.WriteComponent(message, ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString));
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                return new ServerboundTestInstanceBlockActionPacket(
                    r.ReadBlockPos(BlockPosLayout.Packed114),
                    r.ReadIdOrFirst(7),
                    r.ReadOptionalStruct(static (ref PacketReader tr) => Identifier.Parse(tr.ReadString())),
                    new BlockPos(r.ReadVarInt(), r.ReadVarInt(), r.ReadVarInt()),
                    r.ReadWrappedId(4),
                    r.ReadBool(),
                    r.ReadIdOrFirst(3),
                    r.ReadOptional(static (ref PacketReader mr) => mr.ReadComponent(ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString)));
            },
            WireShape.Of("block_pos,varint,opt_identifier,3*varint,varint,bool,varint,opt_component"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareTestInstanceBlockAction(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.TestInstanceBlockAction)
            .MarkerFrom(
                JavaProtocols.V1_21_5,
                MarkerReason.NoConsumerWorthWriting,
                "The client half of the 1.21.5 game-test instance-block tooling. Only a developer running the test framework drives it, so nothing a client session would send.")
            .From(JavaProtocols.V26_3, WorldBlockCodecs.TestInstanceBlockActionV26_3);
    }
}
