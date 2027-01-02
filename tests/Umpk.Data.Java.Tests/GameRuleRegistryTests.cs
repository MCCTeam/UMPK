using Umpk.Game.Registries;
using Xunit;

namespace Umpk.Data.Java.Tests;

/// <summary>Pins the <c>minecraft:game_rule</c> ids that the 26.4.1 game rule request sends. 26.3, 26.4 and 26.4.1 register the same 59 rules in the same order.</summary>
public sealed class GameRuleRegistryTests
{
    [Theory]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public void GameRulesKeepTheirVanillaIds(int protocol)
    {
        Assert.True(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft("game_rule"), out IRegistry rules));

        Assert.Equal(59, rules.Count);
        foreach ((int id, string name) in new[] { (0, "advance_time"), (17, "immediate_respawn"), (18, "keep_inventory"), (40, "random_tick_speed"), (58, "water_source_conversion") })
        {
            Assert.True(rules.TryGetKey(id, out Identifier key));
            Assert.Equal(Identifier.Minecraft(name), key);
            Assert.True(rules.TryGetNetworkId(key, out int networkId));
            Assert.Equal(id, networkId);
        }

        Assert.False(rules.ContainsNetworkId(59));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(767)]
    [InlineData(776)]
    public void VersionsWithoutMeasuredGameRulesHaveNoRegistry(int protocol) =>
        Assert.False(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft("game_rule"), out _));
}
