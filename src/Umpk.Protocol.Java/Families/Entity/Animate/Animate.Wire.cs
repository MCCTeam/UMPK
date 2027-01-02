using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.EntityCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityStateCodecs
{
    // 26.3 numbers wake up, critical hit and magic critical hit 0 to 2, where earlier versions use 2, 4 and 5. Later ids have no meaning yet and move above the earlier range, so they stay distinct and encode back.
    private const int RenumberedActions = 3;

    private static byte ReadActionV26_3(byte wire) => wire switch
    {
        0 => 2,
        1 => 4,
        2 => 5,
        <= byte.MaxValue - RenumberedActions => (byte)(wire + RenumberedActions),
        _ => throw new ProtocolViolationException($"Animation action {wire} is not defined."),
    };

    private static byte WriteActionV26_3(byte action) => action switch
    {
        2 => 0,
        4 => 1,
        5 => 2,
        >= 2 * RenumberedActions => (byte)(action - RenumberedActions),
        _ => throw new ProtocolViolationException($"Animation action {action} does not exist from 26.3."),
    };

    /// <summary>Animation (1.8-26.2): entity id VarInt, action byte.</summary>
    public static readonly PacketCodec<ClientboundAnimatePacket> Animate =
        PacketCodec<ClientboundAnimatePacket>.Of(
            static (ref PacketWriter w, ClientboundAnimatePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteByte(p.Action);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundAnimatePacket(r.ReadVarInt(), r.ReadByte()));

    /// <summary>Animation (26.3+): the same fields with the renumbered action ids.</summary>
    internal static readonly PacketCodec<ClientboundAnimatePacket> AnimateV26_3 =
        PacketCodec<ClientboundAnimatePacket>.Of(
            static (ref PacketWriter w, ClientboundAnimatePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteByte(WriteActionV26_3(p.Action));
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundAnimatePacket(r.ReadVarInt(), ReadActionV26_3(r.ReadByte())),
            WireShape.Of("varint,action_v26_3"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareAnimate(PacketBindings bindings)
    {
        // One layout on every protocol: VarInt entity id + action byte. 26.3 removes the swings and renumbers the other actions.
        bindings.Packet(EntityPackets.Clientbound.Animate)
            .From(JavaProtocols.V1_8, EntityStateCodecs.Animate)
            .From(JavaProtocols.V26_3, EntityStateCodecs.AnimateV26_3);
    }
}
