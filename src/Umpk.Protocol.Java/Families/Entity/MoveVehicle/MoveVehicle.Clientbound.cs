namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Server correction of the vehicle the player controls (<c>minecraft:move_vehicle</c>).</summary>
        public static readonly PacketType<ClientboundMoveVehiclePacket> MoveVehicle =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("move_vehicle"));
    }
}

/// <summary>Server correction of the vehicle the player controls.</summary>
/// <param name="X">The vehicle X coordinate.</param>
/// <param name="Y">The vehicle Y coordinate.</param>
/// <param name="Z">The vehicle Z coordinate.</param>
/// <param name="Yaw">The vehicle yaw in degrees.</param>
/// <param name="Pitch">The vehicle pitch in degrees.</param>
public sealed record ClientboundMoveVehiclePacket(double X, double Y, double Z, float Yaw, float Pitch) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.MoveVehicle;
}
