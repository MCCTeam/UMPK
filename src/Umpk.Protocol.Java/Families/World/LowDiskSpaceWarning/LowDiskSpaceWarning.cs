namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>The server is short of disk space (<c>minecraft:low_disk_space_warning</c>).</summary>
        public static readonly PacketType<ClientboundLowDiskSpaceWarningPacket> LowDiskSpaceWarning =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("low_disk_space_warning"));
    }
}

/// <summary>The server is short of disk space.</summary>
public sealed record ClientboundLowDiskSpaceWarningPacket() : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.LowDiskSpaceWarning;
}
