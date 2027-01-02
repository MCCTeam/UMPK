using Umpk.Protocol.Java.Packets;
using static Umpk.Protocol.Java.Codecs.WorldCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>Minecart track movement (26.3+): the entity id, then a counted list of position, movement, yaw, pitch and weight.</summary>
    internal static readonly PacketCodec<ClientboundMoveMinecartAlongTrackPacket> MoveMinecartAlongTrackV26_3 =
        PacketCodec<ClientboundMoveMinecartAlongTrackPacket>.Of(
            static (ref PacketWriter w, ClientboundMoveMinecartAlongTrackPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteList(p.Steps, static (ref PacketWriter sw, MinecartStep step) =>
                {
                    WriteVec3(ref sw, step.Position);
                    WriteVec3(ref sw, step.Movement);
                    sw.WriteAngle(step.Yaw);
                    sw.WriteAngle(step.Pitch);
                    sw.WriteFloat(step.Weight);
                });
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int entityId = r.ReadVarInt();
                MinecartStep[] steps = r.ReadList(static (ref PacketReader sr) =>
                    new MinecartStep(ReadVec3(ref sr), ReadVec3(ref sr), ReadSignedAngle(ref sr), ReadSignedAngle(ref sr), sr.ReadFloat()));
                return new ClientboundMoveMinecartAlongTrackPacket(entityId, steps);
            },
            WireShape.Of("varint,varint*(3*double,3*double,angle,angle,float)"));

    // Vanilla keeps the sign of the angle byte, so a pitch stays in the -180 to 180 range.
    private static float ReadSignedAngle(ref PacketReader r) => r.ReadSByte() * 360 / 256.0F;

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareMoveMinecartAlongTrack(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.MoveMinecartAlongTrack)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.MoveMinecartAlongTrackV26_3);
    }
}
