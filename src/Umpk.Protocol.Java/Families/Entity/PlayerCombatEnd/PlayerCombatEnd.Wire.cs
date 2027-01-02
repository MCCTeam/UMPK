using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityStateCodecs
{
    /// <summary>Combat end (26.3+): the duration VarInt.</summary>
    internal static readonly PacketCodec<ClientboundPlayerCombatEndPacket> PlayerCombatEndV26_3 =
        PacketCodec<ClientboundPlayerCombatEndPacket>.Of(
            static (ref PacketWriter w, ClientboundPlayerCombatEndPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.Duration);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundPlayerCombatEndPacket(r.ReadVarInt()),
            WireShape.Of("varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlayerCombatEnd(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.PlayerCombatEnd)
            .From(JavaProtocols.V26_3, EntityStateCodecs.PlayerCombatEndV26_3);
    }
}
