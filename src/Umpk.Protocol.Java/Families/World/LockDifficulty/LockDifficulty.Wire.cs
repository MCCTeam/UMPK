using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Difficulty lock (26.3+): the locked flag.</summary>
    internal static readonly PacketCodec<ServerboundLockDifficultyPacket> LockDifficultyV26_3 =
        PacketCodec<ServerboundLockDifficultyPacket>.Of(
            static (ref PacketWriter w, ServerboundLockDifficultyPacket p, PacketCodecContext _) =>
            {
                w.WriteBool(p.Locked);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ServerboundLockDifficultyPacket(r.ReadBool()),
            WireShape.Of("bool"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareLockDifficulty(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.LockDifficulty)
            .From(JavaProtocols.V26_3, WorldStateCodecs.LockDifficultyV26_3);
    }
}
