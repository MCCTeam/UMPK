using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary><c>ChestMenu</c>, <c>DispenserMenu</c> and <c>HopperMenu</c>: storage in front of the player's slots.</summary>
internal class StorageMenu(MenuFacts facts, int storageSlots) : MenuRules(facts)
{
    public override int PlayerStart => storageSlots;

    public override bool Route(ClickWork work, int slot) => slot < storageSlots
        ? ToPlayer(work, slot, reverse: true)
        : work.MoveTo(slot, 0, storageSlots);
}

/// <summary><c>ShulkerBoxMenu</c>: storage that refuses shulker boxes.</summary>
internal sealed class ShulkerBoxMenu(MenuFacts facts, int storageSlots) : StorageMenu(facts, storageSlots)
{
    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot >= PlayerStart || !MenuItems.IsShulkerBox(stack);
}

/// <summary><c>CrafterMenu</c>: a grid whose slots the player can disable, and a result slot behind the player's slots that only shows an item.</summary>
internal sealed class CrafterMenu(MenuFacts facts) : StorageMenu(facts, GridSlots)
{
    private const int GridSlots = 9;
    private const int Preview = GridSlots + PlayerSlots;

    public override int ResultSlot => Preview;

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        Preview => false,
        < GridSlots => Facts.Property(slot) is { } state ? state != 1 : null,
        _ => true,
    };

    public override bool? MayPickup(ClickWork work, int slot) => slot != Preview;

    public override bool GivesToDoubleClick(int slot) => true;
}

/// <summary><c>HorseInventoryMenu</c> and <c>NautilusInventoryMenu</c>: saddle, body armor, then the chest of the mount.</summary>
internal sealed class MountMenu(MenuFacts facts, int slotCount) : MenuRules(facts)
{
    private const int Saddle = 0;
    private const int BodyArmor = 1;
    private const int Chest = 2;
    private const int ChestRows = 3;

    /// <summary>The slots of the window for a mount with the given chest width.</summary>
    public static int SlotCount(int chestColumns) => Chest + (ChestRows * Math.Max(0, chestColumns)) + PlayerSlots;

    public override int PlayerStart => slotCount - PlayerSlots;

    public override int SlotLimit(int slot) => slot == BodyArmor ? 1 : base.SlotLimit(slot);

    // Which equipment fits depends on the kind, the age and the taming of the mount.
    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        Saddle or BodyArmor => MenuItems.IsMountEquipment(stack) ? null : false,
        _ => true,
    };

    // The armor of a mount can carry an enchantment that keeps it in place.
    public override bool? MayPickup(ClickWork work, int slot) => slot > BodyArmor || Facts.Creative ? true : MenuItems.IsBound(work.Get(slot)) switch { false => true, _ => null };

    public override bool Route(ClickWork work, int slot)
    {
        if (slot < PlayerStart)
            return ToPlayer(work, slot, reverse: true);
        if (work.Get(BodyArmor).IsEmpty && work.Allows(MayPlace(work, BodyArmor, work.Get(slot))))
            return work.MoveTo(slot, BodyArmor, BodyArmor + 1);
        if (work.Get(Saddle).IsEmpty && work.Allows(MayPlace(work, Saddle, work.Get(slot))))
            return work.MoveTo(slot, Saddle, Saddle + 1);
        if (work.MoveTo(slot, Chest, PlayerStart))
            return true;
        if (Era.MountSortsInventory)
            SortInventory(work, slot);
        return false;
    }
}

/// <summary><c>LecternMenu</c>: one book and no player slots.</summary>
internal sealed class LecternMenu(MenuFacts facts) : MenuRules(facts)
{
    public override int PlayerStart => -1;

    public override bool Route(ClickWork work, int slot) => false;
}
