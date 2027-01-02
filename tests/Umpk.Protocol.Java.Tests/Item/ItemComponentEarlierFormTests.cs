using System.Buffers;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Protocol.Java.Codecs;
using Umpk.Text;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>The weapon and entity-variant components on 1.21.5 through 26.1. Their forms are the 26.2 ones except for the bare tags and the either-wrapped holders that 26.1 removed, so the official 26.2 bytes are the reference for the shared part.</summary>
public sealed class ItemComponentEarlierFormTests
{
    /// <summary>The components of these families whose wire form 26.1 changed.</summary>
    private static readonly HashSet<string> Changed =
    [
        "minecraft:damage_type",
        "minecraft:chicken/variant",
        "minecraft:zombie_nautilus/variant",
        "minecraft:blocks_attacks",
        "minecraft:provides_banner_patterns",
        "minecraft:provides_trim_material",
    ];

    private static readonly HashSet<string> Shared =
    [
        "minecraft:use_effects",
        "minecraft:weapon",
        "minecraft:attack_range",
        "minecraft:kinetic_weapon",
        "minecraft:break_sound",
    ];

    public static TheoryData<int> EarlierProtocols => [770, 771, 772, 773, 774, 775];

    public static TheoryData<int> WrappedProtocols => [770, 771, 772, 773, 774];

    [Theory]
    [MemberData(nameof(EarlierProtocols))]
    public void UnchangedFormsAreTheOfficial26_2Ones(int protocol)
    {
        ItemComponentTable table = Table(protocol);
        PacketCodecContext context = Context();
        string[] covered = [.. ItemComponentVectors.At(JavaProtocols.V26_2).Components
            .Where(vector => IsCovered(vector.Component.ToString(), protocol) && table.TryGetWireId(vector.Component, out _))
            .Select(vector =>
            {
                ItemComponentCodec codec = ItemComponentVectors.Codec(table, vector.Component.ToString());
                object value = ItemComponentVectors.Decode(codec, vector.Payload, context);
                Assert.Equal(vector.Payload, ItemComponentVectors.Encode(codec, value, context));
                Assert.Equal(vector.Hash, codec.Hash(new HashOps(), value, context));
                return vector.Component.ToString();
            })
            .Distinct()];

        Assert.Equal(protocol == 775 ? 31 : protocol == 774 ? 21 : 18, covered.Length);
    }

    [Theory]
    [InlineData(770, 1, true)]
    [InlineData(774, 1, true)]
    [InlineData(775, 1, false)]
    [InlineData(770, 3, true)]
    [InlineData(775, 3, true)]
    public void HoveredItemHashesACountOfOneOnlyThrough1_21_11(int protocol, int count, bool counted)
    {
        var name = new CustomNameComponent(new Component(new TextContent("e"), new Style { HoverEvent = new HoverShowItem("minecraft:stone", count, null) }));
        ItemStack stack = new ItemStack(ItemTestRegistries.Item(ItemTestRegistries.Stone), 1).With(DataComponents.CustomName, name);

        var ops = new HashOps();
        var hover = new List<(int, int)>
        {
            (ops.String("action"), ops.String("show_item")),
            (ops.String("id"), ops.String("minecraft:stone")),
        };
        if (counted)
            hover.Add((ops.String("count"), ops.Int(count)));

        int expected = ops.Map([(ops.String("text"), ops.String("e")), (ops.String("hover_event"), ops.Map(hover))]);
        (_, int actual) = Assert.Single(ItemStackCodecs.ToHashedStack(stack, Table(protocol), Context()).AddedComponentHashes);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(774, "damage_type", "reference")]
    [InlineData(770, "chicken/variant", "cold")]
    [InlineData(773, "chicken/variant", "warm")]
    [InlineData(774, "chicken/variant", "temperate")]
    [InlineData(774, "zombie_nautilus/variant", "warm")]
    public void AWrappedHolderIsAnIdOrAName(int protocol, string component, string name)
    {
        ComponentVector vector = ItemComponentVectors.At(JavaProtocols.V26_2)[component, name];
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:" + component);
        PacketCodecContext context = Context();

        var byId = Assert.IsType<RegistryHolderComponent>(RoundTrip(codec, [1, .. vector.Payload], context));
        Assert.Null(byId.Key);
        Assert.Equal(vector.Hash, codec.Hash(new HashOps(), byId, context));

        var byName = Assert.IsType<RegistryHolderComponent>(RoundTrip(codec, [0, .. Text("example:x")], context));
        Assert.Equal(Identifier.Parse("example:x"), byName.Key);
        Assert.Equal(new HashOps().String("example:x"), codec.Hash(new HashOps(), byName, context));

        ItemComponentCodec plain = ItemComponentVectors.Codec(Table(775), "minecraft:" + component);
        Assert.Throws<ProtocolViolationException>(() => ItemComponentVectors.Encode(plain, byName, context));
    }

    [Theory]
    [MemberData(nameof(WrappedProtocols))]
    public void AWrappedTrimMaterialIsAHolderOrAName(int protocol)
    {
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:provides_trim_material");
        PacketCodecContext context = Context();
        ComponentVector[] vectors = [.. ItemComponentVectors.At(JavaProtocols.V26_2).Components.Where(vector => vector.Component == DataComponents.ProvidesTrimMaterial.Id)];
        Assert.NotEmpty(vectors);
        foreach (ComponentVector vector in vectors)
        {
            object holder = RoundTrip(codec, [1, .. vector.Payload], context);
            Assert.Equal(vector.Hash, codec.Hash(new HashOps(), holder, context));
        }

        var byName = Assert.IsType<ProvidesTrimMaterialComponent>(RoundTrip(codec, [0, .. Text("minecraft:gold")], context));
        Assert.Equal(Identifier.Minecraft("gold"), byName.Key);
        Assert.Equal(new HashOps().String("minecraft:gold"), codec.Hash(new HashOps(), byName, context));
        Assert.Throws<ProtocolViolationException>(() =>
            ItemComponentVectors.Encode(ItemComponentVectors.Codec(Table(775), "minecraft:provides_trim_material"), byName, context));
    }

    [Theory]
    [MemberData(nameof(WrappedProtocols))]
    public void BannerPatternsAreABareTag(int protocol)
    {
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:provides_banner_patterns");

        var provides = Assert.IsType<ProvidesBannerPatternsComponent>(RoundTrip(codec, Text("minecraft:pattern_item/creeper"), Context()));

        Assert.Equal(Identifier.Minecraft("pattern_item/creeper"), provides.Patterns.Tag);
        Assert.Equal(new HashOps().String("#minecraft:pattern_item/creeper"), codec.Hash(new HashOps(), provides, Context()));
        Assert.Throws<ProtocolViolationException>(() =>
            ItemComponentVectors.Encode(codec, new ProvidesBannerPatternsComponent(new HolderSetRef(null, [1])), Context()));
    }

    /// <summary>The bypass set is a bare tag, while the damage types of a reduction are a holder set as on 26.2.</summary>
    [Theory]
    [MemberData(nameof(WrappedProtocols))]
    public void BlocksAttacksNamesItsBypassTagDirectly(int protocol)
    {
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:blocks_attacks");
        ItemComponentCodec holderSet = ItemComponentVectors.Codec(Table(776), "minecraft:blocks_attacks");
        var value = new BlocksAttacksComponent(
            0.25f, 1.0f, [new BlockDamageReduction(45.0f, new HolderSetRef(null, [1]), 1.0f, 0.5f)], new BlockItemDamage(3.0f, 1.0f, 1.0f),
            new HolderSetRef(Identifier.Minecraft("bypasses_shield"), []));
        PacketCodecContext context = Context();

        byte[] bytes = ItemComponentVectors.Encode(codec, value, context);

        // The holder set of 26.1 puts a zero marker in front of the tag.
        byte[] tag = Text("minecraft:bypasses_shield");
        byte[] withMarker = ItemComponentVectors.Encode(holderSet, value, context);
        Assert.Equal(withMarker.Length - 1, bytes.Length);
        Assert.Equal<byte>([1, .. tag, 0, 0], bytes[^(tag.Length + 3)..]);
        Assert.Equal<byte>([1, 0, .. tag, 0, 0], withMarker[^(tag.Length + 4)..]);

        object decoded = RoundTrip(codec, bytes, context);
        Assert.Equal(holderSet.Hash(new HashOps(), value, context), codec.Hash(new HashOps(), decoded, context));
    }

    /// <summary>ItemUseAnimation 5 is <c>spear</c> through 1.21.10 and <c>trident</c> from 1.21.11, which adds a new <c>spear</c> as 11.</summary>
    [Theory]
    [InlineData(770, 5, "spear")]
    [InlineData(773, 5, "spear")]
    [InlineData(774, 5, "trident")]
    [InlineData(775, 5, "trident")]
    [InlineData(776, 11, "spear")]
    [InlineData(774, 10, "bundle")]
    [InlineData(770, 11, "none")]
    public void TheConsumeAnimationHashesAsTheNameOfItsProtocol(int protocol, int animation, string name)
    {
        PacketCodecContext context = Context();
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:consumable");
        Assert.True(context.Registries.TryGetRegistry(Identifier.Minecraft("sound_event"), out IRegistry sounds));
        Assert.True(sounds.TryGetNetworkId(Identifier.Minecraft("entity.generic.eat"), out int sound));
        var ops = new HashOps();

        int hash = codec.Hash(ops, new ConsumableComponent(1.6f, animation, new SoundEventRef(sound), true, []), context);

        Assert.Equal(ops.Map([(ops.String("animation"), ops.String(name))]), hash);
    }

    /// <summary>26.3 split <c>swing_animation</c> into two components with the same payload.</summary>
    [Theory]
    [InlineData(774)]
    [InlineData(775)]
    [InlineData(776)]
    public void SwingAnimationHasTheFormOfTheOfficial26_3AttackAnimation(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(JavaProtocols.V26_3);
        PacketCodecContext context = vectors.Context(JavaProtocols.V26_3);
        ItemComponentCodec codec = ItemComponentVectors.Codec(Table(protocol), "minecraft:swing_animation");
        ComponentVector[] animations = [.. vectors.Components.Where(vector => vector.Component == DataComponents.AttackAnimation.Id)];

        Assert.NotEmpty(animations);
        foreach (ComponentVector vector in animations)
            Assert.Equal(vector.Hash, codec.Hash(new HashOps(), Assert.IsType<SwingAnimationComponent>(RoundTrip(codec, vector.Payload, context)), context));
    }

    private static bool IsCovered(string component, int protocol) =>
        Shared.Contains(component) || (protocol >= 775 && Changed.Contains(component))
        || (!Changed.Contains(component) && (component.EndsWith("/variant", StringComparison.Ordinal) || component.EndsWith("/sound_variant", StringComparison.Ordinal)
            || component is "minecraft:salmon/size" or "minecraft:tropical_fish/pattern") && component != "minecraft:painting/variant");

    private static object RoundTrip(ItemComponentCodec codec, byte[] payload, PacketCodecContext context)
    {
        object value = ItemComponentVectors.Decode(codec, payload, context);
        Assert.Equal(payload, ItemComponentVectors.Encode(codec, value, context));
        return value;
    }

    private static byte[] Text(string value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteString(value);
        return buffer.WrittenSpan.ToArray();
    }

    private static PacketCodecContext Context() => ItemComponentVectors.At(JavaProtocols.V26_2).Context(JavaProtocols.V26_2);

    private static ItemComponentTable Table(int protocol) => protocol switch
    {
        770 => ItemComponentTable.V1_21_5(),
        771 or 772 => ItemComponentTable.V1_21_6(),
        773 => ItemComponentTable.V1_21_9(),
        774 => ItemComponentTable.V1_21_11(),
        775 => ItemComponentTable.V26_1(),
        _ => ItemComponentTable.V26_2(),
    };
}
