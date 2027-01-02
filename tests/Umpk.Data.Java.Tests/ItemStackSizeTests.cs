using System.Globalization;
using System.Text.Json;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Protocol.Java;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Data.Java.Tests;

public sealed class ItemStackSizeTests
{
    private static readonly int[] EraProtocols = [393, 404, 477, 498, 578, 754, 756, 758, 762, 765, 766, 769, 770, 774, 775, 776, 777, 778, 779];

    /// <summary>Items whose vanilla stack size is the same in every flattened version that has them, with the first protocol that has them.</summary>
    public static TheoryData<string, int, int> StableSizes => new()
    {
        { "stone", 64, 393 },
        { "stick", 64, 393 },
        { "lead", 64, 393 },
        { "diamond_sword", 1, 393 },
        { "diamond_pickaxe", 1, 393 },
        { "iron_chestplate", 1, 393 },
        { "bow", 1, 393 },
        { "shears", 1, 393 },
        { "potion", 1, 393 },
        { "splash_potion", 1, 393 },
        { "enchanted_book", 1, 393 },
        { "writable_book", 1, 393 },
        { "cake", 1, 393 },
        { "white_bed", 1, 393 },
        { "shulker_box", 1, 393 },
        { "saddle", 1, 393 },
        { "minecart", 1, 393 },
        { "oak_boat", 1, 393 },
        { "totem_of_undying", 1, 393 },
        { "music_disc_13", 1, 393 },
        { "water_bucket", 1, 393 },
        { "milk_bucket", 1, 393 },
        { "mushroom_stew", 1, 393 },
        { "iron_horse_armor", 1, 393 },
        { "bucket", 16, 393 },
        { "ender_pearl", 16, 393 },
        { "snowball", 16, 393 },
        { "egg", 16, 393 },
        { "armor_stand", 16, 393 },
        { "white_banner", 16, 393 },
        { "written_book", 16, 393 },
        { "oak_sign", 16, 477 },
        { "crossbow", 1, 477 },
        { "honey_bottle", 16, 573 },
        { "music_disc_pigstep", 1, 735 },
        { "bundle", 1, 755 },
        { "goat_horn", 1, 759 },
        { "oak_hanging_sign", 16, 761 },
        { "wind_charge", 64, 766 },
        { "blue_egg", 16, 770 },
        { "white_harness", 1, 771 },
        { "diamond_spear", 1, 774 },
        { "straw_bed", 16, 777 },
        { "poplar_sign", 16, 777 },
        { "poplar_boat", 1, 777 },
        { "white_cushion", 16, 777 },
        { "ice_ball", 16, 778 },
        { "music_disc_flurry", 1, 778 },
    };

    [Theory]
    [MemberData(nameof(StableSizes))]
    public void ItemsHaveTheirVanillaStackSizeInEveryEra(string item, int size, int firstProtocol)
    {
        foreach (int protocol in EraProtocols.Append(firstProtocol).Where(protocol => protocol >= firstProtocol))
            Assert.Equal((protocol, size), (protocol, Stack(protocol, item, 1).MaxStackSize));
    }

    [Theory]
    [InlineData(393, "sign", 16)]
    [InlineData(762, "decorated_pot", 1)]
    [InlineData(764, "decorated_pot", 1)]
    [InlineData(765, "decorated_pot", 64)]
    [InlineData(779, "decorated_pot", 64)]
    public void RenamedAndChangedItemsFollowTheirVersion(int protocol, string item, int size) =>
        Assert.Equal(size, Stack(protocol, item, 1).MaxStackSize);

    /// <summary>The sizes that the item registration of 1.8 to 1.12.2 sets.</summary>
    [Theory]
    [InlineData("iron_sword", 1, 47)]
    [InlineData("diamond_horse_armor", 1, 47)]
    [InlineData("golden_boots", 1, 47)]
    [InlineData("boat", 1, 47)]
    [InlineData("chest_minecart", 1, 47)]
    [InlineData("record_13", 1, 47)]
    [InlineData("potion", 1, 47)]
    [InlineData("mushroom_stew", 1, 47)]
    [InlineData("water_bucket", 1, 47)]
    [InlineData("bucket", 16, 47)]
    [InlineData("snowball", 16, 47)]
    [InlineData("sign", 16, 47)]
    [InlineData("written_book", 16, 47)]
    [InlineData("stone", 64, 47)]
    [InlineData("bone", 64, 47)]
    [InlineData("shield", 1, 107)]
    [InlineData("purple_shulker_box", 1, 315)]
    [InlineData("totem_of_undying", 1, 316)]
    public void LegacyItemsHaveTheirVanillaStackSize(string item, int size, int firstProtocol)
    {
        foreach (int protocol in new[] { 47, 107, 110, 210, 315, 316, 335, 340 }.Where(protocol => protocol >= firstProtocol))
            Assert.Equal((protocol, size), (protocol, Stack(protocol, item, 1).MaxStackSize));
    }

    [Fact]
    public void EveryFlattenedProtocolMatchesItsMeasurement()
    {
        string data = Path.Combine(FixturePaths.RepoRoot(), "data", "java");
        using JsonDocument catalog = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(data, "versions.json")));
        int measured = 0;
        foreach ((int protocol, string dataset) in catalog.RootElement.GetProperty("versions").EnumerateArray()
            .Where(version => version.GetProperty("identity").GetString() == "flat")
            .Select(version => (version.GetProperty("protocol").GetInt32(), version.GetProperty("dataset").GetString()!)).Distinct())
        {
            using JsonDocument file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(data, dataset, "item-stack-sizes.json")));
            Dictionary<Identifier, int> expected = file.RootElement.GetProperty("items").EnumerateObject().ToDictionary(entry => Identifier.Parse(entry.Name), entry => entry.Value.GetInt32());
            Registry<ItemDefinition> items = JavaGameData.Registries(protocol).Items;
            Assert.Equal(file.RootElement.GetProperty("item_count").GetInt32(), items.Count);
            Assert.Equal(expected, items.Where(entry => entry.Value.MaxStackSize != 64).ToDictionary(entry => entry.Id, entry => entry.Value.MaxStackSize));
            measured++;
        }
        Assert.Equal(41, measured);
    }

    [Theory]
    [InlineData(new byte[] { 2, 1, 2, 64 })]
    [InlineData(new byte[] { 1, 1, 1, 64 })]
    [InlineData(new byte[] { 1, 1, 3, 64 })]
    [InlineData(new byte[] { 1, 1, 2, 0 })]
    [InlineData(new byte[] { 1, 2, 0, 1, 2, 64 })]
    [InlineData(new byte[] { 1, 1, 2, 64, 0 })]
    public void DamagedTablesAreRejected(byte[] table) =>
        Assert.Throws<ProtocolViolationException>(() => JavaGameData.ReadItemStackSizes(table, 2));

    [Theory]
    [InlineData(393)]
    [InlineData(754)]
    [InlineData(765)]
    [InlineData(769)]
    [InlineData(779)]
    public void ShiftClickKeepsEqualSwordsInSeparateSlots(int protocol)
    {
        ClickResult result = QuickMoveFirstSlot(Stack(protocol, "diamond_sword", 1), Stack(protocol, "diamond_sword", 1));
        Assert.Equal([0, 1, 1], Counts(result));
    }

    [Theory]
    [InlineData(393)]
    [InlineData(754)]
    [InlineData(765)]
    [InlineData(769)]
    [InlineData(779)]
    public void ShiftClickFillsEnderPearlsToSixteen(int protocol)
    {
        ClickResult result = QuickMoveFirstSlot(Stack(protocol, "ender_pearl", 10), Stack(protocol, "ender_pearl", 10));
        Assert.Equal([0, 16, 4], Counts(result));
    }

    /// <summary>Shift-clicks slot 0 into the two-slot range behind it, whose first slot is occupied.</summary>
    private static ClickResult QuickMoveFirstSlot(ItemStack source, ItemStack occupied)
    {
        IReadOnlyList<SlotRange> none = [];
        var layout = new SlotLayout([SlotRole.Storage, SlotRole.PlayerMain, SlotRole.PlayerMain], [[new SlotRange(1, 3)], none, none]);
        return ClickSimulator.Apply(new ContainerSnapshot([source, occupied, ItemStack.Empty], ItemStack.Empty, 0), new ClickAction.QuickMove(0, MouseButton.Left), layout);
    }

    private static int[] Counts(ClickResult result) => [.. Enumerable.Range(0, 3).Select(slot => result.State.GetSlot(slot).Count)];

    private static ItemStack Stack(int protocol, string item, int count)
    {
        Assert.True(JavaGameData.Registries(protocol).Items.TryGet(Identifier.Minecraft(item), out RegistryEntry<ItemDefinition> entry), string.Create(CultureInfo.InvariantCulture, $"protocol {protocol} has no item {item}"));
        return new ItemStack(entry, count);
    }
}
