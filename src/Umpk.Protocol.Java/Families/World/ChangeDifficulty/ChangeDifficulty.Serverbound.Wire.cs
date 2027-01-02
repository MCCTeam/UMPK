using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Difficulty request (26.3+): the difficulty VarInt.</summary>
    internal static readonly PacketCodec<ServerboundChangeDifficultyPacket> ServerboundChangeDifficultyV26_3 =
        PacketCodec<ServerboundChangeDifficultyPacket>.Of(
            static (ref PacketWriter w, ServerboundChangeDifficultyPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.Difficulty);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int difficulty = r.ReadVarInt();
                return difficulty is >= 0 and <= 3
                    ? new ServerboundChangeDifficultyPacket((byte)difficulty)
                    : throw new ProtocolViolationException($"Difficulty {difficulty} is outside the 0-3 range.");
            },
            WireShape.Of("varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareServerboundChangeDifficulty(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.ChangeDifficulty)
            .From(JavaProtocols.V26_3, WorldStateCodecs.ServerboundChangeDifficultyV26_3);
    }
}
