namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>A debug value of an entity (<c>minecraft:debug/entity_value</c>).</summary>
        public static readonly PacketType<ClientboundDebugEntityValuePacket> DebugEntityValue =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("debug/entity_value"));
    }
}

/// <summary>A debug value of an entity.</summary>
/// <param name="EntityId">The entity id.</param>
/// <param name="SubscriptionId">The id in the <c>minecraft:debug_subscription</c> registry.</param>
/// <param name="Value">The undecoded value, whose form depends on the subscription, or null when the server cleared it.</param>
public sealed record ClientboundDebugEntityValuePacket(int EntityId, int SubscriptionId, byte[]? Value) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.DebugEntityValue;
}
