using System.Text.Json.Nodes;
using Xunit;

namespace Umpk.DataGen.Tests;

public sealed class GameRuleDatasetTests
{
    /// <summary>A dataset that lists the game rules gets a packed id table. One without them gets no member, and the dispatch answers with an empty span.</summary>
    [Fact]
    public void MeasuredGameRulesReceiveAGeneratedTable()
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        string path = Path.Combine(builder.Root, "770", "registries.json");
        JsonNode document = JsonNode.Parse(File.ReadAllText(path))!;
        document["registries"]!["minecraft:game_rule"] = new JsonArray(new JsonObject { ["name"] = "minecraft:a", ["id"] = 0 }, new JsonObject { ["name"] = "minecraft:b", ["id"] = 1 });
        File.WriteAllText(path, document.ToJsonString());

        var files = new Emitter(DatasetLoader.Load(builder.Root)).Emit();

        Assert.Contains("GameRuleDefs => SharedTables.GameRulesV770;", files["V770/Descriptor.g.cs"].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("GameRuleDefs", files["V47/Descriptor.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains("770 => global::Umpk.Data.Java.V770.Descriptor.GameRuleDefs,", files["JavaGameData.Dispatch.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains("GameRulesV770 => new byte[] { 0x02, 0x00, 0x0B,", files["SharedTables.g.cs"].Text, StringComparison.Ordinal);
    }
}
