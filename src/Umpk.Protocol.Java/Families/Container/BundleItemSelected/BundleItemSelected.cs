namespace Umpk.Protocol.Java.Packets;

public static partial class ItemPackets
{
    public static partial class Serverbound
    {
        /// <summary>Select an item inside a bundle (<c>minecraft:bundle_item_selected</c>).</summary>
        public static readonly PacketType<ServerboundBundleItemSelectedPacket> BundleItemSelected =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("bundle_item_selected"));
    }
}

/// <summary>Select an item inside a bundle.</summary>
/// <param name="SlotId">The slot that holds the bundle.</param>
/// <param name="SelectedItemIndex">The index inside the bundle, or -1 for none.</param>
public sealed record ServerboundBundleItemSelectedPacket(int SlotId, int SelectedItemIndex) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => ItemPackets.Serverbound.BundleItemSelected;
}
