namespace Umpk.Protocol.Java.Packets;

public static partial class ConfigurationPackets
{
    public static partial class Clientbound
    {
        /// <summary>The server's code of conduct (<c>minecraft:code_of_conduct</c>, 1.21.9+).</summary>
        public static readonly PacketType<ClientboundCodeOfConductPacket> CodeOfConduct =
            new(ProtocolPhase.Configuration, PacketFlow.Clientbound, Identifier.Minecraft("code_of_conduct"));
    }

    public static partial class Serverbound
    {
        /// <summary>The acceptance of the code of conduct (<c>minecraft:accept_code_of_conduct</c>, 1.21.9+).</summary>
        public static readonly PacketType<ServerboundAcceptCodeOfConductPacket> AcceptCodeOfConduct =
            new(ProtocolPhase.Configuration, PacketFlow.Serverbound, Identifier.Minecraft("accept_code_of_conduct"));
    }
}

/// <summary>The code of conduct a player must accept before the server ends the configuration phase (1.21.9+).</summary>
/// <param name="Text">The text to show, in the language of the client information when the server has it.</param>
public sealed record ClientboundCodeOfConductPacket(string Text) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => ConfigurationPackets.Clientbound.CodeOfConduct;
}

/// <summary>Accepts the code of conduct (1.21.9+). Empty: there is no packet for a refusal, where the client disconnects.</summary>
public sealed record ServerboundAcceptCodeOfConductPacket : IPacket
{
    /// <inheritdoc />
    public PacketType Type => ConfigurationPackets.Serverbound.AcceptCodeOfConduct;
}
