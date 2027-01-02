namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>A debug sample that the client subscribed to (<c>minecraft:debug_sample</c>).</summary>
        public static readonly PacketType<ClientboundDebugSamplePacket> DebugSample =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("debug_sample"));
    }
}

/// <summary>A debug sample that the client subscribed to.</summary>
/// <param name="Sample">The sample values.</param>
/// <param name="SampleType">The sample type. 0 is the tick time.</param>
public sealed record ClientboundDebugSamplePacket(IReadOnlyList<long> Sample, int SampleType) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.DebugSample;
}
