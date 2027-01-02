using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Game rule values (26.3+): a counted map of rule id to value text.</summary>
    internal static readonly PacketCodec<ClientboundGameRuleValuesPacket> GameRuleValuesV26_3 =
        PacketCodec<ClientboundGameRuleValuesPacket>.Of(
            static (ref PacketWriter w, ClientboundGameRuleValuesPacket p, PacketCodecContext _) =>
            {
                w.WriteList(p.Values, static (ref PacketWriter vw, KeyValuePair<Identifier, string> value) =>
                {
                    vw.WriteString(value.Key.ToString());
                    vw.WriteString(value.Value);
                });
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                return new ClientboundGameRuleValuesPacket(r.ReadList(static (ref PacketReader vr) =>
                    new KeyValuePair<Identifier, string>(Identifier.Parse(vr.ReadString()), vr.ReadString())));
            },
            WireShape.Of("varint*(identifier,string)"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareGameRuleValues(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.GameRuleValues)
            .From(JavaProtocols.V26_3, WorldStateCodecs.GameRuleValuesV26_3);
    }
}
