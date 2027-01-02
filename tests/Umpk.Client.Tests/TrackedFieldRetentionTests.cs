using Umpk.Client.Events;
using Umpk.Client.State;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Players;
using Umpk.Game.Scoreboard;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Packets that change one part of a tracked object keep its other parts: boss bars, team options and the recipe book.</summary>
public sealed class TrackedFieldRetentionTests
{
    private static readonly Guid Bar = new("00112233-4455-6677-8899-aabbccddeeff");

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return new ApplierHarness(version!);
    }

    private static ClientboundBossEventPacket Update(BossEventOperation operation, Component? title = null, float progress = 0, BossBarColor color = default, BossBarOverlay overlay = default, BossBarFlags flags = default) =>
        new(Bar, operation, title, progress, color, overlay, flags);

    /// <summary>Vanilla's <c>BossHealthOverlay</c> sets only the fields that the operation names.</summary>
    [Theory]
    [InlineData(107)]
    [InlineData(340)]
    [InlineData(758)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task A_Boss_Bar_Update_Keeps_The_Fields_That_It_Does_Not_Carry(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        const BossBarFlags flags = BossBarFlags.DarkenScreen | BossBarFlags.CreateWorldFog;
        await Apply(Update(BossEventOperation.Add, Component.Text("one"), 0.5f, BossBarColor.Green, BossBarOverlay.Notched12, flags));
        AssertBar("one", 0.5f, BossBarColor.Green, BossBarOverlay.Notched12, flags);

        await Apply(Update(BossEventOperation.UpdateProgress, progress: 0.25f));
        AssertBar("one", 0.25f, BossBarColor.Green, BossBarOverlay.Notched12, flags);

        await Apply(Update(BossEventOperation.UpdateName, Component.Text("two")));
        AssertBar("two", 0.25f, BossBarColor.Green, BossBarOverlay.Notched12, flags);

        await Apply(Update(BossEventOperation.UpdateStyle, color: BossBarColor.Purple, overlay: BossBarOverlay.Notched6));
        AssertBar("two", 0.25f, BossBarColor.Purple, BossBarOverlay.Notched6, flags);

        await Apply(Update(BossEventOperation.UpdateProperties, flags: BossBarFlags.PlayBossMusic));
        AssertBar("two", 0.25f, BossBarColor.Purple, BossBarOverlay.Notched6, BossBarFlags.PlayBossMusic);

        Task Apply(ClientboundBossEventPacket packet) => BoundPacketApplierHarness.RoundTripAndApplyAsync(harness, protocol, "boss_event", packet);

        void AssertBar(string title, float progress, BossBarColor color, BossBarOverlay overlay, BossBarFlags expected)
        {
            Assert.True(harness.State.BossBars.TryGet(Bar, out BossBar? bar));
            Assert.Equal((title, progress, color, overlay, expected), (bar!.Title.ToPlainText(), bar.Progress, bar.Color, bar.Overlay, bar.Flags));
        }
    }

    /// <summary>Vanilla's <c>PlayerTeam.unpackOptions</c> reads bit 1 as friendly fire and bit 2 as visible invisible teammates.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(758)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task Team_Options_Follow_Every_Add_And_Change(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        await Apply(TeamMethod.Add, 3);
        AssertOptions(friendlyFire: true, seeInvisible: true);

        await Apply(TeamMethod.Change, 2);
        AssertOptions(friendlyFire: false, seeInvisible: true);

        await Apply(TeamMethod.Change, 1);
        AssertOptions(friendlyFire: true, seeInvisible: false);

        await Apply(TeamMethod.Change, 0);
        AssertOptions(friendlyFire: false, seeInvisible: false);

        Task Apply(TeamMethod method, byte options) => BoundPacketApplierHarness.RoundTripAndApplyAsync(
            harness,
            protocol,
            "set_player_team",
            new ClientboundSetPlayerTeamPacket(
                "red",
                method,
                new TeamParameters(Component.Text("Red"), Component.Text("["), Component.Text("]"), NameTagVisibility.Always, CollisionRule.Always, 12, options),
                []));

        void AssertOptions(bool friendlyFire, bool seeInvisible)
        {
            Team team = Assert.Single(harness.State.Scoreboard.Teams);
            Assert.Equal((friendlyFire, seeInvisible), (team.AllowFriendlyFire, team.CanSeeFriendlyInvisibles));
        }
    }

    private static RecipeBookEntry Entry(int displayId, string? result) => new(
        displayId,
        RecipeDisplayKind.Stonecutter,
        ResultItemId: 1,
        result is null ? default : Identifier.Minecraft(result),
        ResultCount: 1,
        Group: null,
        Category: 0,
        Notification: false,
        Highlight: false,
        new RecipeDisplay.Stonecutter(SlotDisplay.Empty.Instance, SlotDisplay.Empty.Instance, SlotDisplay.Empty.Instance),
        CraftingRequirements: null);

    /// <summary>Vanilla's <c>ClientRecipeBook</c> is a map from display id to entry: an add unlocks the id and a remove drops the whole entry.</summary>
    [Fact]
    public async Task The_Recipe_Book_Unlocks_And_Removes_Display_Ids()
    {
        ApplierHarness harness = Harness(779);
        RecipeState recipes = harness.State.Recipes;
        var counts = new List<int>();
        harness.Events.Subscribe<RecipeBookChanged>(e => counts.Add(e.UnlockedCount));

        await harness.ApplyAsync(new ClientboundRecipeBookAddPacket([Entry(4, "torch"), Entry(5, "torch"), Entry(6, "ladder"), Entry(7, null)], Replace: true));
        AssertBook([4, 5, 6, 7], ["minecraft:ladder", "minecraft:torch"]);
        Assert.True(recipes.IsUnlocked(7));

        await harness.ApplyAsync(new ClientboundRecipeBookRemovePacket([4, 6, 99]));
        AssertBook([5, 7], ["minecraft:torch"]);
        Assert.False(recipes.IsUnlocked(4));

        // The same id can arrive again with another recipe.
        await harness.ApplyAsync(new ClientboundRecipeBookAddPacket([Entry(5, "chest")], Replace: false));
        AssertBook([5, 7], ["minecraft:chest"]);

        await harness.ApplyAsync(new ClientboundRecipeBookAddPacket([Entry(8, "stone")], Replace: true));
        AssertBook([8], ["minecraft:stone"]);

        Assert.Equal([4, 2, 2, 1], counts);

        recipes.Clear();
        AssertBook([], []);

        void AssertBook(int[] ids, string[] names)
        {
            Assert.Equal(ids, recipes.UnlockedRecipeIds.Order());
            Assert.Equal(ids, recipes.Displays.Keys.Order());
            Assert.Equal(names, recipes.UnlockedRecipes.Select(static id => id.ToString()).Order(StringComparer.Ordinal));
        }
    }
}
