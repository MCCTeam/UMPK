using System.Globalization;
using System.Text.Json;
using Umpk.Game.Registries;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Data.Java.Tests;

public sealed class ComponentRegistryNameTests
{
    private static readonly string[] Names = ["block_entity_type", "potion", "villager_profession", "villager_type"];

    [Theory]
    [InlineData(770)]
    [InlineData(771)]
    [InlineData(772)]
    [InlineData(773)]
    [InlineData(774)]
    [InlineData(775)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public void EveryEntryOfTheReportResolvesAtItsNetworkId(int protocol)
    {
        string dataset = (protocol == 779 ? 778 : protocol).ToString(CultureInfo.InvariantCulture);
        using JsonDocument report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "data", "java", dataset, "registries.json")));
        RegistryAccess registries = JavaGameData.Registries(protocol);
        foreach (string name in Names)
        {
            Assert.True(registries.TryGetRegistry(Identifier.Minecraft(name), out IRegistry registry), name);
            JsonElement entries = report.RootElement.GetProperty("registries").GetProperty("minecraft:" + name);
            Assert.Equal(entries.GetArrayLength(), registry.Count);
            foreach (JsonElement entry in entries.EnumerateArray())
            {
                Assert.True(registry.TryGetKey(entry.GetProperty("id").GetInt32(), out Identifier key));
                Assert.Equal(entry.GetProperty("name").GetString(), key.ToString());
            }
        }
    }

    [Theory]
    [InlineData(774, "potion", 24, "minecraft:healing")]
    [InlineData(779, "villager_type", 4, "minecraft:snow")]
    [InlineData(779, "block_entity_type", 1, "minecraft:chest")]
    [InlineData(770, "villager_profession", 5, "minecraft:farmer")]
    public void KnownEntriesKeepTheirNames(int protocol, string registry, int id, string expected)
    {
        Assert.True(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft(registry), out IRegistry names));
        Assert.True(names.TryGetKey(id, out Identifier key));
        Assert.Equal(expected, key.ToString());
    }

    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(769)]
    public void ProtocolsWithoutHashedClicksHaveNoNames(int protocol)
    {
        foreach (string name in Names)
            Assert.False(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft(name), out _));
    }
}
