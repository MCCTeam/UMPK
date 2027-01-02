namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Set or change the rotation of the player (<c>minecraft:player_rotation</c>).</summary>
        public static readonly PacketType<ClientboundPlayerRotationPacket> PlayerRotation =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("player_rotation"));
    }
}

/// <summary>Set or change the rotation of the player.</summary>
/// <param name="Yaw">The yaw, or the yaw change when <paramref name="RelativeYaw"/> is set.</param>
/// <param name="RelativeYaw">Whether the yaw adds to the current one.</param>
/// <param name="Pitch">The pitch, or the pitch change when <paramref name="RelativePitch"/> is set.</param>
/// <param name="RelativePitch">Whether the pitch adds to the current one.</param>
public sealed record ClientboundPlayerRotationPacket(float Yaw, bool RelativeYaw, float Pitch, bool RelativePitch) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.PlayerRotation;
}
