namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>The player entered combat (<c>minecraft:player_combat_enter</c>).</summary>
        public static readonly PacketType<ClientboundPlayerCombatEnterPacket> PlayerCombatEnter =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("player_combat_enter"));
    }
}

/// <summary>The player entered combat.</summary>
public sealed record ClientboundPlayerCombatEnterPacket() : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.PlayerCombatEnter;
}
