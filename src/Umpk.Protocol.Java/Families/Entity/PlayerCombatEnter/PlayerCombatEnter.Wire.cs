using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityStateCodecs
{
    /// <summary>Combat start (26.3+): no body.</summary>
    internal static readonly PacketCodec<ClientboundPlayerCombatEnterPacket> PlayerCombatEnterV26_3 =
        PacketCodec<ClientboundPlayerCombatEnterPacket>.Of(
            static (ref PacketWriter _, ClientboundPlayerCombatEnterPacket _, PacketCodecContext _) => { },
            static (ref PacketReader _, PacketCodecContext _) => new ClientboundPlayerCombatEnterPacket(),
            WireShape.Of("empty"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlayerCombatEnter(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.PlayerCombatEnter)
            .From(JavaProtocols.V26_3, EntityStateCodecs.PlayerCombatEnterV26_3);
    }
}
