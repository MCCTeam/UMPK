using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Low disk space warning (26.3+): no body.</summary>
    internal static readonly PacketCodec<ClientboundLowDiskSpaceWarningPacket> LowDiskSpaceWarningV26_3 =
        PacketCodec<ClientboundLowDiskSpaceWarningPacket>.Of(
            static (ref PacketWriter _, ClientboundLowDiskSpaceWarningPacket _, PacketCodecContext _) => { },
            static (ref PacketReader _, PacketCodecContext _) => new ClientboundLowDiskSpaceWarningPacket(),
            WireShape.Of("empty"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareLowDiskSpaceWarning(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.LowDiskSpaceWarning)
            .From(JavaProtocols.V26_3, WorldStateCodecs.LowDiskSpaceWarningV26_3);
    }
}
