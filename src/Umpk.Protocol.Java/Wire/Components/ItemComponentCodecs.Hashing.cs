using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Nbt;

namespace Umpk.Protocol.Java.Codecs;

// Hashing of the data forms that several components share. A container click sends these hashes, and the server resends every slot whose hash differs from its own, so each helper follows the component's persistent codec rather than its wire form.
internal static partial class ItemComponentCodecs
{
    private static class RegistryNames
    {
        public static readonly Identifier Attribute = Identifier.Minecraft("attribute");
        public static readonly Identifier BannerPattern = Identifier.Minecraft("banner_pattern");
        public static readonly Identifier Block = Identifier.Minecraft("block");
        public static readonly Identifier BlockEntityType = Identifier.Minecraft("block_entity_type");
        public static readonly Identifier BlockTransformer = Identifier.Minecraft("block_transformer");
        public static readonly Identifier CatSoundVariant = Identifier.Minecraft("cat_sound_variant");
        public static readonly Identifier CatVariant = Identifier.Minecraft("cat_variant");
        public static readonly Identifier ChickenSoundVariant = Identifier.Minecraft("chicken_sound_variant");
        public static readonly Identifier ChickenVariant = Identifier.Minecraft("chicken_variant");
        public static readonly Identifier CowSoundVariant = Identifier.Minecraft("cow_sound_variant");
        public static readonly Identifier CowVariant = Identifier.Minecraft("cow_variant");
        public static readonly Identifier DamageType = Identifier.Minecraft("damage_type");
        public static readonly Identifier DecoratedPotPattern = Identifier.Minecraft("decorated_pot_pattern");
        public static readonly Identifier EntityType = Identifier.Minecraft("entity_type");
        public static readonly Identifier FrogVariant = Identifier.Minecraft("frog_variant");
        public static readonly Identifier Instrument = Identifier.Minecraft("instrument");
        public static readonly Identifier Item = Identifier.Minecraft("item");
        public static readonly Identifier JukeboxSong = Identifier.Minecraft("jukebox_song");
        public static readonly Identifier MobEffect = Identifier.Minecraft("mob_effect");
        public static readonly Identifier PaintingVariant = Identifier.Minecraft("painting_variant");
        public static readonly Identifier PigSoundVariant = Identifier.Minecraft("pig_sound_variant");
        public static readonly Identifier PigVariant = Identifier.Minecraft("pig_variant");
        public static readonly Identifier Potion = Identifier.Minecraft("potion");
        public static readonly Identifier SoundEvent = Identifier.Minecraft("sound_event");
        public static readonly Identifier TrimMaterial = Identifier.Minecraft("trim_material");
        public static readonly Identifier TrimPattern = Identifier.Minecraft("trim_pattern");
        public static readonly Identifier VillagerType = Identifier.Minecraft("villager_type");
        public static readonly Identifier WolfSoundVariant = Identifier.Minecraft("wolf_sound_variant");
        public static readonly Identifier WolfVariant = Identifier.Minecraft("wolf_variant");
        public static readonly Identifier ZombieNautilusVariant = Identifier.Minecraft("zombie_nautilus_variant");
    }

    /// <summary>Collects the fields of a data-form map. Optional fields take their default, because the data form omits a field that equals it.</summary>
    private sealed class HashFields(HashOps ops)
    {
        private readonly List<(int Key, int Value)> _fields = [];

        public HashFields Add(string name, int hash)
        {
            _fields.Add((ops.String(name), hash));
            return this;
        }

        public HashFields Int(string name, int value, int? omitted = null) =>
            value == omitted ? this : Add(name, ops.Int(value));

        public HashFields Float(string name, float value, float? omitted = null) =>
            omitted is { } skipped && skipped.Equals(value) && float.IsNegative(skipped) == float.IsNegative(value) ? this : Add(name, ops.Float(value));

        public HashFields Bool(string name, bool value, bool? omitted = null) =>
            value == omitted ? this : Add(name, ops.Boolean(value));

        public HashFields String(string name, string? value) =>
            value is null ? this : Add(name, ops.String(value));

        public HashFields Id(string name, Identifier? value) => String(name, value?.ToString());

        public int Build() => ops.Map(_fields);
    }

    private static int[] HashEach<T>(in HashOps ops, IReadOnlyList<T> values, Func<HashOps, T, int> hash)
    {
        var hashes = new int[values.Count];
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = hash(ops, values[i]);

        return hashes;
    }

    private static Identifier EntryName(PacketCodecContext context, Identifier registryId, int networkId) =>
        context.Registries.TryGetRegistry(registryId, out IRegistry registry) && registry.TryGetKey(networkId, out Identifier name)
            ? name
            : throw new ComponentHashUnavailableException($"Entry {networkId} of '{registryId}' has no name in the current registries.");

    /// <summary>A registry reference, whose data form is the entry's name.</summary>
    private static int HashHolder(in HashOps ops, PacketCodecContext context, Identifier registryId, int networkId) =>
        ops.String(EntryName(context, registryId, networkId).ToString());

    /// <summary>A holder set: <c>#tag</c>, one bare name, or a list of names.</summary>
    private static int HashHolderSet(in HashOps ops, PacketCodecContext context, Identifier registryId, HolderSetRef set)
    {
        if (set.Tag is { } tag)
            return ops.String("#" + tag);

        int[] names = HashEach(ops, set.Ids, (o, id) => HashHolder(o, context, registryId, id));
        return names.Length == 1 ? names[0] : ops.List(names);
    }

    /// <summary>A sound: its registry name, or a map for an inline sound.</summary>
    private static int HashSound(in HashOps ops, PacketCodecContext context, SoundEventRef sound)
    {
        if (sound.RegistryId is { } id)
            return HashHolder(ops, context, RegistryNames.SoundEvent, id);

        var fields = new HashFields(ops);
        fields.Id("sound_id", sound.SoundId ?? throw new ComponentHashUnavailableException("An inline sound has no identifier."));
        if (sound.FixedRange is { } range)
            fields.Float("range", range);

        return fields.Build();
    }

    private static bool IsSound(PacketCodecContext context, SoundEventRef sound, string path) =>
        sound.RegistryId is { } id && EntryName(context, RegistryNames.SoundEvent, id) == Identifier.Minecraft(path);

    private static int HashEffect(in HashOps ops, PacketCodecContext context, MobEffectDetail effect) =>
        AddEffectDetails(new HashFields(ops).Add("id", HashEffectId(ops, context, effect.Effect)), ops, effect).Build();

    private static HashFields AddEffectDetails(HashFields fields, HashOps ops, MobEffectDetail effect)
    {
        if (effect.Amplifier != 0)
            fields.Add("amplifier", ops.Byte(unchecked((sbyte)effect.Amplifier)));

        fields.Int("duration", effect.Duration, 0)
            .Bool("ambient", effect.Ambient, false)
            .Bool("show_particles", effect.ShowParticles, true)
            .Bool("show_icon", effect.ShowIcon);
        return effect.HiddenEffect is { } hidden
            ? fields.Add("hidden_effect", AddEffectDetails(new HashFields(ops), ops, hidden).Build())
            : fields;
    }

    /// <summary>An effect id is either a name or the decoder's <c>umpk:effect_&lt;id&gt;</c> placeholder.</summary>
    private static int HashEffectId(in HashOps ops, PacketCodecContext context, Identifier effect) =>
        HashPlaceholder(ops, context, RegistryNames.MobEffect, effect, "effect_");

    private static int HashPlaceholder(in HashOps ops, PacketCodecContext context, Identifier registryId, Identifier id, string prefix) =>
        TryParsePlaceholder(id, prefix, out int networkId) ? HashHolder(ops, context, registryId, networkId) : ops.String(id.ToString());

    private static bool TryParsePlaceholder(Identifier id, string prefix, out int networkId)
    {
        networkId = 0;
        return string.Equals(id.Namespace, "umpk", StringComparison.Ordinal)
            && id.Path.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(id.Path.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out networkId);
    }

    /// <summary>Entity NBT. From 773 the type travels ahead of the compound, and the data form puts its name back under <c>id</c>.</summary>
    private static int HashTypedNbt(in HashOps ops, PacketCodecContext context, Identifier registryId, int? typeId, NbtCompound data)
    {
        if (typeId is not { } id)
            return ItemCodecPrimitives.HashNbt(ops, data);

        HashFields fields = new HashFields(ops).Add("id", HashHolder(ops, context, registryId, id));
        foreach ((string name, NbtTag value) in data)
            if (name != "id")
                fields.Add(name, ItemCodecPrimitives.HashNbt(ops, value));

        return fields.Build();
    }

    private static int HashProfileProperties(in HashOps ops, IReadOnlyList<Umpk.Game.Items.Components.ProfileProperty> properties) =>
        ops.List(HashEach(ops, properties, static (o, property) => new HashFields(o)
            .String("name", property.Name)
            .String("value", property.Value)
            .String("signature", property.Signature)
            .Build()));

    private static int HashUuid(in HashOps ops, Guid id)
    {
        (long most, long least) = UuidCodec.ToMostLeast(id);
        return ops.IntList([(int)(most >> 32), (int)most, (int)(least >> 32), (int)least]);
    }
}
