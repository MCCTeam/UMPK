using Umpk.Game.Players;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Serverbound
    {
        /// <summary>Ask for another game mode (<c>minecraft:change_game_mode</c>).</summary>
        public static readonly PacketType<ServerboundChangeGameModePacket> ChangeGameMode =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("change_game_mode"));
    }
}

/// <summary>Ask for another game mode.</summary>
/// <param name="Mode">The requested game mode.</param>
public sealed record ServerboundChangeGameModePacket(GameMode Mode) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Serverbound.ChangeGameMode;
}
