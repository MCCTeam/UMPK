using Umpk.Game.Players;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Game mode request (26.3+): the game mode VarInt.</summary>
    internal static readonly PacketCodec<ServerboundChangeGameModePacket> ChangeGameModeV26_3 =
        PacketCodec<ServerboundChangeGameModePacket>.Of(
            static (ref PacketWriter w, ServerboundChangeGameModePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt((int)p.Mode);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int mode = r.ReadVarInt();

                // Vanilla maps an out-of-range id to survival.
                return new ServerboundChangeGameModePacket(mode is >= 0 and <= 3 ? (GameMode)mode : GameMode.Survival);
            },
            WireShape.Of("varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareChangeGameMode(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.ChangeGameMode)
            .From(JavaProtocols.V26_3, WorldStateCodecs.ChangeGameModeV26_3);
    }
}
