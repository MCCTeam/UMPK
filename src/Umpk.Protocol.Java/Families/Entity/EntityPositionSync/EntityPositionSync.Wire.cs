using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.EntityCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>Entity position sync (1.21.2+): id, PositionMoveRotation, on-ground.</summary>
    public static readonly PacketCodec<ClientboundEntityPositionSyncPacket> EntityPositionSync =
        PacketCodec<ClientboundEntityPositionSyncPacket>.Of(
            static (ref PacketWriter w, ClientboundEntityPositionSyncPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                WritePositionMoveRotation(ref w, p.Values);
                w.WriteBool(p.OnGround);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundEntityPositionSyncPacket(r.ReadVarInt(), ReadPositionMoveRotation(ref r), r.ReadBool()));

    /// <summary>26.3 entity position sync (protocol 777): VarInt id, position path (ordinal 0 linear: three doubles; ordinal 1 stepped: VarInt count then three doubles plus a VarInt tick offset per knot), float yaw, float pitch, on-ground bool.</summary>
    public static readonly PacketCodec<ClientboundEntityPositionSyncPacket> EntityPositionSyncV26_3 =
        PathPositionSync(hasHeadYawAndStartFlag: false, WireShape.Of("varint,position_path,float,float,bool"));

    /// <summary>26.4 entity position sync (protocol 778): the 26.3 frame with a start-immediately bool closing a stepped path and a float head yaw between the pitch and the on-ground bool.</summary>
    public static readonly PacketCodec<ClientboundEntityPositionSyncPacket> EntityPositionSyncV26_4 =
        PathPositionSync(hasHeadYawAndStartFlag: true, WireShape.Of("varint,position_path_start,float,float,float,bool"));

    private static PacketCodec<ClientboundEntityPositionSyncPacket> PathPositionSync(bool hasHeadYawAndStartFlag, WireShape shape) =>
        PacketCodec<ClientboundEntityPositionSyncPacket>.Of(
            (ref PacketWriter w, ClientboundEntityPositionSyncPacket p, PacketCodecContext _) =>
            {
                if (p.Path is null)
                    throw new ProtocolViolationException(
                        "entity_position_sync requires the position path from 26.3; a bare position/move/rotation has no wire form there.");

                w.WriteVarInt(p.EntityId);
                WritePositionPath(ref w, p.Path, hasHeadYawAndStartFlag);
                w.WriteFloat(p.Values.YRot);
                w.WriteFloat(p.Values.XRot);
                if (hasHeadYawAndStartFlag)
                    w.WriteFloat(p.Path.HeadYRot ?? throw new ProtocolViolationException("26.4 entity_position_sync requires the head yaw."));

                w.WriteBool(p.OnGround);
            },
            (ref PacketReader r, PacketCodecContext _) =>
            {
                int id = r.ReadVarInt();
                EntityPositionPath path = ReadPositionPath(ref r, hasHeadYawAndStartFlag);
                float yaw = r.ReadFloat();
                float pitch = r.ReadFloat();
                float? headYaw = hasHeadYawAndStartFlag ? r.ReadFloat() : null;
                bool onGround = r.ReadBool();
                Vec3d destination = path switch
                {
                    EntityPositionPath.Linear linear => linear.Position,
                    EntityPositionPath.Stepped stepped when stepped.Steps.Count > 0 =>
                        stepped.Steps[^1].Position,
                    _ => new Vec3d(0, 0, 0),
                };
                return new ClientboundEntityPositionSyncPacket(
                    id, new PositionMoveRotation(destination, new Vec3d(0, 0, 0), yaw, pitch), onGround)
                {
                    Path = hasHeadYawAndStartFlag ? path with { HeadYRot = headYaw } : path,
                };
            },
            shape);

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareEntityPositionSync(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.EntityPositionSync)
            .From(JavaEras.WideIds, EntityMoveCodecs.EntityPositionSync)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.EntityPositionSyncV26_3)
            .From(JavaProtocols.V26_4, EntityMoveCodecs.EntityPositionSyncV26_4);
    }
}
