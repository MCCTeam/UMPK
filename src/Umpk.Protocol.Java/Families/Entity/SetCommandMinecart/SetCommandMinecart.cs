namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Serverbound
    {
        /// <summary>Configure a command block minecart (<c>minecraft:set_command_minecart</c>).</summary>
        public static readonly PacketType<ServerboundSetCommandMinecartPacket> SetCommandMinecart =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("set_command_minecart"));
    }
}

/// <summary>Configure a command block minecart.</summary>
/// <param name="EntityId">The minecart entity id.</param>
/// <param name="Command">The command text.</param>
/// <param name="TrackOutput">Whether the last output is stored.</param>
public sealed record ServerboundSetCommandMinecartPacket(int EntityId, string Command, bool TrackOutput) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Serverbound.SetCommandMinecart;
}
