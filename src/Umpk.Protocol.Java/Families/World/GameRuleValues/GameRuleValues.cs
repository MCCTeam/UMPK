namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>The game rule values that the server sends to an operator (<c>minecraft:game_rule_values</c>).</summary>
        public static readonly PacketType<ClientboundGameRuleValuesPacket> GameRuleValues =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("game_rule_values"));
    }
}

/// <summary>The game rule values that the server sends to an operator.</summary>
/// <param name="Values">Each game rule id with its value in text form, in wire order.</param>
public sealed record ClientboundGameRuleValuesPacket(IReadOnlyList<KeyValuePair<Identifier, string>> Values) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.GameRuleValues;
}
