namespace Umpk.Protocol.Java.Packets;

public static partial class LoginPackets
{
    public static partial class Serverbound
    {
        /// <summary>Connection-option acknowledgement (<c>minecraft:options_applied</c>, 26.4+).</summary>
        public static readonly PacketType<ServerboundOptionsAppliedPacket> OptionsApplied =
            new(ProtocolPhase.Login, PacketFlow.Serverbound, Identifier.Minecraft("options_applied"));
    }
}

/// <summary>Connection-option acknowledgement (26.4+). It is the last serverbound frame written without the options that <see cref="ClientboundApplyOptionsPacket"/> named.</summary>
public sealed record ServerboundOptionsAppliedPacket : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginPackets.Serverbound.OptionsApplied;
}
