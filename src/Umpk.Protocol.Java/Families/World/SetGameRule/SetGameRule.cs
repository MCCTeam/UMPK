namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Ask the server to change game rules (<c>minecraft:set_game_rule</c>).</summary>
        public static readonly PacketType<ServerboundSetGameRulePacket> SetGameRule =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_game_rule"));
    }
}

/// <summary>Ask the server to change game rules. A vanilla server ignores the request from a player without operator rights, and tells every operator about each rule that it changed.</summary>
/// <param name="Values">Each game rule id with its new value in text form, in wire order.</param>
public sealed record ServerboundSetGameRulePacket(IReadOnlyList<KeyValuePair<Identifier, string>> Values) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.SetGameRule;
}
