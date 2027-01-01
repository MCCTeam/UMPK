using Umpk.Protocol.Java.Packets;
using static Umpk.Protocol.Java.Codecs.EntityCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>Velocity impulse (26.4+): entity id VarInt, then the low-precision vector block that <c>set_entity_motion</c> uses.</summary>
    public static readonly PacketCodec<ClientboundAddEntityMotionPacket> AddEntityMotionV26_4 =
        PacketCodec<ClientboundAddEntityMotionPacket>.Of(
            static (ref PacketWriter w, ClientboundAddEntityMotionPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteBytes(p.ImpulseRaw);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundAddEntityMotionPacket(r.ReadVarInt(), ReadLpVec3(ref r)),
            WireShape.Of("varint,lp_vec3"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareAddEntityMotion(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.AddEntityMotion)
            .From(JavaProtocols.V26_4, EntityMoveCodecs.AddEntityMotionV26_4);
    }
}
