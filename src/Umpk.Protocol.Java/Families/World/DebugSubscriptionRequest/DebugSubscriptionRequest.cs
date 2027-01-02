namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>The debug subscriptions that the client wants (<c>minecraft:debug_subscription_request</c>).</summary>
        public static readonly PacketType<ServerboundDebugSubscriptionRequestPacket> DebugSubscriptionRequest =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("debug_subscription_request"));
    }
}

/// <summary>The debug subscriptions that the client wants.</summary>
/// <param name="SubscriptionIds">Ids in the <c>minecraft:debug_subscription</c> registry, at most 32.</param>
public sealed record ServerboundDebugSubscriptionRequestPacket(IReadOnlyList<int> SubscriptionIds) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.DebugSubscriptionRequest;
}
