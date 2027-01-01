using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.EntityCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>1.8 relative move (byte deltas).</summary>
    public static readonly PacketCodec<ClientboundMoveEntityPosPacket> MoveEntityPosV1_8 =
        PacketCodec<ClientboundMoveEntityPosPacket>.Of(
            static (ref PacketWriter w, ClientboundMoveEntityPosPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteSByte((sbyte)p.DeltaX);
                w.WriteSByte((sbyte)p.DeltaY);
                w.WriteSByte((sbyte)p.DeltaZ);
                w.WriteBool(p.OnGround);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundMoveEntityPosPacket(r.ReadVarInt(), r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), r.ReadBool()));

    /// <summary>Modern relative move (short deltas).</summary>
    public static readonly PacketCodec<ClientboundMoveEntityPosPacket> MoveEntityPosV1_9 =
        PacketCodec<ClientboundMoveEntityPosPacket>.Of(
            static (ref PacketWriter w, ClientboundMoveEntityPosPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteShort(p.DeltaX);
                w.WriteShort(p.DeltaY);
                w.WriteShort(p.DeltaZ);
                w.WriteBool(p.OnGround);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundMoveEntityPosPacket(r.ReadVarInt(), r.ReadShort(), r.ReadShort(), r.ReadShort(), r.ReadBool()));

    /// <summary>26.3 relative move (protocol 777): VarInt id and the shared stepped deltas, with no trailing bool (on-ground rides the properties word). Evidence: a live 26.3 one-step frame leaves exactly one trailing byte under the legacy codec, and the sibling pos-rot packet's oracle shows the same stepped VecDelta with the ground bit folded into properties.</summary>
    public static readonly PacketCodec<ClientboundMoveEntityPosPacket> MoveEntityPosV26_3 =
        SteppedMoveEntityPos(hasStartFlag: false, WireShape.Of("varint,varint,varint*(varint,short,short,short)"));

    /// <summary>26.4 relative move (protocol 778): the 26.3 frame with a start-immediately bool ahead of the steps. A zero-step frame is unchanged.</summary>
    public static readonly PacketCodec<ClientboundMoveEntityPosPacket> MoveEntityPosV26_4 =
        SteppedMoveEntityPos(hasStartFlag: true, WireShape.Of("varint,varint,bool,varint*(varint,short,short,short)"));

    private static PacketCodec<ClientboundMoveEntityPosPacket> SteppedMoveEntityPos(bool hasStartFlag, WireShape shape) =>
        PacketCodec<ClientboundMoveEntityPosPacket>.Of(
            (ref PacketWriter w, ClientboundMoveEntityPosPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                WriteSteppedDeltas(ref w, p.Steps, p.DeltaX, p.DeltaY, p.DeltaZ, p.OnGround, hasStartFlag ? p.StartImmediately : null);
            },
            (ref PacketReader r, PacketCodecContext _) =>
            {
                int id = r.ReadVarInt();
                (IReadOnlyList<EntityMoveStep> steps, short dx, short dy, short dz, bool onGround, bool startImmediately) =
                    ReadSteppedDeltas(ref r, hasStartFlag);
                return new ClientboundMoveEntityPosPacket(id, dx, dy, dz, onGround)
                {
                    Steps = steps,
                    StartImmediately = startImmediately,
                };
            },
            shape);

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareMoveEntityPos(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.MoveEntityPos)
            .From(JavaProtocols.V1_8, EntityMoveCodecs.MoveEntityPosV1_8)
            .From(JavaProtocols.V1_9, EntityMoveCodecs.MoveEntityPosV1_9)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.MoveEntityPosV26_3)
            .From(JavaProtocols.V26_4, EntityMoveCodecs.MoveEntityPosV26_4)
            .AliasedAs(Identifier.Minecraft("move_entity_position"));
    }
}
