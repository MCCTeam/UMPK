namespace Umpk.Protocol.Java.Packets;

public static partial class ItemPackets
{
    public static partial class Clientbound
    {
        /// <summary>Open the inventory of a mount (<c>minecraft:mount_screen_open</c>).</summary>
        public static readonly PacketType<ClientboundMountScreenOpenPacket> MountScreenOpen =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("mount_screen_open"));
    }
}

/// <summary>Open the inventory of a mount.</summary>
/// <param name="ContainerId">The container id.</param>
/// <param name="InventoryColumns">The number of chest columns.</param>
/// <param name="EntityId">The mount entity id.</param>
public sealed record ClientboundMountScreenOpenPacket(int ContainerId, int InventoryColumns, int EntityId) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => ItemPackets.Clientbound.MountScreenOpen;
}
