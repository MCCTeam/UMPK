using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Test instance status (26.3+): the status text and an optional size of three VarInts.</summary>
    internal static readonly PacketCodec<ClientboundTestInstanceBlockStatusPacket> TestInstanceBlockStatusV26_3 =
        PacketCodec<ClientboundTestInstanceBlockStatusPacket>.Of(
            static (ref PacketWriter w, ClientboundTestInstanceBlockStatusPacket p, PacketCodecContext _) =>
            {
                w.WriteComponent(p.Status, ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString);
                w.WriteOptionalStruct(p.Size, static (ref PacketWriter sw, BlockPos size) =>
                {
                    sw.WriteVarInt(size.X);
                    sw.WriteVarInt(size.Y);
                    sw.WriteVarInt(size.Z);
                });
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                Component status = r.ReadComponent(ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString);
                BlockPos? size = r.ReadOptionalStruct(static (ref PacketReader sr) => new BlockPos(sr.ReadVarInt(), sr.ReadVarInt(), sr.ReadVarInt()));
                return new ClientboundTestInstanceBlockStatusPacket(status, size);
            },
            WireShape.Of("component,opt(3*varint)"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareTestInstanceBlockStatus(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.TestInstanceBlockStatus)
            .MarkerFrom(
                JavaProtocols.V1_21_5,
                MarkerReason.NoConsumerWorthWriting,
                "Part of the 1.21.5 game-test instance-block tooling, which only a developer running the test framework drives, so no gameplay consumer would read it.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.TestInstanceBlockStatusV26_3);
    }
}
