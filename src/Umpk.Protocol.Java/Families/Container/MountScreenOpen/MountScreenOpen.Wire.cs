using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class ContainerCodecs
{
    /// <summary>Mount inventory (26.3+): the container id, the chest columns and the entity id as an int.</summary>
    internal static readonly PacketCodec<ClientboundMountScreenOpenPacket> MountScreenOpenV26_3 =
        PacketCodec<ClientboundMountScreenOpenPacket>.Of(
            static (ref PacketWriter w, ClientboundMountScreenOpenPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.ContainerId);
                w.WriteVarInt(p.InventoryColumns);
                w.WriteInt(p.EntityId);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundMountScreenOpenPacket(r.ReadVarInt(), r.ReadVarInt(), r.ReadInt()),
            WireShape.Of("varint,varint,int"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareMountScreenOpen(PacketBindings bindings)
    {
        bindings.Packet(ItemPackets.Clientbound.MountScreenOpen)
            .From(JavaProtocols.V26_3, ContainerCodecs.MountScreenOpenV26_3);
    }
}
