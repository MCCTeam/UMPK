using System.Text.Json.Nodes;
using Xunit;

namespace Umpk.DataGen.Tests;

public sealed class ItemStackSizeDatasetTests
{
    private const string MeasuredFile = "770/item-stack-sizes.json";

    [Theory]
    [InlineData("schema", "unsupported schema")]
    [InlineData("default", "default size 64")]
    [InlineData("item-count", "measured 3 items")]
    [InlineData("unknown-item", "unknown item 'minecraft:missing'")]
    [InlineData("zero", "size 0 for 'minecraft:stone'")]
    [InlineData("above-99", "size 100 for 'minecraft:stone'")]
    [InlineData("listed-default", "'minecraft:stone' with the default size")]
    [InlineData("unsorted", "not sorted")]
    public void InvalidStackSizesAreRejected(string defect, string problem)
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        builder.Mutate(MeasuredFile, root =>
        {
            JsonNode items = root["items"]!;
            switch (defect)
            {
                case "schema": root["schema"] = 2; break;
                case "default": root["default"] = 1; break;
                case "item-count": root["item_count"] = 3; break;
                case "unknown-item": items["minecraft:missing"] = 16; break;
                case "zero": items["minecraft:stone"] = 0; break;
                case "above-99": items["minecraft:stone"] = 100; break;
                case "listed-default": items["minecraft:stone"] = 64; break;
                case "unsorted":
                    items["minecraft:stone"] = 16;
                    items["minecraft:air"] = 16;
                    break;
            }
        });
        AssertHasProblem(builder, problem);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(99)]
    public void MeasuredStackSizesAreAccepted(int size)
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        builder.Mutate(MeasuredFile, root => root["items"]!["minecraft:stone"] = size);
        Assert.Empty(Validator.Validate(DatasetLoader.Load(builder.Root)));
    }

    [Fact]
    public void AFlattenedProtocolRequiresAMeasurement()
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        File.Delete(Path.Combine(builder.Root, MeasuredFile));
        AssertHasProblem(builder, "proto 770: item-stack-sizes.json is missing");
    }

    [Fact]
    public void APreFlatteningProtocolRefusesAMeasurement()
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        File.Copy(Path.Combine(builder.Root, MeasuredFile), Path.Combine(builder.Root, "47", "item-stack-sizes.json"));
        AssertHasProblem(builder, "proto 47: item-stack-sizes.json is not supported");
    }

    [Fact]
    public void RunsFollowTheItemNetworkIds()
    {
        ItemStackSizeTable table = new(1, 64, 6, [new("bow", 1), new("bucket", 16), new("sword", 1)]);
        RegistryItem[] items = [new("air", 0), new("stone", 1), new("sword", 2), new("bow", 3), new("bucket", 4), new("dirt", 5)];
        Assert.Equal([(2, 64), (2, 1), (1, 16), (1, 64)], table.Runs(items));
    }

    [Fact]
    public void OnlyFlattenedProtocolsReceiveAGeneratedTable()
    {
        using DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        builder.Mutate(MeasuredFile, root => root["items"]!["minecraft:stone"] = 16);
        var files = new Emitter(DatasetLoader.Load(builder.Root)).Emit();
        Assert.Contains("ItemStackSizes => SharedTables.ItemStackSizesV770;", files["V770/Descriptor.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains("ItemStackSizesV770 => new byte[] { 0x01, 0x02, 0x01, 0x40, 0x01, 0x10 };", files["SharedTables.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains("770 => global::Umpk.Data.Java.V770.Descriptor.ItemStackSizes,", files["JavaGameData.Dispatch.g.cs"].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemStackSizes", files["V47/Descriptor.g.cs"].Text, StringComparison.Ordinal);
    }

    private static void AssertHasProblem(DatasetBuilder builder, string expected) =>
        Assert.Contains(Validator.Validate(DatasetLoader.Load(builder.Root)), problem => problem.Contains(expected, StringComparison.Ordinal));
}
