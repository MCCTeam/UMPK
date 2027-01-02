using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class ContainerCodecs
{
    /// <summary>Bundle selection (26.3+): the slot and the item index.</summary>
    internal static readonly PacketCodec<ServerboundBundleItemSelectedPacket> BundleItemSelectedV26_3 =
        PacketCodec<ServerboundBundleItemSelectedPacket>.Of(
            static (ref PacketWriter w, ServerboundBundleItemSelectedPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.SlotId);
                w.WriteVarInt(p.SelectedItemIndex);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int slotId = r.ReadVarInt();
                int index = r.ReadVarInt();
                return index >= -1
                    ? new ServerboundBundleItemSelectedPacket(slotId, index)
                    : throw new ProtocolViolationException($"Selected bundle item index {index} is below -1.");
            },
            WireShape.Of("varint,varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareBundleItemSelected(PacketBindings bindings)
    {
        bindings.Packet(ItemPackets.Serverbound.BundleItemSelected)
            .From(JavaProtocols.V26_3, ContainerCodecs.BundleItemSelectedV26_3);
    }
}
