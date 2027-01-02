using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The predicted contents after a click equal what the vanilla menu class of the release computes. A window is written as <c>slot:item*count</c> entries separated by spaces; every slot that is not named is empty, and the expectation names the whole window. <c>^</c> is the cursor.</summary>
public sealed class InventoryMenuClickTests
{
    private const string Player = "player";

    public static TheoryData<int, string, int, string, string> QuickMoves() => new()
    {
        // InventoryMenu: main <-> hotbar, and the crafting grid, the armor and the offhand back into the main inventory first.
        { 776, Player, 9, "9:stone*10", "36:stone*10" },
        { 776, Player, 9, "9:stone*10 40:stone*60", "40:stone*64 36:stone*6" },
        { 776, Player, 36, "36:stone*10", "9:stone*10" },
        { 776, Player, 1, "1:stone*10", "9:stone*10" },
        { 776, Player, 5, "5:iron_helmet", "9:iron_helmet" },
        { 776, Player, 45, "45:shield", "9:shield" },
        // An item goes to its own equipment slot while that slot is empty.
        { 776, Player, 9, "9:iron_helmet", "5:iron_helmet" },
        { 776, Player, 36, "36:elytra", "6:elytra" },
        { 776, Player, 9, "9:diamond_leggings", "7:diamond_leggings" },
        { 776, Player, 40, "40:leather_boots", "8:leather_boots" },
        { 776, Player, 9, "9:shield", "45:shield" },
        { 776, Player, 9, "9:iron_helmet 5:golden_helmet", "36:iron_helmet 5:golden_helmet" },
        { 776, Player, 9, "9:carved_pumpkin*5", "5:carved_pumpkin 36:carved_pumpkin*4" },
        { 776, Player, 9, "9:saddle", "36:saddle" },
        { 754, Player, 9, "9:iron_helmet", "5:iron_helmet" },
        { 754, Player, 9, "9:shield", "45:shield" },
        // 1.8 equips only armor, 1.9 added the pumpkin, the skull and the elytra, and 1.10 the shield. Through 1.10.2 the whole stack moves past the slot limit.
        { 47, Player, 9, "9:iron_helmet", "5:iron_helmet" },
        { 47, Player, 9, "9:pumpkin*5", "36:pumpkin*5" },
        { 107, Player, 9, "9:pumpkin*5", "5:pumpkin*5" },
        { 110, Player, 9, "9:shield", "36:shield" },
        { 210, Player, 9, "9:shield", "45:shield" },
        { 340, Player, 9, "9:pumpkin*5", "5:pumpkin 36:pumpkin*4" },
        // Unstackable legacy items do not merge.
        { 340, Player, 9, "9:iron_sword 36:iron_sword", "37:iron_sword 36:iron_sword" },
        { 47, Player, 9, "9:snowball*10 36:snowball*12", "37:snowball*6 36:snowball*16" },

        // ChestMenu fills the player inventory from its last slot backwards.
        { 776, "generic_9x3", 0, "0:stone*10", "62:stone*10" },
        { 776, "generic_9x3", 0, "0:stone*10 30:stone*60", "30:stone*64 62:stone*6" },
        { 776, "generic_9x3", 27, "27:stone*10", "0:stone*10" },
        { 47, "chest", 0, "0:stone*10", "62:stone*10" },
        { 776, "generic_3x3", 0, "0:stone*10", "44:stone*10" },
        { 776, "hopper", 40, "40:stone*10", "0:stone*10" },
        { 776, "shulker_box", 27, "27:stone*10", "0:stone*10" },
        { 776, "shulker_box", 27, "27:shulker_box", "27:shulker_box" },
        { 754, "shulker_box", 27, "27:red_shulker_box", "27:red_shulker_box" },

        // CraftingMenu moves the player's items into the grid from 1.15.
        { 776, "crafting", 10, "10:stone*10", "1:stone*10" },
        { 498, "crafting", 10, "10:stone*10", "37:stone*10" },
        { 498, "crafting", 37, "37:stone*10", "10:stone*10" },
        { 340, "crafting_table", 1, "1:stone*10", "10:stone*10" },
        // One plank stack per craft; the run ends with an empty grid.
        { 776, "crafting", 0, "0:oak_planks*4 1:oak_log*3", "45:oak_planks*12" },
        { 340, "crafting_table", 0, "0:planks*4 1:log*3", "45:planks*12" },

        // AbstractFurnaceMenu.
        { 776, "furnace", 2, "2:iron_ingot*5", "38:iron_ingot*5" },
        { 776, "furnace", 1, "1:coal*5", "3:coal*5" },
        { 776, "furnace", 3, "3:raw_iron*5", "0:raw_iron*5" },
        { 776, "furnace", 3, "3:raw_iron*5 0:raw_gold", "3:raw_iron*5 0:raw_gold" },

        // BrewingStandMenu: three single bottles; fuel and reagents to their own slots.
        { 776, "brewing_stand", 5, "5:glass_bottle*5", "5:glass_bottle*2 0:glass_bottle 1:glass_bottle 2:glass_bottle" },
        { 754, "brewing_stand", 5, "5:glass_bottle*5", "32:glass_bottle*5" },
        { 776, "brewing_stand", 5, "5:blaze_powder*5", "4:blaze_powder*5" },
        { 776, "brewing_stand", 5, "5:nether_wart*5", "3:nether_wart*5" },
        { 776, "brewing_stand", 5, "5:stone*5", "3:stone*5" },
        { 765, "brewing_stand", 5, "5:stone*5", "32:stone*5" },
        { 754, "brewing_stand", 32, "32:cobblestone*5", "5:cobblestone*5" },
        { 776, "brewing_stand", 0, "0:potion", "40:potion" },

        // EnchantmentMenu puts one item in the item slot and lapis in the lapis slot.
        { 776, "enchantment", 2, "2:book*5", "2:book*4 0:book" },
        { 776, "enchantment", 2, "2:lapis_lazuli*5", "1:lapis_lazuli*5" },
        { 776, "enchantment", 2, "2:book*5 0:book", "2:book*5 0:book" },
        { 776, "enchantment", 1, "1:lapis_lazuli*5", "37:lapis_lazuli*5" },

        // ItemCombinerMenu: the anvil takes everything, in order, and never sorts the player inventory.
        { 776, "anvil", 3, "3:stone*5", "0:stone*5" },
        { 776, "anvil", 3, "3:stone*5 0:dirt", "1:stone*5 0:dirt" },
        { 776, "anvil", 3, "3:stone*5 0:dirt 1:dirt", "3:stone*5 0:dirt 1:dirt" },
        { 340, "anvil", 1, "1:stone*5", "3:stone*5" },

        // GrindstoneMenu accepts a damageable or an enchanted item.
        { 776, "grindstone", 3, "3:iron_sword", "0:iron_sword" },
        { 776, "grindstone", 3, "3:stone*5", "3:stone*5" },
        { 776, "grindstone", 3, "3:stone*5 0:iron_sword 1:iron_sword", "30:stone*5 0:iron_sword 1:iron_sword" },
        { 765, "grindstone", 3, "3:enchanted_book", "0:enchanted_book" },
        { 776, "grindstone", 3, "3:enchanted_book", "3:enchanted_book" },
        { 776, "grindstone", 2, "2:iron_sword 0:iron_sword 1:iron_sword", "38:iron_sword" },

        // SmithingMenu reads the property sets that the server sends from 1.21.2.
        { 776, "smithing", 4, "4:netherite_upgrade_smithing_template*3", "0:netherite_upgrade_smithing_template*3" },
        { 776, "smithing", 4, "4:diamond_sword", "1:diamond_sword" },
        { 776, "smithing", 4, "4:netherite_ingot*2", "2:netherite_ingot*2" },
        { 776, "smithing", 4, "4:stone*2", "31:stone*2" },

        // StonecutterMenu, LoomMenu and CartographyTableMenu.
        { 776, "stonecutter", 0, "0:stone*5", "2:stone*5" },
        { 776, "stonecutter", 1, "1:stone_slab*2 0:stone*3", "37:stone_slab*6" },
        { 776, "loom", 4, "4:white_banner*3", "0:white_banner*3" },
        { 774, "loom", 4, "4:red_dye*3", "1:red_dye*3" },
        { 776, "loom", 4, "4:creeper_banner_pattern", "2:creeper_banner_pattern" },
        { 776, "loom", 4, "4:stone*3", "31:stone*3" },
        { 776, "cartography_table", 3, "3:paper*3", "1:paper*3" },
        { 765, "cartography_table", 3, "3:filled_map*3", "0:filled_map*3" },
        { 776, "cartography_table", 3, "3:filled_map*3", "30:filled_map*3" },
        { 776, "cartography_table", 30, "30:stone*3", "3:stone*3" },

        // BeaconMenu takes a payment only as a single item.
        { 776, "beacon", 1, "1:emerald", "0:emerald" },
        { 776, "beacon", 1, "1:emerald*2", "28:emerald*2" },
        { 340, "beacon", 1, "1:emerald", "0:emerald" },
        { 776, "beacon", 1, "1:stone", "28:stone" },

        // MerchantMenu never fills its payment slots.
        { 776, "merchant", 3, "3:emerald*5", "30:emerald*5" },
        { 776, "merchant", 0, "0:emerald*5", "3:emerald*5" },

        // CrafterMenu.
        { 776, "crafter_3x3", 9, "9:stone*5", "0:stone*5" },
        { 776, "crafter_3x3", 0, "0:stone*5", "44:stone*5" },

        // The horse window of 1.8 to 1.13 has no main <-> hotbar move.
        { 340, "EntityHorse", 2, "2:stone*5", "2:stone*5" },
        { 340, "EntityHorse", 0, "0:saddle", "37:saddle" },

        { 776, "lectern", 0, "0:written_book", "0:written_book" },
    };

    [Theory]
    [MemberData(nameof(QuickMoves))]
    public async Task QuickMovePredictsTheVanillaMenu(int protocol, string menu, int slot, string before, string after)
    {
        var window = new Window(protocol, menu, before);

        ClickResult result = await window.Actions.QuickMoveAsync(slot);

        Assert.Equal(after.Split(' ').Order(StringComparer.Ordinal), window.Describe());
        Assert.False(result.TouchedServerAuthoritativeSlot);
        Assert.Equal(before.Split(' ').Except(after.Split(' ')).Concat(after.Split(' ').Except(before.Split(' '))).Select(SlotOf).Distinct().Order(), result.ChangedSlots.Select(change => change.Slot).Order());
    }

    /// <summary>Without the data for a decision the client predicts no move and marks the result, and the server's answer fills the window.</summary>
    [Theory]
    [InlineData(776, "furnace", 3, "3:coal*5")] // fuel values are not sent
    [InlineData(767, "furnace", 3, "3:raw_iron*5")] // recipes are opaque before 1.21.2
    [InlineData(776, "stonecutter", 2, "2:stone*5")]
    [InlineData(765, "smithing", 4, "4:stone*5")]
    [InlineData(340, "brewing_stand", 5, "5:nether_wart*5")]
    [InlineData(776, "crafting", 0, "0:cake 1:milk_bucket 2:milk_bucket 3:milk_bucket")] // the buckets stay
    [InlineData(776, "crafting", 0, "0:stick*4 1:oak_planks 4:oak_planks*2")] // what is left can match another recipe
    [InlineData(776, "merchant", 2, "2:emerald 0:paper*24")]
    public async Task QuickMoveWithAnUnknownDecisionPredictsNothing(int protocol, string menu, int slot, string before)
    {
        var window = new Window(protocol, menu, before);

        ClickResult result = await window.Actions.QuickMoveAsync(slot);

        Assert.Equal(before.Split(' ').Order(StringComparer.Ordinal), window.Describe());
        Assert.Empty(result.ChangedSlots);
        Assert.True(result.TouchedServerAuthoritativeSlot);
    }

    public static TheoryData<int, string, ClickAction, string, string> OtherClicks() => new()
    {
        // Slot.mayPlace refuses the cursor.
        { 776, Player, new ClickAction.Pickup(5, MouseButton.Left), "^:stone*5", "^:stone*5" },
        { 776, Player, new ClickAction.Pickup(5, MouseButton.Left), "^:carved_pumpkin*5", "5:carved_pumpkin ^:carved_pumpkin*4" },
        { 776, Player, new ClickAction.Pickup(5, MouseButton.Left), "5:iron_helmet ^:stone*5", "5:iron_helmet ^:stone*5" },
        { 776, Player, new ClickAction.Pickup(0, MouseButton.Left), "^:stone*5", "^:stone*5" },
        { 776, "shulker_box", new ClickAction.Pickup(0, MouseButton.Left), "^:shulker_box", "^:shulker_box" },
        { 776, "enchantment", new ClickAction.Pickup(0, MouseButton.Left), "^:book*5", "0:book ^:book*4" },
        { 776, "beacon", new ClickAction.Pickup(0, MouseButton.Left), "^:emerald*5", "0:emerald ^:emerald*4" },
        // A result container gives its whole stack, and the crafting grid pays one item for it.
        { 776, Player, new ClickAction.Pickup(0, MouseButton.Right), "0:oak_planks*4 1:oak_log", "^:oak_planks*4" },
        { 776, Player, new ClickAction.Pickup(0, MouseButton.Left), "0:oak_planks*4 1:oak_log*2 ^:oak_planks*61", "0:oak_planks*4 1:oak_log*2 ^:oak_planks*61" },
        // The number keys reach the hotbar of every window, and the offhand key reaches the offhand from 1.16.
        { 776, Player, new ClickAction.Swap(9, 2), "9:stone*5 38:dirt*3", "9:dirt*3 38:stone*5" },
        { 776, Player, new ClickAction.Swap(9, 40), "9:stone*5", "45:stone*5" },
        { 578, Player, new ClickAction.Swap(9, 40), "9:stone*5", "9:stone*5" },
        { 776, "generic_9x3", new ClickAction.Swap(0, 8), "0:stone*5", "62:stone*5" },
        { 776, Player, new ClickAction.Swap(5, 0), "36:stone*5", "36:stone*5" },
        { 776, "enchantment", new ClickAction.Swap(0, 0), "0:iron_sword 29:book*5", "0:book 29:book*4 30:iron_sword" },
        { 47, "chest", new ClickAction.Swap(0, 0), "0:stone*5 54:dirt*3", "54:stone*5 55:dirt*3" },
        // A double click takes from the whole window except the crafting result.
        { 776, Player, new ClickAction.PickupAll(20), "0:oak_planks*4 1:oak_log 9:oak_planks*3 ^:oak_planks*2", "0:oak_planks*4 1:oak_log ^:oak_planks*5" },
        { 776, "merchant", new ClickAction.PickupAll(20), "9:stone*3 ^:stone*2", "9:stone*3 ^:stone*2" },
        // A drag skips a slot that refuses the stack; the creative drag needs creative mode.
        { 776, Player, new ClickAction.Drag(DragStage.End, MouseButton.Left, Slots: [5, 9, 10]), "^:stone*6", "9:stone*3 10:stone*3" },
        { 776, Player, new ClickAction.Drag(DragStage.End, MouseButton.Middle, Slots: [9, 10]), "^:stone*6", "^:stone*6" },
        { 776, Player, new ClickAction.Drag(DragStage.End, MouseButton.Left, Slots: [9, 10, 11]), "^:stone*2", "9:stone 10:stone" },
        // A survival player cannot clone.
        { 776, Player, new ClickAction.CloneSlot(9), "9:stone*5", "9:stone*5" },
        // Throwing a result repeats from 1.21.2 while the same item comes back.
        { 776, Player, new ClickAction.Throw(0, true), "0:oak_planks*4 1:oak_log*2", "" },
        { 765, Player, new ClickAction.Throw(0, true), "0:oak_planks*4 1:oak_log*2", "0:oak_planks*4 1:oak_log" },
    };

    [Theory]
    [MemberData(nameof(OtherClicks))]
    public async Task ClickPredictsTheVanillaMenu(int protocol, string menu, ClickAction action, string before, string after)
    {
        var window = new Window(protocol, menu, before);

        ClickResult result = await window.Actions.ClickAsync(action);

        Assert.Equal(after.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal), window.Describe());
        Assert.False(result.TouchedServerAuthoritativeSlot);
    }

    [Fact]
    public async Task BindingCurseKeepsArmorInPlaceUnlessCreative()
    {
        var compound = new NbtCompound
        {
            ["Enchantments"] = new NbtList { new NbtCompound { ["id"] = new NbtString("minecraft:binding_curse"), ["lvl"] = new NbtShort(1) } },
        };
        foreach (bool creative in new[] { false, true })
        {
            var window = new Window(754, Player, "");
            if (creative)
                window.State.Self.GameMode = GameMode.Creative;
            window.State.Inventory.SetSlot(0, 5, window.Item("iron_helmet").With(DataComponents.LegacyNbt, new LegacyNbtComponent(compound)));

            await window.Actions.QuickMoveAsync(5);

            Assert.Equal([creative ? "9:iron_helmet" : "5:iron_helmet"], window.Describe());
        }
    }

    [Theory]
    [InlineData(1, "^:stone*5")]
    [InlineData(0, "0:stone*5")]
    public async Task DisabledCrafterSlotRefusesItems(int disabled, string expected)
    {
        var window = new Window(776, "crafter_3x3", "^:stone*5");
        window.State.Inventory.SetProperty(0, disabled);

        await window.Actions.ClickAsync(new ClickAction.Pickup(0, MouseButton.Left));

        Assert.Equal([expected], window.Describe());
    }

    [Theory]
    [InlineData(5, 5, true)]
    [InlineData(4, 5, false)]
    public async Task AnvilResultNeedsTheLevels(int level, int cost, bool taken)
    {
        var window = new Window(776, "anvil", "0:iron_sword 2:iron_sword");
        window.State.Self.ExperienceLevel = level;
        window.State.Inventory.SetProperty(0, cost);

        await window.Actions.QuickMoveAsync(2);

        Assert.Equal(taken ? ["38:iron_sword"] : ["0:iron_sword", "2:iron_sword"], window.Describe());
    }

    /// <summary>A bundle click depends on the bundle's contents, which the simulator does not model.</summary>
    [Fact]
    public async Task BundleClickIsNotPredicted()
    {
        var window = new Window(776, Player, "9:stone*5 ^:bundle");

        ClickResult result = await window.Actions.ClickAsync(new ClickAction.Pickup(9, MouseButton.Left));

        Assert.Equal(["9:stone*5", "^:bundle"], window.Describe());
        Assert.True(result.TouchedServerAuthoritativeSlot);
    }

    /// <summary>A quick-move returns to the click the original stack for a part that stays behind, and empty for a complete move. Through 1.10.2 it returns the first copy in both cases.</summary>
    [Theory]
    [InlineData(754, "9:stone*10", "")]
    [InlineData(340, "9:stone*10", "")]
    [InlineData(210, "9:stone*10", "stone*10")]
    [InlineData(47, "9:stone*10", "stone*10")]
    [InlineData(754, "9:iron_helmet 5:iron_helmet 36:stone 37:stone 38:stone 39:stone 40:stone 41:stone 42:stone 43:stone 44:stone", "")]
    [InlineData(754, "9:stone*10 36:stone*60 37:dirt 38:dirt 39:dirt 40:dirt 41:dirt 42:dirt 43:dirt 44:dirt", "stone*10")]
    public async Task LegacyQuickMoveCarriesTheStackVanillaReturns(int protocol, string before, string clicked)
    {
        var window = new Window(protocol, Player, before);

        await window.Actions.QuickMoveAsync(9);

        ServerboundContainerClickPacket sent = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(window.Sink.Packets));
        Assert.Equal(clicked, Format(sent.LegacyClickedItem ?? ItemStack.Empty));
    }

    /// <summary>Through 1.16.5 an accepted click hides the slots it changed, so an incomplete prediction has to carry a stack that vanilla never returns; the rejection brings the whole window.</summary>
    [Theory]
    [InlineData("furnace", "3:coal*5")]
    [InlineData("smithing", "3:stone*5")]
    public async Task LegacyIncompletePredictionAsksForTheWindow(string menu, string before)
    {
        var window = new Window(754, menu, before);

        await window.Actions.QuickMoveAsync(3);

        ServerboundContainerClickPacket sent = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(window.Sink.Packets));
        ItemStack clicked = Assert.IsType<ItemStack>(sent.LegacyClickedItem);
        Assert.Equal(6, clicked.Count);
    }

    /// <summary>Through 1.11.2 the server never sends a crafting result by itself, so a click that changes the grid has to ask for the whole window. Other clicks in the same window do not.</summary>
    [Theory]
    [InlineData(47, Player, 1, true)]
    [InlineData(47, "crafting_table", 9, true)]
    [InlineData(316, Player, 4, true)]
    [InlineData(316, "crafting_table", 1, true)]
    [InlineData(47, Player, 20, false)]
    [InlineData(47, "crafting_table", 20, false)]
    [InlineData(335, Player, 1, false)]
    [InlineData(335, "crafting_table", 1, false)]
    public async Task LegacyCraftingGridClickAsksForTheWindow(int protocol, string menu, int slot, bool asks)
    {
        var window = new Window(protocol, menu, "^:stone*10");

        ClickResult result = await window.Actions.ClickAsync(new ClickAction.Pickup(slot, MouseButton.Right));

        Assert.Equal(asks, result.TouchedServerAuthoritativeSlot);
        Assert.Equal([$"{slot}:stone", "^:stone*9"], window.Describe());
        ServerboundContainerClickPacket sent = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(window.Sink.Packets));
        Assert.Equal(asks, !(sent.LegacyClickedItem ?? ItemStack.Empty).IsEmpty);
    }

    /// <summary>Through 1.16.5 the server does not send the trade that a payment unlocked, because it holds back every slot that changed within an accepted click.</summary>
    [Theory]
    [InlineData(47, "villager", 0, true)]
    [InlineData(340, "villager", 1, true)]
    [InlineData(404, "villager", 0, true)]
    [InlineData(477, "merchant", 0, true)]
    [InlineData(754, "merchant", 1, true)]
    [InlineData(340, "villager", 20, false)]
    [InlineData(754, "merchant", 20, false)]
    [InlineData(755, "merchant", 0, false)]
    public async Task LegacyPaymentClickAsksForTheWindow(int protocol, string menu, int slot, bool asks)
    {
        var window = new Window(protocol, menu, "^:emerald*10");

        ClickResult result = await window.Actions.ClickAsync(new ClickAction.Pickup(slot, MouseButton.Right));

        Assert.Equal(asks, result.TouchedServerAuthoritativeSlot);
        Assert.Equal([$"{slot}:emerald", "^:emerald*9"], window.Describe());
    }

    /// <summary>Through 1.16.5 the server sends what changed within an accepted click only when the menu itself does so. The cartography table and the stonecutter send a result that they compute, but not that they clear one. The other menus with a result send both.</summary>
    [Theory]
    [InlineData(754, "smithing", "1:netherite_ingot ^:diamond_sword", 0, MouseButton.Left, false)]
    [InlineData(754, "smithing", "0:diamond_sword 1:netherite_ingot 2:netherite_sword", 1, MouseButton.Left, false)]
    [InlineData(754, "smithing", "0:diamond_sword 1:netherite_ingot 2:netherite_sword", 2, MouseButton.Left, false)]
    [InlineData(47, "anvil", "0:iron_sword 1:iron_ingot 2:iron_sword", 0, MouseButton.Left, false)]
    [InlineData(404, "anvil", "0:iron_sword 1:iron_ingot 2:iron_sword", 1, MouseButton.Left, false)]
    [InlineData(754, "anvil", "0:iron_sword 2:iron_sword ^:stone", 1, MouseButton.Left, false)]
    [InlineData(754, "anvil", "0:iron_sword ^:iron_ingot", 1, MouseButton.Left, false)]
    [InlineData(754, "cartography_table", "0:filled_map 1:paper 2:filled_map", 1, MouseButton.Left, true)]
    [InlineData(754, "cartography_table", "0:filled_map 1:paper*4 2:filled_map", 1, MouseButton.Right, false)]
    [InlineData(754, "cartography_table", "0:filled_map ^:paper", 1, MouseButton.Left, false)]
    [InlineData(754, "stonecutter", "0:stone*4 1:stone_slab", 0, MouseButton.Left, true)]
    [InlineData(498, "stonecutter", "0:stone*4 1:stone_slab ^:sandstone", 0, MouseButton.Left, true)]
    [InlineData(755, "stonecutter", "0:stone*4 1:stone_slab", 0, MouseButton.Left, false)]
    [InlineData(498, "cartography", "1:paper 0:filled_map 2:filled_map", 0, MouseButton.Left, true)]
    [InlineData(755, "cartography_table", "0:filled_map 1:paper 2:filled_map", 1, MouseButton.Left, false)]
    [InlineData(754, "stonecutter", "0:stone*4 1:stone_slab", 0, MouseButton.Right, false)]
    [InlineData(754, "stonecutter", "0:stone*4 1:stone_slab", 1, MouseButton.Left, false)]
    [InlineData(754, "stonecutter", "^:stone", 0, MouseButton.Left, false)]
    [InlineData(754, "grindstone", "0:iron_sword 1:iron_sword 2:iron_sword", 0, MouseButton.Left, false)]
    [InlineData(754, "loom", "0:white_banner 1:red_dye 3:white_banner", 1, MouseButton.Left, false)]
    public async Task LegacyInputClickAsksForTheWindowWhenItHidesTheResult(int protocol, string menu, string slots, int slot, MouseButton button, bool asks)
    {
        var window = new Window(protocol, menu, slots);

        ClickResult result = await window.Actions.ClickAsync(new ClickAction.Pickup(slot, button));

        Assert.Equal(asks, result.TouchedServerAuthoritativeSlot);
    }

    /// <summary>The lectern menu of 1.14 to 1.18.2 inherits a quickMoveStack that returns the slot's own stack, so the server never leaves the click loop.</summary>
    [Fact]
    public async Task LecternQuickMoveThatHangsTheServerIsRefused()
    {
        var window = new Window(758, "lectern", "0:written_book");

        await Assert.ThrowsAsync<InvalidOperationException>(() => window.Actions.QuickMoveAsync(0));
        Assert.Empty(window.Sink.Packets);
    }

    /// <summary>A menu without an offhand slot still swaps with the offhand, which the client keeps as slot 45 of the player window.</summary>
    [Fact]
    public async Task OffhandSwapInAnOpenChestChangesThePlayerWindow()
    {
        var window = new Window(776, "generic_9x3", "0:stone*10");
        window.State.Inventory.SetSlot(0, 45, window.Item("shield"));

        await window.Actions.ClickAsync(new ClickAction.Swap(0, 40));

        Assert.Equal(["0:shield"], window.Describe());
        Assert.Equal("stone*10", Format(window.State.Inventory.PlayerSlots[45]));
    }

    /// <summary>A cursor packet has no revision and vanilla always applies it. The server sends nothing for a correct click, so a value from before the click is news too.</summary>
    [Theory]
    [InlineData(765)]
    [InlineData(776)]
    public async Task CursorUpdateAfterAClickIsAlwaysApplied(int protocol)
    {
        var window = new Window(protocol, Player, "9:stone*10");
        InventoryState inventory = window.State.Inventory;
        await window.Actions.ClickAsync(new ClickAction.Pickup(9, MouseButton.Left));
        Assert.Equal(["^:stone*10"], window.Describe());

        inventory.ApplyAuthoritativeCursor(ItemStack.Empty);
        Assert.Empty(window.Describe());

        // A window of the revision that the click carried keeps the predicted slots, and it must not bring the old cursor back.
        ItemStack[] slots = [.. Enumerable.Repeat(ItemStack.Empty, 46)];
        slots[9] = window.Item("stone", 10);
        inventory.ApplyAuthoritativeContent(InventoryState.PlayerWindowId, slots, ItemStack.Empty, inventory.StateId);
        Assert.Empty(window.Describe());
    }

    /// <summary>The crafter menu adds its result slot behind the player's slots, so those are not the last 36 of the window.</summary>
    [Fact]
    public async Task CrafterWindowSharesThePlayerSlotsInFrontOfItsResult()
    {
        var window = new Window(776, "crafter_3x3", "0:stone*10 9:dirt");

        Assert.Equal("dirt", Format(window.State.Inventory.PlayerSlots[9]));
        await window.Actions.QuickMoveAsync(0);
        Assert.Equal("stone*10", Format(window.State.Inventory.PlayerSlots[44]));

        window.State.Inventory.SetSlot(0, 36, window.Item("bread"));
        Assert.Equal(["36:bread", "44:stone*10", "9:dirt"], window.Describe());
    }

    /// <summary>The window of a mount has the saddle and the armor slot, three slots per column and the player's slots. No menu type names it.</summary>
    [Theory]
    [InlineData(0, 38)]
    [InlineData(5, 53)]
    public async Task MountScreenOpensTheWindowOfTheMount(int columns, int slots)
    {
        var harness = new ApplierHarness(JavaVersions.All.Single(version => version.Version.Protocol == 777));
        harness.State.Registries = JavaGameData.Registries(777);
        int opened = 0;
        harness.Events.Subscribe<ContainerOpened>(e => opened = e.WindowId);

        await harness.ApplyAsync(new ClientboundMountScreenOpenPacket(4, columns, 99));

        Assert.Equal(4, opened);
        Assert.Equal(4, harness.State.Inventory.OpenWindowId);
        Assert.Equal(slots, harness.State.Inventory.ActiveSlotCount);
        Assert.Null(harness.State.Inventory.OpenContainerMenuType);
    }

    private static int SlotOf(string entry) => int.Parse(entry[..entry.IndexOf(':')], System.Globalization.CultureInfo.InvariantCulture);

    private static string Format(ItemStack stack) => stack.IsEmpty ? "" : stack.Count == 1 ? stack.Item.Id.Path : $"{stack.Item.Id.Path}*{stack.Count}";

    private sealed class Window
    {
        private static readonly Dictionary<string, int> MenuSlots = new()
        {
            ["generic_9x3"] = 63,
            ["chest"] = 63,
            ["generic_3x3"] = 45,
            ["hopper"] = 41,
            ["shulker_box"] = 63,
            ["crafting"] = 46,
            ["crafting_table"] = 46,
            ["furnace"] = 39,
            ["brewing_stand"] = 41,
            ["enchantment"] = 38,
            ["anvil"] = 39,
            ["grindstone"] = 39,
            ["smithing"] = 40,
            ["stonecutter"] = 38,
            ["loom"] = 40,
            ["cartography_table"] = 39,
            ["cartography"] = 39,
            ["beacon"] = 37,
            ["merchant"] = 39,
            ["villager"] = 39,
            ["crafter_3x3"] = 46,
            ["EntityHorse"] = 38,
            ["lectern"] = 1,
        };

        public Window(int protocol, string menu, string slots)
        {
            JavaVersion version = JavaVersions.All.Single(candidate => candidate.Version.Protocol == protocol);
            State = new ClientState(new ClientFeatures().Normalized()) { Registries = JavaGameData.Registries(protocol) };
            InstallTags();
            InstallRecipeSets(protocol);
            if (menu != Player)
            {
                string? legacy = protocol < 477 ? menu == "EntityHorse" ? menu : "minecraft:" + menu : null;
                int id = -1;
                if (legacy is null)
                {
                    Assert.True(State.Registries.MenuTypes.TryGet(Identifier.Minecraft(menu), out RegistryEntry<MenuTypeDefinition> entry), $"{menu} is not a menu of {protocol}");
                    id = entry.NetworkId;
                }
                State.Inventory.OpenContainer(1, menu == "smithing" && protocol < 762 ? 39 : MenuSlots[menu], id, null, legacy, MenuTypeResolver.Resolve(State.Registries, id, legacy));
                for (int property = 0; property < 9 && menu == "crafter_3x3"; property++)
                    State.Inventory.SetProperty(property, 0);
            }
            foreach (string entry in slots.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = entry[(entry.IndexOf(':') + 1)..].Split('*');
                ItemStack stack = Item(parts[0], parts.Length == 1 ? 1 : int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
                if (entry[0] == '^')
                    State.Inventory.Cursor = stack;
                else
                    State.Inventory.SetSlot(State.Inventory.OpenWindowId, SlotOf(entry), stack);
            }
            Actions = new InventoryActions(Sink, new ClientSessionServices
            {
                Version = version,
                Options = new ClientOptions(),
                Policies = new ClientPolicies(),
                State = State,
                Wire = new WireIndex(version),
                Logger = NullLogger.Instance,
                Scheduler = new Umpk.Hosting.ChannelSessionScheduler(),
            });
        }

        public RecordingSink Sink { get; } = new();
        public ClientState State { get; }
        public InventoryActions Actions { get; }

        public ItemStack Item(string name, int count = 1) => new(Entry(name), count);

        public IEnumerable<string> Describe()
        {
            InventoryState inventory = State.Inventory;
            var lines = new List<string>();
            for (int slot = 0; slot < inventory.ActiveSlotCount; slot++)
                if (!inventory.GetSlot(slot).IsEmpty)
                    lines.Add($"{slot}:{Format(inventory.GetSlot(slot))}");
            if (!inventory.Cursor.IsEmpty)
                lines.Add("^:" + Format(inventory.Cursor));
            return lines.Order(StringComparer.Ordinal);
        }

        private RegistryEntry<ItemDefinition> Entry(string name)
        {
            Assert.True(State.Registries!.Items.TryGet(Identifier.Minecraft(name), out RegistryEntry<ItemDefinition> entry), $"{name} is not an item of this version");
            return entry;
        }

        private TagEntry? Tag(string tag, params string[] items)
        {
            int[] ids = [.. items.Where(item => State.Registries!.Items.TryGet(Identifier.Minecraft(item), out _)).Select(item => Entry(item).NetworkId)];
            return ids.Length == items.Length ? new TagEntry(Identifier.Minecraft(tag), ids) : null;
        }

        private void InstallTags()
        {
            TagEntry?[] tags = [Tag("beacon_payment_items", "emerald", "diamond", "gold_ingot", "iron_ingot", "netherite_ingot"), Tag("brewing_fuel", "blaze_powder"), Tag("loom_dyes", "red_dye"), Tag("loom_patterns", "creeper_banner_pattern")];
            State.RegistryTags.Install([new TagRegistry(RegistryIds.Item, [.. tags.OfType<TagEntry>()])]);
        }

        // The 1.21.2 payload: a map of property sets, then the stonecutter recipes.
        private void InstallRecipeSets(int protocol)
        {
            if (!State.Registries!.Items.TryGet(Identifier.Minecraft("raw_iron"), out _))
                return;
            (string Set, string[] Items)[] sets = [("furnace_input", ["raw_iron", "raw_gold"]), ("smithing_template", ["netherite_upgrade_smithing_template"]), ("smithing_base", ["diamond_sword"]), ("smithing_addition", ["netherite_ingot"])];
            var body = new System.Buffers.ArrayBufferWriter<byte>();
            var writer = new PacketWriter(body);
            writer.WriteVarInt(sets.Length);
            foreach ((string set, string[] items) in sets)
            {
                int[] ids = [.. items.Where(item => State.Registries.Items.TryGet(Identifier.Minecraft(item), out _)).Select(item => Entry(item).NetworkId)];
                writer.WriteString("minecraft:" + set);
                writer.WriteVarInt(ids.Length);
                foreach (int id in ids)
                    writer.WriteVarInt(id);
            }
            writer.WriteVarInt(0);
            byte[] payload = body.WrittenSpan.ToArray();
            State.Recipes.Update(payload, RecipeInputs.From(new ClientboundUpdateRecipesPacket(payload), protocol));
        }
    }
}
