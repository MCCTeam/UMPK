using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Registries;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The configuration phase keeps the entry names of the registries that item components refer to. A hashed container click spells a trim material, an instrument or an entity variant by its name.</summary>
public sealed class ServerRegistryNameTests
{
    private const int Protocol = 778;

    private static readonly Identifier TrimMaterial = Identifier.Minecraft("trim_material");

    [Fact]
    public async Task AReferencedRegistryKeepsItsNamesInServerOrder()
    {
        ApplierHarness harness = Build();

        await harness.ApplyAsync(Data(TrimMaterial, "minecraft:quartz", "example:custom"));

        Assert.True(harness.State.Registries!.TryGetRegistry(TrimMaterial, out IRegistry registry));
        Assert.True(registry.TryGetKey(0, out Identifier first));
        Assert.Equal(Identifier.Minecraft("quartz"), first);
        Assert.True(registry.TryGetKey(1, out Identifier second));
        Assert.Equal(Identifier.Parse("example:custom"), second);
    }

    [Fact]
    public async Task AReconfigurationReplacesTheNames()
    {
        ApplierHarness harness = Build();

        await harness.ApplyAsync(Data(TrimMaterial, "minecraft:quartz", "minecraft:iron"));
        await harness.ApplyAsync(Data(TrimMaterial, "minecraft:iron"));

        Assert.True(harness.State.Registries!.TryGetRegistry(TrimMaterial, out IRegistry registry));
        Assert.True(registry.TryGetKey(0, out Identifier only));
        Assert.Equal(Identifier.Minecraft("iron"), only);
        Assert.False(registry.TryGetKey(1, out _));
    }

    /// <summary>A server cannot replace the built-in item definitions with bare names.</summary>
    [Fact]
    public async Task ABuiltInTypedRegistryIsLeftAlone()
    {
        ApplierHarness harness = Build();
        int before = harness.State.Registries!.Items.Count;

        await harness.ApplyAsync(Data(RegistryIds.Item, "minecraft:stone"));

        Assert.Equal(before, harness.State.Registries!.Items.Count);
    }

    /// <summary>Every dynamic registry that a 26.4 item component refers to. The names come from RegistryDataLoader.SYNCHRONIZED_REGISTRIES and the holder codecs of DataComponents.</summary>
    [Theory]
    [InlineData("banner_pattern")]
    [InlineData("block_transformer")]
    [InlineData("cat_sound_variant")]
    [InlineData("cat_variant")]
    [InlineData("chicken_sound_variant")]
    [InlineData("chicken_variant")]
    [InlineData("cow_sound_variant")]
    [InlineData("cow_variant")]
    [InlineData("damage_type")]
    [InlineData("decorated_pot_pattern")]
    [InlineData("frog_variant")]
    [InlineData("instrument")]
    [InlineData("jukebox_song")]
    [InlineData("painting_variant")]
    [InlineData("pig_sound_variant")]
    [InlineData("pig_variant")]
    [InlineData("trim_material")]
    [InlineData("trim_pattern")]
    [InlineData("wolf_sound_variant")]
    [InlineData("wolf_variant")]
    [InlineData("zombie_nautilus_variant")]
    public async Task EveryReferencedRegistryIsKept(string name)
    {
        ApplierHarness harness = Build();

        await harness.ApplyAsync(Data(Identifier.Minecraft(name), "minecraft:a", "minecraft:b"));

        Assert.True(harness.State.Registries!.TryGetRegistry(Identifier.Minecraft(name), out IRegistry registry));
        Assert.True(registry.TryGetNetworkId(Identifier.Minecraft("b"), out int id));
        Assert.Equal(1, id);
    }

    private static ClientboundConfigRegistryDataPacket Data(Identifier registry, params string[] names) =>
        new(registry, [.. names.Select(static name => new PackedRegistryEntry(Identifier.Parse(name), null))]);

    private static ApplierHarness Build()
    {
        Assert.True(JavaVersions.TryGetByProtocol(Protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Terrain = true });
        harness.State.Registries = JavaGameData.Registries(Protocol);
        return harness;
    }
}
