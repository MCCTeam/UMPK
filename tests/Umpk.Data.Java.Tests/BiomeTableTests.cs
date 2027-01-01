using Umpk.Game.Registries;
using Umpk.Protocol.Java;
using Xunit;

namespace Umpk.Data.Java.Tests;

/// <summary>The built-in biome ids. The expected counts and names come from the registrations in the official 1.8 to 1.16.1 server jars.</summary>
public sealed class BiomeTableTests
{
    [Theory]
    [InlineData(47, 61)]
    [InlineData(107, 62)]
    [InlineData(340, 62)]
    [InlineData(393, 73)]
    [InlineData(404, 73)]
    [InlineData(477, 75)]
    [InlineData(578, 75)]
    [InlineData(735, 79)]
    [InlineData(736, 79)]
    public void EveryFixedEra_HasItsWholeTable(int protocol, int count) =>
        Assert.Equal(count, JavaGameData.Registries(protocol).Biomes.Count);

    /// <summary>From 1.16.2 the server owns the ids. A built-in table there would name positions wrongly on any server that reorders them.</summary>
    [Fact]
    public void FromTheServerRegistryOnwards_NothingIsBuiltIn()
    {
        int[] withTable = [.. JavaVersions.All.Select(v => v.Version.Protocol).Distinct().Where(p => JavaGameData.Registries(p).Biomes.Count > 0)];

        Assert.Equal(736, withTable.Max());
        Assert.Equal(24, withTable.Length);
    }

    [Theory]
    [InlineData(47, 1, "plains")]
    [InlineData(47, 8, "hell")]
    [InlineData(47, 167, "mutated_mesa_clear_rock")]
    [InlineData(107, 127, "void")]
    [InlineData(340, 3, "extreme_hills")]
    [InlineData(340, 12, "ice_flats")]
    [InlineData(393, 3, "mountains")]
    [InlineData(393, 8, "nether")]
    [InlineData(393, 12, "snowy_tundra")]
    [InlineData(393, 50, "deep_frozen_ocean")]
    [InlineData(393, 127, "the_void")]
    [InlineData(578, 8, "nether")]
    [InlineData(477, 168, "bamboo_jungle")]
    [InlineData(735, 8, "nether_wastes")]
    [InlineData(735, 169, "bamboo_jungle_hills")]
    [InlineData(735, 173, "basalt_deltas")]
    public void AnId_HasTheNameItsVersionUses(int protocol, int id, string name) =>
        Assert.Equal(Identifier.Minecraft(name), JavaGameData.Registries(protocol).Biomes[id].Id);

    [Theory]
    [InlineData(47, 127)]
    [InlineData(340, 40)]
    [InlineData(340, 255)]
    [InlineData(404, 168)]
    [InlineData(578, 170)]
    public void AnIdTheVersionDoesNotHave_StaysUnknown(int protocol, int id) =>
        Assert.False(JavaGameData.Registries(protocol).Biomes.ContainsNetworkId(id));
}
