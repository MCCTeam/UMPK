using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using static Umpk.Protocol.Java.Codecs.WorldCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    private static LookAnchor ReadLookAnchor(ref PacketReader r)
    {
        int id = r.ReadVarInt();
        return id is 0 or 1 ? (LookAnchor)id : throw new ProtocolViolationException($"Look anchor {id} is outside the 0-1 range.");
    }

    /// <summary>Look at (26.3+): the player anchor VarInt, the target point, then an optional entity id with its anchor VarInt.</summary>
    internal static readonly PacketCodec<ClientboundPlayerLookAtPacket> PlayerLookAtV26_3 =
        PacketCodec<ClientboundPlayerLookAtPacket>.Of(
            static (ref PacketWriter w, ClientboundPlayerLookAtPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt((int)p.FromAnchor);
                WriteVec3(ref w, p.Target);
                w.WriteBool(p.EntityId.HasValue);
                if (p.EntityId is { } entityId)
                {
                    w.WriteVarInt(entityId);
                    w.WriteVarInt((int)p.EntityAnchor);
                }
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                LookAnchor from = ReadLookAnchor(ref r);
                Vec3d target = ReadVec3(ref r);
                if (!r.ReadBool())
                    return new ClientboundPlayerLookAtPacket(from, target, EntityId: null, LookAnchor.Feet);

                int entityId = r.ReadVarInt();
                return new ClientboundPlayerLookAtPacket(from, target, entityId, ReadLookAnchor(ref r));
            },
            WireShape.Of("varint,3*double,bool,opt_varint,opt_varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlayerLookAt(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.PlayerLookAt)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.PlayerLookAtV26_3);
    }
}
