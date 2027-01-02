using Umpk.Game.Items.Components;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Text;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>The decoded values behind the native component payloads, and the protocol steps at which a payload changes.</summary>
public sealed class ItemComponentValueTests
{
    private const int Latest = JavaProtocols.V26_4;

    public static TheoryData<int> DirectionalProtocols => [JavaProtocols.V26_3, JavaProtocols.V26_4, JavaProtocols.V26_4_1];

    [Theory]
    [MemberData(nameof(DirectionalProtocols))]
    public void TeleportRandomlyCarriesItsDirectionalParticles(int protocol)
    {
        ConsumeEffectEntry effect = Assert.Single(Value<ConsumableComponent>("consumable", "teleport", protocol).OnConsumeEffects);

        Assert.Equal(3, effect.TypeId);
        Assert.Equal(4.0f, effect.TeleportDiameter);
        Assert.False(effect.DirectionalParticles);
    }

    /// <summary>The payload of 26.3 is one byte longer than the 26.2 one, which has no flag.</summary>
    [Fact]
    public void TeleportRandomlyHasNoDirectionalParticlesBefore26_3()
    {
        byte[] older = ItemComponentVectors.At(JavaProtocols.V26_2)["consumable", "teleport"].Payload;
        byte[] newer = ItemComponentVectors.At(JavaProtocols.V26_3)["consumable", "teleport"].Payload;
        Assert.Equal(older.Length + 1, newer.Length);

        ConsumeEffectEntry effect = Assert.Single(Value<ConsumableComponent>("consumable", "teleport", JavaProtocols.V26_2).OnConsumeEffects);
        Assert.Equal(4.0f, effect.TeleportDiameter);
        Assert.True(effect.DirectionalParticles);
        Assert.Equal(1, Unread(JavaProtocols.V26_2, "minecraft:consumable", newer));
        AssertTruncated(JavaProtocols.V26_3, "minecraft:consumable", older);
    }

    [Theory]
    [MemberData(nameof(DirectionalProtocols))]
    public void InlineInstrumentCarriesItsDurabilityDamage(int protocol)
    {
        InstrumentDetails instrument = Value<InstrumentComponent>("instrument", "inline", protocol).Direct!;

        Assert.Equal(7.0f, instrument.UseDurationSeconds);
        Assert.Equal(256.0f, instrument.Range);
        Assert.Equal(3, instrument.DurabilityDamage);
        Assert.Equal("I", instrument.Description!.ToPlainText());
    }

    [Fact]
    public void InlineInstrumentHasNoDurabilityDamageBefore26_3()
    {
        byte[] older = ItemComponentVectors.At(JavaProtocols.V26_2)["instrument", "inline"].Payload;
        byte[] newer = ItemComponentVectors.At(JavaProtocols.V26_3)["instrument", "inline"].Payload;
        Assert.Equal(older.Length + 1, newer.Length);

        Assert.Equal(0, Value<InstrumentComponent>("instrument", "inline", JavaProtocols.V26_2).Direct!.DurabilityDamage);
        Assert.ThrowsAny<Exception>(() => Unread(JavaProtocols.V26_2, "minecraft:instrument", newer) == 0 ? 0 : throw new ProtocolViolationException("bytes left"));
        Assert.ThrowsAny<Exception>(() => Unread(JavaProtocols.V26_3, "minecraft:instrument", older) == 0 ? 0 : throw new ProtocolViolationException("bytes left"));
    }

    [Fact]
    public void InlineTrimNamesAPaletteFrom26_3()
    {
        TrimComponent trim = Value<TrimComponent>("trim", "inline", JavaProtocols.V26_3);

        Assert.Equal(Identifier.Minecraft("gold"), trim.InlineMaterial!.PaletteId);
        Assert.Null(trim.InlineMaterial.AssetName);
        Assert.Equal("M", trim.InlineMaterial.Description.ToPlainText());
        Assert.Equal(Identifier.Parse("example:p"), trim.InlinePattern!.AssetId);
        Assert.Equal("P", trim.InlinePattern.Description.ToPlainText());
        Assert.True(trim.InlinePattern.Decal);
    }

    public static TheoryData<int> AssetNameTrimProtocols =>
        [JavaProtocols.V1_21_5, JavaProtocols.V1_21_6, JavaProtocols.V1_21_9, JavaProtocols.V1_21_11, JavaProtocols.V26_1, JavaProtocols.V26_2];

    /// <summary>1.21.5 through 26.2 share one inline form, so the 26.2 bytes stand for all of them.</summary>
    [Theory]
    [MemberData(nameof(AssetNameTrimProtocols))]
    public void InlineTrimNamesAnAssetThrough26_2(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(JavaProtocols.V26_2);
        PacketCodecContext context = vectors.Context(JavaProtocols.V26_2);
        ItemComponentCodec codec = ItemComponentVectors.Codec(EarlierTable(protocol), "minecraft:trim");
        foreach (ComponentVector vector in vectors.Components.Where(vector => vector.Component == Identifier.Minecraft("trim")))
        {
            var trim = Assert.IsType<TrimComponent>(ItemComponentVectors.Decode(codec, vector.Payload, context));
            Assert.Equal(vector.Payload, ItemComponentVectors.Encode(codec, trim, context));
            Assert.Equal(vector.Hash, codec.Hash(new HashOps(), trim, context));
            Assert.Equal(vector.Name is "inline" or "inline_material", trim.InlineMaterial is not null);
            Assert.Equal(vector.Name is "inline" or "inline_pattern", trim.InlinePattern is not null);
            if (trim.InlineMaterial is { } material)
            {
                Assert.Equal("gold", material.AssetName);
                Assert.Null(material.PaletteId);
            }
        }
    }

    /// <summary>The overrides of an inline material sit between its asset name and its description. 26.2 TrimMaterial.DIRECT_STREAM_CODEC writes them as a counted map of asset id to suffix.</summary>
    [Fact]
    public void InlineTrimMaterialKeepsItsArmorOverrides()
    {
        PacketCodecContext context = ItemComponentVectors.At(JavaProtocols.V26_2).Context(JavaProtocols.V26_2);
        ItemComponentCodec codec = ItemComponentVectors.Codec(JavaProtocols.V26_2, "minecraft:trim");
        var trim = new TrimComponent(new Identifier("umpk", "a"), new Identifier("umpk", "trim_pattern_4"))
        {
            InlineMaterial = new TrimMaterialDetails(
                "gold", [new TrimAssetOverride(Identifier.Minecraft("gold"), "gold_darker")], null, Component.Text("M")),
        };

        byte[] bytes = ItemComponentVectors.Encode(codec, trim, context);

        Assert.Equal("0004676F6C64010E6D696E6563726166743A676F6C640B676F6C645F6461726B65720800014D05", Convert.ToHexString(bytes));
        TrimMaterialDetails decoded = Assert.IsType<TrimComponent>(ItemComponentVectors.Decode(codec, bytes, context)).InlineMaterial!;
        Assert.Equal(new TrimAssetOverride(Identifier.Minecraft("gold"), "gold_darker"), Assert.Single(decoded.Overrides));
    }

    [Fact]
    public void TrimReferenceCanBeWrittenByItsRegistryName()
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(Latest);
        PacketCodecContext context = vectors.Context(Latest);
        ItemComponentCodec codec = ItemComponentVectors.Codec(Latest, "minecraft:trim");
        var trim = new TrimComponent(Identifier.Minecraft("gold"), Identifier.Minecraft("coast"));

        Assert.Equal(vectors["trim", "reference"].Payload, ItemComponentVectors.Encode(codec, trim, context));
        Assert.Throws<ProtocolViolationException>(() =>
            ItemComponentVectors.Encode(codec, trim with { Material = Identifier.Minecraft("unknown") }, context));
    }

    /// <summary>A referenced entry hashes as its name, so without the session's registry there is no hash to send and the component is left out.</summary>
    [Theory]
    [InlineData("trim", "reference")]
    [InlineData("instrument", "reference")]
    [InlineData("jukebox_playable", "reference")]
    [InlineData("painting/variant", "reference")]
    [InlineData("banner_patterns", "reference")]
    [InlineData("damage_type", "reference")]
    public void HolderHashNeedsTheRegistryOfTheSession(string component, string name)
    {
        ItemComponentCodec codec = ItemComponentVectors.Codec(Latest, "minecraft:" + component);
        object value = ItemComponentVectors.Decode(codec, ItemComponentVectors.At(Latest)[component, name].Payload, ItemTestRegistries.Context);

        Assert.Throws<ComponentHashUnavailableException>(() => codec.Hash(new HashOps(), value, ItemTestRegistries.Context));
    }

    [Fact]
    public void HiddenConsumeEffectsAreKeptFrom26_3()
    {
        MobEffectDetail effect = Assert.Single(Assert.Single(Value<ConsumableComponent>("consumable", "hidden_effects").OnConsumeEffects).ApplyEffects!);

        Assert.Equal(40, effect.Duration);
        Assert.Equal((1, 90), (effect.HiddenEffect!.Amplifier, effect.HiddenEffect.Duration));
        Assert.Equal((0, 300), (effect.HiddenEffect.HiddenEffect!.Amplifier, effect.HiddenEffect.HiddenEffect.Duration));
        Assert.Null(effect.HiddenEffect.HiddenEffect.HiddenEffect);
        Assert.Equal(effect.Effect, effect.HiddenEffect.Effect);
        Assert.Null(Assert.Single(Assert.Single(
            Value<ConsumableComponent>("consumable", "hidden_effects", JavaProtocols.V26_2).OnConsumeEffects).ApplyEffects!).HiddenEffect);
    }

    /// <summary>PotionContents.customEffects() copies each effect, and the copy drops its hidden effect, so vanilla writes the shorter form back.</summary>
    [Fact]
    public void HiddenPotionEffectsAreReadAndDropped()
    {
        ComponentVector vector = ItemComponentVectors.At(Latest)["potion_contents", "hidden_effects"];
        Assert.True(vector.Input!.Length > vector.Payload.Length);

        var potion = Assert.IsType<PotionContentsComponent>(ItemComponentVectors.Decode(Codec("potion_contents"), vector.Input, Context()));
        Assert.Null(Assert.Single(potion.CustomEffects).HiddenEffect);
    }

    /// <summary>A hostile chain of hidden effects ends in a fault instead of an unbounded list.</summary>
    [Fact]
    public void AnEndlessHiddenEffectChainIsRejected()
    {
        byte[] payload = [0, 0, 1, 1, .. Enumerable.Repeat<byte[]>([0, 1, 0, 0, 0, 1], 300).SelectMany(static link => link), 0, 1, 0, 0, 0, 0, 0];

        Assert.Throws<ProtocolViolationException>(() => Unread(Latest, "minecraft:potion_contents", payload));
    }

    [Fact]
    public void AttributeDisplaysAreKeptFrom26_3()
    {
        IReadOnlyList<AttributeModifierEntry> modifiers = Value<AttributeModifiersComponent>("attribute_modifiers", "displays").Modifiers;

        Assert.Null(modifiers[0].Display);
        Assert.Equal(AttributeModifierDisplayKind.Hidden, modifiers[1].Display!.Kind);
        Assert.Equal(AttributeModifierDisplayKind.Override, modifiers[2].Display!.Kind);
        Assert.Equal("v", modifiers[2].Display!.Text!.ToPlainText());
        Assert.All(Value<AttributeModifiersComponent>("attribute_modifiers", "displays", JavaProtocols.V26_2).Modifiers, modifier => Assert.Null(modifier.Display));
    }

    [Fact]
    public void WeaponComponentsDecodeTheirFields()
    {
        Assert.Equal(new WeaponComponent(), Value<WeaponComponent>("weapon", "default"));
        Assert.Equal(new WeaponComponent(2, 5.0f), Value<WeaponComponent>("weapon", "changed"));
        Assert.Equal(new AttackRangeComponent(), Value<AttackRangeComponent>("attack_range", "default"));
        Assert.Equal(new AttackRangeComponent(1.0f, 4.0f, 2.0f, 6.0f, 0.5f, 1.5f), Value<AttackRangeComponent>("attack_range", "changed"));
        Assert.Equal(new SwingAnimationComponent(), Value<SwingAnimationComponent>("attack_animation", "default"));
        Assert.Equal(new SwingAnimationComponent("none", 4), Value<SwingAnimationComponent>("attack_animation", "none"));
        Assert.Equal("stab", Value<SwingAnimationComponent>("interact_animation", "stab").Type);
        Assert.Equal(11, Value<SwingAnimationComponent>("interact_animation", "stab").DurationTicks);

        Assert.Equal(new KineticWeaponComponent(), Value<KineticWeaponComponent>("kinetic_weapon", "default"));
        KineticWeaponComponent kinetic = Value<KineticWeaponComponent>("kinetic_weapon", "full");
        Assert.Equal((5, 12), (kinetic.ContactCooldownTicks, kinetic.DelayTicks));
        Assert.Equal(new KineticWeaponCondition(100, MinSpeed: 9.0f), kinetic.DismountConditions);
        Assert.Equal(new KineticWeaponCondition(200, MinRelativeSpeed: 4.5f), kinetic.KnockbackConditions);
        Assert.Equal(new KineticWeaponCondition(300), kinetic.DamageConditions);
        Assert.Equal((0.38f, 0.7f), (kinetic.ForwardMovement, kinetic.DamageMultiplier));
        Assert.NotNull(kinetic.Sound!.RegistryId);
        Assert.Equal(new SoundEventRef(null, Identifier.Parse("example:k"), 2.0f), kinetic.HitSound);
    }

    [Fact]
    public void BlocksAttacksDecodesItsReductions()
    {
        BlocksAttacksComponent blocks = Value<BlocksAttacksComponent>("blocks_attacks", "full");

        Assert.Equal((0.25f, 1.5f), (blocks.BlockDelaySeconds, blocks.DisableCooldownScale));
        Assert.Equal(3, blocks.DamageReductions.Count);
        Assert.Equal((120.0f, 1.0f, 0.5f), (blocks.DamageReductions[0].HorizontalBlockingAngle, blocks.DamageReductions[0].Base, blocks.DamageReductions[0].Factor));
        Assert.Equal(Identifier.Minecraft("is_fire"), blocks.DamageReductions[0].Types!.Tag);
        Assert.Equal(2, blocks.DamageReductions[1].Types!.Ids.Count);
        Assert.Equal(new BlockItemDamage(3.0f, 1.0f, 1.5f), blocks.ItemDamage);
        Assert.Equal(Identifier.Minecraft("bypasses_shield"), blocks.BypassedBy!.Tag);
        Assert.Equal(Identifier.Parse("example:d"), blocks.DisabledSound!.SoundId);
        Assert.Empty(Value<BlocksAttacksComponent>("blocks_attacks", "no_reductions").DamageReductions);
    }

    [Fact]
    public void UseComponentsDecodeTheirFields()
    {
        Assert.Equal(new UseEffectsComponent(), Value<UseEffectsComponent>("use_effects", "default"));
        Assert.Equal(new UseEffectsComponent(true, false, 0.75f), Value<UseEffectsComponent>("use_effects", "changed"));
        Assert.Equal(new VillagerFoodComponent(4), Value<VillagerFoodComponent>("villager_food", "4"));
        Assert.Equal(new CompostableComponent(new ResolvableIntValue(1)), Value<CompostableComponent>("compostable", "constant"));
        Assert.Equal(
            new CompostableComponent(new ResolvableIntValue(null, Identifier.Parse("example:layers"))),
            Value<CompostableComponent>("compostable", "reference"));
        Assert.Equal(
            new CookingFuelComponent(new ResolvableIntValue(1600), new ResolvableFloatValue(1.5f)),
            Value<CookingFuelComponent>("cooking_fuel", "constant"));
        Assert.Equal(
            new BrewingFuelComponent(new ResolvableIntValue(20), new ResolvableFloatValue(2.0f)),
            Value<BrewingFuelComponent>("brewing_fuel", "constant"));
        Assert.Equal(0.5f, Value<MobVisibilityComponent>("mob_visibility", "direct").Visibility);
        Assert.Equal(2, Value<MobVisibilityComponent>("mob_visibility", "direct").TargetingEntityTypes.Ids.Count);
    }

    [Fact]
    public void ProvidedEntriesDecodeBothBranches()
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(Latest);

        Assert.Equal(
            "minecraft:diamond",
            vectors.Registry("trim_material")[Value<ProvidesTrimMaterialComponent>("provides_trim_material", "reference").HolderId!.Value]);
        Assert.Equal(
            Identifier.Minecraft("gold"),
            Value<ProvidesTrimMaterialComponent>("provides_trim_material", "inline").Direct!.PaletteId);
        Assert.Equal(
            Identifier.Minecraft("pattern_item/creeper"),
            Value<ProvidesBannerPatternsComponent>("provides_banner_patterns", "tag").Patterns.Tag);
        Assert.Equal(
            "minecraft:angler",
            vectors.Registry("decorated_pot_pattern")[Value<RegistryHolderComponent>("provides_pottery_pattern", "angler").NetworkId]);
        Assert.Equal(
            "minecraft:axe",
            vectors.Registry("block_transformer")[Value<RegistryHolderComponent>("block_transformer", "axe").NetworkId]);
    }

    [Fact]
    public void SignTextDecodesItsLines()
    {
        SignTextComponent sign = Value<SignTextComponent>("sign_text_front", "full");

        Assert.Equal(["a", "b", "", "k"], sign.Messages.Select(static line => line.ToPlainText()));
        Assert.Equal(["f", "g", "", ""], sign.FilteredMessages!.Select(static line => line.ToPlainText()));
        Assert.Equal(("red", true), (sign.Color, sign.HasGlowingText));
        Assert.Null(Value<SignTextComponent>("sign_text_front", "plain").FilteredMessages);
    }

    /// <summary>A named variant decodes to the name its data form uses. Vanilla reads an unknown id as the variant's fallback.</summary>
    [Fact]
    public void NamedVariantsDecodeToTheirDataNames()
    {
        string[] components = ["fox/variant", "salmon/size", "parrot/variant", "tropical_fish/pattern", "mooshroom/variant", "rabbit/variant", "horse/variant", "llama/variant", "axolotl/variant"];
        foreach (string component in components)
        {
            ComponentVector[] vectors = [.. ItemComponentVectors.At(Latest).Components.Where(vector => vector.Component == Identifier.Minecraft(component))];
            string[] names = [.. vectors.Where(vector => vector.Input is null).Select(vector => vector.Name)];
            Assert.NotEmpty(names);
            Assert.All(names, name => Assert.Equal(name, Value<NamedVariantComponent>(component, name).Name));
            Assert.All(
                vectors.Where(vector => vector.Input is not null),
                vector => Assert.Contains(
                    Assert.IsType<NamedVariantComponent>(ItemComponentVectors.Decode(Codec(component), vector.Input!, Context())).Name,
                    names));
        }
    }

    /// <summary>Every data-driven variant is a plain registry id.</summary>
    [Theory]
    [InlineData("villager/variant", "villager_type")]
    [InlineData("wolf/variant", "wolf_variant")]
    [InlineData("wolf/sound_variant", "wolf_sound_variant")]
    [InlineData("pig/variant", "pig_variant")]
    [InlineData("pig/sound_variant", "pig_sound_variant")]
    [InlineData("cow/variant", "cow_variant")]
    [InlineData("cow/sound_variant", "cow_sound_variant")]
    [InlineData("chicken/variant", "chicken_variant")]
    [InlineData("chicken/sound_variant", "chicken_sound_variant")]
    [InlineData("zombie_nautilus/variant", "zombie_nautilus_variant")]
    [InlineData("frog/variant", "frog_variant")]
    [InlineData("cat/variant", "cat_variant")]
    [InlineData("cat/sound_variant", "cat_sound_variant")]
    public void RegistryVariantsDecodeToTheirEntry(string component, string registry)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(Latest);
        ComponentVector[] rows = [.. vectors.Components.Where(vector => vector.Component == Identifier.Minecraft(component))];

        Assert.Equal(vectors.Registry(registry).Count, rows.Length);
        Assert.All(rows, row => Assert.Equal(
            "minecraft:" + row.Name,
            vectors.Registry(registry)[Value<RegistryHolderComponent>(component, row.Name).NetworkId]));
    }

    [Fact]
    public void DispenseBehaviorExistsFrom26_4AndKeepsItsNbt()
    {
        Assert.DoesNotContain("minecraft:dispense_behavior", ItemComponentVectors.At(JavaProtocols.V26_3).Registry("data_component_type"));

        var behaviors = Assert.IsType<NbtList>(Value<NbtPayloadComponent>("dispense_behavior", "inline").Tag);
        Assert.Equal(3, behaviors.Count);
        Assert.IsType<NbtString>(Value<NbtPayloadComponent>("dispense_behavior", "reference").Tag);
    }

    [Theory]
    [InlineData("minecraft:attack_animation", "0102")]
    [InlineData("minecraft:use_effects", "0100")]
    [InlineData("minecraft:provides_trim_material", "FFFFFFFF0F")]
    [InlineData("minecraft:trim", "FFFFFFFF0F01")]
    [InlineData("minecraft:provides_banner_patterns", "0301")]
    [InlineData("minecraft:sign_text_front", "0800")]
    [InlineData("minecraft:kinetic_weapon", "0A")]
    public void MalformedPayloadsAreRejected(string component, string payload)
    {
        // The first case is well formed and proves that the harness accepts a good payload.
        if (component == "minecraft:attack_animation")
            Assert.Equal(0, Unread(Latest, component, Convert.FromHexString(payload)));
        else
            Assert.ThrowsAny<Exception>(() => Unread(Latest, component, Convert.FromHexString(payload)));
    }

    private static ItemComponentTable EarlierTable(int protocol) => protocol switch
    {
        JavaProtocols.V1_21_5 => ItemComponentTable.V1_21_5(),
        JavaProtocols.V1_21_6 => ItemComponentTable.V1_21_6(),
        JavaProtocols.V1_21_9 => ItemComponentTable.V1_21_9(),
        JavaProtocols.V1_21_11 => ItemComponentTable.V1_21_11(),
        JavaProtocols.V26_1 => ItemComponentTable.V26_1(),
        _ => ItemComponentTable.V26_2(),
    };

    private static ItemComponentCodec Codec(string component) => ItemComponentVectors.Codec(Latest, "minecraft:" + component);

    private static PacketCodecContext Context() => ItemComponentVectors.At(Latest).Context(Latest);

    private static T Value<T>(string component, string name, int protocol = Latest)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(protocol);
        return Assert.IsType<T>(ItemComponentVectors.Decode(
            ItemComponentVectors.Codec(protocol, "minecraft:" + component), vectors[component, name].Payload, vectors.Context(protocol)));
    }

    /// <summary>Decodes a payload and returns how many bytes the codec left unread.</summary>
    private static int Unread(int protocol, string component, byte[] payload)
    {
        var reader = new PacketReader(payload);
        ItemComponentVectors.Codec(protocol, component).Decode(ref reader, ItemComponentVectors.At(protocol).Context(protocol));
        return reader.Remaining;
    }

    private static void AssertTruncated(int protocol, string component, byte[] payload) =>
        Assert.ThrowsAny<ProtocolViolationException>(() => Unread(protocol, component, payload));
}
