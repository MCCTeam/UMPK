using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityStateCodecs
{
    /// <summary>Player death (26.3+): the player entity id and the death message.</summary>
    internal static readonly PacketCodec<ClientboundPlayerCombatKillPacket> PlayerCombatKillV26_3 =
        PacketCodec<ClientboundPlayerCombatKillPacket>.Of(
            static (ref PacketWriter w, ClientboundPlayerCombatKillPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.PlayerId);
                w.WriteComponent(p.Message, ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundPlayerCombatKillPacket(r.ReadVarInt(), r.ReadComponent(ComponentWireEra.Modern, NbtWireFormat.JavaRootTagOrString)),
            WireShape.Of("varint,component"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlayerCombatKill(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.PlayerCombatKill)
            .From(JavaProtocols.V26_3, EntityStateCodecs.PlayerCombatKillV26_3);
    }
}
