using System.Text.Json.Nodes;
using Xunit;

namespace Umpk.DataGen.Tests;

public sealed class ComponentRegistryDatasetTests
{
    private const string RegistriesFile = "770/registries.json";

    [Fact]
    public void AProtocolWithHashedClicksReceivesTheNamesInNetworkIdOrder()
    {
        using DatasetBuilder builder = HashedBaseline();
        IReadOnlyDictionary<string, Emitter.EmittedFile> files = new Emitter(DatasetLoader.Load(builder.Root)).Emit();

        Assert.Contains("ComponentRegistryNames => SharedTables.ComponentRegistryNamesV770;", files["V770/Descriptor.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains("770 => global::Umpk.Data.Java.V770.Descriptor.ComponentRegistryNames,", files["JavaGameData.Dispatch.g.cs"].Text, StringComparison.Ordinal);
        Assert.Contains($"ComponentRegistryNamesV770 => new byte[] {{ {ExpectedBlob()} }};", files["SharedTables.g.cs"].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("ComponentRegistryNames", files["V47/Descriptor.g.cs"].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("47 => global::Umpk.Data.Java.V47.Descriptor.ComponentRegistryNames", files["JavaGameData.Dispatch.g.cs"].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AProtocolWithoutHashedClicksReceivesNoTable()
    {
        using DatasetBuilder builder = HashedBaseline();
        builder.Mutate("770/features.json", root => root["flags"]!["hashedSlots"] = false);
        IReadOnlyDictionary<string, Emitter.EmittedFile> files = new Emitter(DatasetLoader.Load(builder.Root)).Emit();
        Assert.DoesNotContain("ComponentRegistryNames", files["V770/Descriptor.g.cs"].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ACompleteDatasetIsAccepted()
    {
        using DatasetBuilder builder = HashedBaseline();
        Assert.Empty(Validator.Validate(DatasetLoader.Load(builder.Root)));
    }

    [Theory]
    [InlineData("minecraft:block_entity_type")]
    [InlineData("minecraft:potion")]
    [InlineData("minecraft:villager_profession")]
    [InlineData("minecraft:villager_type")]
    public void AMissingRegistryIsRejected(string registry)
    {
        using DatasetBuilder builder = HashedBaseline();
        builder.Mutate(RegistriesFile, root => ((JsonObject)root["registries"]!).Remove(registry));
        Assert.Contains($"proto 770: registries.json has no {registry}, which the component hashes need", Validator.Validate(DatasetLoader.Load(builder.Root)));
    }

    [Fact]
    public void AGapInTheNetworkIdsIsRejected()
    {
        using DatasetBuilder builder = HashedBaseline();
        builder.Mutate(RegistriesFile, root => root["registries"]!["minecraft:potion"]![1]!["id"] = 2);
        Assert.Contains("proto 770: registries.json minecraft:potion not gapless from 0 in file order (index 1 carries id 2)", Validator.Validate(DatasetLoader.Load(builder.Root)));
    }

    private static readonly (string Registry, string[] Names)[] Entries =
    [
        ("minecraft:block_entity_type", ["minecraft:furnace", "minecraft:chest"]),
        ("minecraft:potion", ["minecraft:water", "minecraft:mundane"]),
        ("minecraft:villager_profession", ["minecraft:none"]),
        ("minecraft:villager_type", ["minecraft:desert", "minecraft:jungle"]),
    ];

    private static DatasetBuilder HashedBaseline()
    {
        DatasetBuilder builder = DatasetBuilder.ValidBaseline();
        builder.Mutate("770/features.json", root => root["flags"]!["hashedSlots"] = true);
        builder.Mutate(RegistriesFile, root =>
        {
            foreach ((string registry, string[] names) in Entries)
                root["registries"]![registry] = new JsonArray([.. names.Select((name, id) => new JsonObject { ["name"] = name, ["id"] = id })]);
        });
        return builder;
    }

    private static string ExpectedBlob()
    {
        List<byte> blob = [(byte)Entries.Length];
        foreach ((string registry, string[] names) in Entries)
        {
            AddText(registry);
            blob.Add((byte)names.Length);
            foreach (string name in names)
                AddText(name);
        }
        return string.Join(", ", blob.Select(value => $"0x{value:X2}"));

        void AddText(string text)
        {
            blob.Add((byte)text.Length);
            blob.AddRange(System.Text.Encoding.UTF8.GetBytes(text));
        }
    }
}
