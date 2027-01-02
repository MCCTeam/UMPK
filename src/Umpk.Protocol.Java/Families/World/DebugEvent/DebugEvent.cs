namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>A debug event (<c>minecraft:debug/event</c>).</summary>
        public static readonly PacketType<ClientboundDebugEventPacket> DebugEvent =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("debug/event"));
    }
}

/// <summary>A debug event.</summary>
/// <param name="SubscriptionId">The id in the <c>minecraft:debug_subscription</c> registry.</param>
/// <param name="Value">The undecoded event, whose form depends on the subscription.</param>
public sealed record ClientboundDebugEventPacket(int SubscriptionId, byte[] Value) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.DebugEvent;
}
