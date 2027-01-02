using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityServerboundCodecs
{
    /// <summary>Command minecart edit (26.3+): the entity id, the command and the track-output flag.</summary>
    internal static readonly PacketCodec<ServerboundSetCommandMinecartPacket> SetCommandMinecartV26_3 =
        PacketCodec<ServerboundSetCommandMinecartPacket>.Of(
            static (ref PacketWriter w, ServerboundSetCommandMinecartPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteString(p.Command);
                w.WriteBool(p.TrackOutput);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundSetCommandMinecartPacket(r.ReadVarInt(), r.ReadString(), r.ReadBool()),
            WireShape.Of("varint,string,bool"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetCommandMinecart(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Serverbound.SetCommandMinecart)
            .From(JavaProtocols.V26_3, EntityServerboundCodecs.SetCommandMinecartV26_3);
    }
}
