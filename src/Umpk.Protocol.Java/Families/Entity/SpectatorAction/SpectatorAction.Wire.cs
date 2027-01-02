using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityServerboundCodecs
{
    /// <summary>Spectator action (26.3+): an optional VarInt, 0 for none and the entity id plus one otherwise.</summary>
    internal static readonly PacketCodec<ServerboundSpectatorActionPacket> SpectatorActionV26_3 =
        PacketCodec<ServerboundSpectatorActionPacket>.Of(
            static (ref PacketWriter w, ServerboundSpectatorActionPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId is { } entityId ? checked(entityId + 1) : 0);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int marker = r.ReadVarInt();
                return new ServerboundSpectatorActionPacket(marker == 0 ? null : marker - 1);
            },
            WireShape.Of("opt_varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSpectatorAction(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Serverbound.SpectatorAction)
            .From(JavaProtocols.V26_3, EntityServerboundCodecs.SpectatorActionV26_3);
    }
}
