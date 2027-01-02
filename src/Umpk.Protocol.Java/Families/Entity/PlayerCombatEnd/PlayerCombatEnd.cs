namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>The player left combat (<c>minecraft:player_combat_end</c>).</summary>
        public static readonly PacketType<ClientboundPlayerCombatEndPacket> PlayerCombatEnd =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("player_combat_end"));
    }
}

/// <summary>The player left combat.</summary>
/// <param name="Duration">How long the combat lasted, in ticks.</param>
public sealed record ClientboundPlayerCombatEndPacket(int Duration) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.PlayerCombatEnd;
}
