using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityStateCodecs
{
    /// <summary>Projectile power (26.3+): the entity id and the acceleration.</summary>
    internal static readonly PacketCodec<ClientboundProjectilePowerPacket> ProjectilePowerV26_3 =
        PacketCodec<ClientboundProjectilePowerPacket>.Of(
            static (ref PacketWriter w, ClientboundProjectilePowerPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteDouble(p.AccelerationPower);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundProjectilePowerPacket(r.ReadVarInt(), r.ReadDouble()),
            WireShape.Of("varint,double"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareProjectilePower(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.ProjectilePower)
            .From(JavaProtocols.V26_3, EntityStateCodecs.ProjectilePowerV26_3);
    }
}
