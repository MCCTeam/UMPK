namespace Umpk.Protocol.Java.Packets;

public static partial class LoginPackets
{
    public static partial class Clientbound
    {
        /// <summary>Connection-option switch (<c>minecraft:apply_options</c>, 26.4+).</summary>
        public static readonly PacketType<ClientboundApplyOptionsPacket> ApplyOptions =
            new(ProtocolPhase.Login, PacketFlow.Clientbound, Identifier.Minecraft("apply_options"));
    }
}

/// <summary>Connection-option switch (26.4+). Every later clientbound byte uses the named options. The client answers with <see cref="ServerboundOptionsAppliedPacket"/>, and every serverbound byte after that answer uses them too.</summary>
/// <param name="Options">The options to switch on.</param>
public sealed record ClientboundApplyOptionsPacket(LoginConnectionOptions Options) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginPackets.Clientbound.ApplyOptions;
}

/// <summary>The byte-pipeline options a 26.4+ login packet can switch on.</summary>
[Flags]
public enum LoginConnectionOptions : byte
{
    /// <summary>No option.</summary>
    None = 0,

    /// <summary>AES-CFB8 encryption with the keys from the key exchange.</summary>
    Encryption = 1,

    /// <summary>zlib compression with the threshold from <see cref="ClientboundSetupCompressionPacket"/>.</summary>
    Compression = 2,
}
