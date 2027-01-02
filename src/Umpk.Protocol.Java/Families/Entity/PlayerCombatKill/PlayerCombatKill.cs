using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>A player died (<c>minecraft:player_combat_kill</c>).</summary>
        public static readonly PacketType<ClientboundPlayerCombatKillPacket> PlayerCombatKill =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("player_combat_kill"));
    }
}

/// <summary>A player died.</summary>
/// <param name="PlayerId">The entity id of the dead player.</param>
/// <param name="Message">The death message.</param>
public sealed record ClientboundPlayerCombatKillPacket(int PlayerId, Component Message) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.PlayerCombatKill;
}
