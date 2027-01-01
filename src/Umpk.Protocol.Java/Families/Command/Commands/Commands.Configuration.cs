namespace Umpk.Protocol.Java.Packets;

public static partial class LoginFamilyPackets
{
    public static partial class Config
    {
        /// <summary>The server command tree (<c>minecraft:commands</c>), clientbound, 26.4+.</summary>
        public static readonly PacketType<ClientboundConfigCommandsPacket> Commands =
            new(ProtocolPhase.Configuration, PacketFlow.Clientbound, Identifier.Minecraft("commands"));
    }
}

/// <summary>Configuration declare-commands (26.4+): the same body as <see cref="ClientboundCommandsPacket"/>. The client keeps the tree when it enters play.</summary>
public sealed record ClientboundConfigCommandsPacket(CommandTreeData Tree) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginFamilyPackets.Config.Commands;
}
