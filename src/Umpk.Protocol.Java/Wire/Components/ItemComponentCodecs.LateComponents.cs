using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>Codecs for fifteen item components and the shared readers used by their payloads. Unsupported component payloads are handled by the packet-scoped policy: one packet plus one warning, never the session.</summary>
/// <remarks>
/// Each codec is bound only to eras with the same wire shape. Where a record's shape moved, the codec takes an era flag and both forms are documented on it.
/// <para><see cref="AdventureModePredicateCodecImpl"/> retains the 766-769 Adventure payload. The measured 770 table binds its own table-scoped modern codec; later modern tables remain unbound.</para>
/// </remarks>
internal static partial class ItemComponentCodecs
{
    // Component codecs

    /// <summary><c>minecraft:banner_patterns</c> on every component era: a VarInt-counted list of pattern-holder VarInts and dye-color VarInts. The layout is unchanged on protocols 766-776.</summary>
    public static ItemComponentCodec BannerPatterns { get; } = new BannerPatternsCodecImpl();

    /// <summary><c>minecraft:bees</c> on 766-772: a bare compound tag per occupant.</summary>
    public static ItemComponentCodec Bees { get; } = new BeesCodecImpl(typedEntityData: false);

    /// <summary><c>minecraft:bees</c> from 773 (1.21.9): a VarInt entity-type id precedes each occupant's compound. This is the same 1.21.9 move that reshaped <c>entity_data</c>, and it rides the same <c>ItemComponentLayout.TypedEntityData</c> axis.</summary>
    public static ItemComponentCodec BeesV1_21_9 { get; } = new BeesCodecImpl(typedEntityData: true);

    /// <summary><c>minecraft:can_break</c> on 766-769.</summary>
    public static ItemComponentCodec CanBreakV1_20_5 { get; } = new AdventureModePredicateCodecImpl(DataComponents.CanBreak);

    /// <summary><c>minecraft:can_place_on</c> on 766-769.</summary>
    public static ItemComponentCodec CanPlaceOnV1_20_5 { get; } = new AdventureModePredicateCodecImpl(DataComponents.CanPlaceOn);

    /// <summary><c>minecraft:consumable</c> on protocols 768-773: float seconds, animation VarInt, sound holder, particle boolean, then a VarInt-counted list of consume effects.</summary>
    public static ItemComponentCodec Consumable { get; } = new ConsumableCodecImpl(tridentAnimation: false, v26_3Effects: false, optionalSound: false);

    /// <summary><c>minecraft:consumable</c> on 774-776: the same wire form. 1.21.11 renamed animation 5 from <c>spear</c> to <c>trident</c> and added a new <c>spear</c>, which only the data form shows.</summary>
    public static ItemComponentCodec ConsumableV1_21_11 { get; } = new ConsumableCodecImpl(tridentAnimation: true, v26_3Effects: false, optionalSound: false);

    /// <summary><c>minecraft:consumable</c> on 777: the 768 form with the 26.3 consume effects.</summary>
    public static ItemComponentCodec ConsumableV26_3 { get; } = new ConsumableCodecImpl(tridentAnimation: true, v26_3Effects: true, optionalSound: false);

    /// <summary><c>minecraft:consumable</c> from 778: the 777 form with an optional sound.</summary>
    public static ItemComponentCodec ConsumableV26_4 { get; } = new ConsumableCodecImpl(tridentAnimation: true, v26_3Effects: true, optionalSound: true);

    /// <summary><c>minecraft:damage_resistant</c> on 768-774: a bare tag identifier string.</summary>
    public static ItemComponentCodec DamageResistant { get; } = new DamageResistantCodecImpl(holderSetForm: false);

    /// <summary><c>minecraft:damage_resistant</c> on 775/776: a holder set whose marker VarInt precedes either a tag identifier or direct holder ids.</summary>
    public static ItemComponentCodec DamageResistantV26_1 { get; } = new DamageResistantCodecImpl(holderSetForm: true);

    /// <summary><c>minecraft:death_protection</c> on 768-776: a VarInt-counted list of consume effects.</summary>
    public static ItemComponentCodec DeathProtection { get; } = new DeathProtectionCodecImpl(v26_3Effects: false);

    /// <summary><c>minecraft:death_protection</c> from 777: the same list with the 26.3 consume effects.</summary>
    public static ItemComponentCodec DeathProtectionV26_3 { get; } = new DeathProtectionCodecImpl(v26_3Effects: true);

    /// <summary><c>minecraft:enchantable</c> from 768: one VarInt, unchanged through protocol 776.</summary>
    public static ItemComponentCodec Enchantable { get; } = new EnchantableCodecImpl();

    /// <summary><c>minecraft:equippable</c> on 768/769: slot, equip sound, optional asset/model id, optional camera overlay, optional entity-type holder set, then dispensable/swappable/damage_on_hurt. 1.21.4 renamed the third field from <c>model</c> to <c>assetId</c>; it remains the same identifier string on the wire.</summary>
    public static ItemComponentCodec EquippableV1_21_2 { get; } = new EquippableCodecImpl(hasEquipOnInteract: false, hasShearing: false);

    /// <summary><c>minecraft:equippable</c> on 770: 1.21.5 appended <c>equipOnInteract</c>.</summary>
    public static ItemComponentCodec EquippableV1_21_5 { get; } = new EquippableCodecImpl(hasEquipOnInteract: true, hasShearing: false);

    /// <summary><c>minecraft:equippable</c> from 771: 1.21.6 appended <c>canBeSheared</c> and a <c>shearingSound</c>. Unchanged through 26.2.</summary>
    public static ItemComponentCodec EquippableV1_21_6 { get; } = new EquippableCodecImpl(hasEquipOnInteract: true, hasShearing: true);

    /// <summary><c>minecraft:equippable</c> from 778: the 771 form with both sounds optional.</summary>
    public static ItemComponentCodec EquippableV26_4 { get; } = new EquippableCodecImpl(hasEquipOnInteract: true, hasShearing: true, optionalSounds: true);

    /// <summary><c>minecraft:instrument</c> on 766/767: a holder marker; the inline branch is a sound holder, VarInt use duration in ticks, and float range.</summary>
    public static ItemComponentCodec InstrumentV1_20_5 { get; } =
        new InstrumentCodecImpl(v1_21_2Form: false, eitherWrapped: false, ComponentWireEra.Legacy);

    /// <summary><c>minecraft:instrument</c> on 768/769: 1.21.2 changed the direct form's use duration from a VarInt tick count to a FLOAT second count AND appended a description component.</summary>
    public static ItemComponentCodec InstrumentV1_21_2 { get; } =
        new InstrumentCodecImpl(v1_21_2Form: true, eitherWrapped: false, ComponentWireEra.Legacy);

    /// <summary><c>minecraft:instrument</c> on 770-774: a leading boolean chooses between the holder form and a bare registry-key identifier.</summary>
    public static ItemComponentCodec InstrumentV1_21_5 { get; } =
        new InstrumentCodecImpl(v1_21_2Form: true, eitherWrapped: true, ComponentWireEra.Modern);

    /// <summary><c>minecraft:instrument</c> on 775/776: the leading branch boolean is absent, leaving the holder form directly.</summary>
    public static ItemComponentCodec InstrumentV26_1 { get; } =
        new InstrumentCodecImpl(v1_21_2Form: true, eitherWrapped: false, ComponentWireEra.Modern);

    /// <summary><c>minecraft:instrument</c> from 777: the direct form carries a VarInt durability cost between the range and the description.</summary>
    public static ItemComponentCodec InstrumentV26_3 { get; } =
        new InstrumentCodecImpl(v1_21_2Form: true, eitherWrapped: false, ComponentWireEra.Modern, hasDurabilityDamage: true);

    /// <summary><c>minecraft:painting/variant</c> on protocol 770: a registry holder whose inline branch is width, height, asset id, optional title, and optional author.</summary>
    public static ItemComponentCodec PaintingVariant { get; } = new PaintingVariantCodecImpl(inlineDataForm: true);

    /// <summary><c>minecraft:painting/variant</c> from protocol 771: the 770 wire form. Only the data form changed: an inline variant no longer has one.</summary>
    public static ItemComponentCodec PaintingVariantV1_21_6 { get; } = new PaintingVariantCodecImpl(inlineDataForm: false);

    /// <summary><c>minecraft:jukebox_playable</c> on 767-769: a leading boolean chooses a holder or bare registry-key identifier, followed by a <c>showInTooltip</c> boolean. The component does not exist on 766.</summary>
    public static ItemComponentCodec JukeboxPlayableV1_21 { get; } =
        new JukeboxPlayableCodecImpl(eitherWrapped: true, hasShowInTooltip: true, ComponentWireEra.Legacy);

    /// <summary><c>minecraft:jukebox_playable</c> on 770-774: 1.21.5 dropped the trailing <c>showInTooltip</c> BOOL (it moved to <c>tooltip_display</c>) and kept the holder-or-inline wrapper.</summary>
    public static ItemComponentCodec JukeboxPlayableV1_21_5 { get; } =
        new JukeboxPlayableCodecImpl(eitherWrapped: true, hasShowInTooltip: false, ComponentWireEra.Modern);

    /// <summary><c>minecraft:jukebox_playable</c> on 775/776: both wrapper booleans are absent, leaving the holder form directly.</summary>
    public static ItemComponentCodec JukeboxPlayableV26_1 { get; } =
        new JukeboxPlayableCodecImpl(eitherWrapped: false, hasShowInTooltip: false, ComponentWireEra.Modern);

    /// <summary><c>minecraft:lodestone_tracker</c> on every component era: an optional dimension identifier and packed block-position long, followed by a tracked boolean. The layout is unchanged on 766-776.</summary>
    public static ItemComponentCodec LodestoneTracker { get; } = new LodestoneTrackerCodecImpl();

    /// <summary><c>minecraft:repairable</c> from 768: a holder set, unchanged through protocol 776.</summary>
    public static ItemComponentCodec Repairable { get; } = new HolderSetComponentCodec(
        DataComponents.Repairable,
        RegistryNames.Item,
        field: "items",
        static set => new RepairableComponent(set),
        static v => ((RepairableComponent)v).Items);

    /// <summary><c>minecraft:suspicious_stew_effects</c> on every component era: a VarInt-counted list of mob-effect holder ids and VarInt durations. The layout is unchanged on 766-776.</summary>
    public static ItemComponentCodec SuspiciousStewEffects { get; } = new SuspiciousStewEffectsCodecImpl();

    /// <summary><c>minecraft:use_cooldown</c> from 768: float seconds plus an optional cooldown-group identifier, unchanged through protocol 776.</summary>
    public static ItemComponentCodec UseCooldown { get; } = new UseCooldownCodecImpl();

    // Shared wire readers and writers

    /// <summary>A leading VarInt of 0 selects the inline branch; any other value <c>n</c> is a registry reference with network id <c>n - 1</c>.</summary>
    private static SoundEventRef ReadSoundEvent(ref PacketReader reader)
    {
        int marker = reader.ReadVarInt();
        if (marker != 0)
            return new SoundEventRef(marker - 1);

        var soundId = Identifier.Parse(reader.ReadString());
        float? fixedRange = reader.ReadBool() ? reader.ReadFloat() : null;
        return new SoundEventRef(null, soundId, fixedRange);
    }

    private static void WriteSoundEvent(ref PacketWriter writer, SoundEventRef sound)
    {
        if (sound.RegistryId is { } id)
        {
            writer.WriteVarInt(id + 1);
            return;
        }

        writer.WriteVarInt(0);
        writer.WriteString((sound.SoundId ?? Identifier.Minecraft("empty")).ToString());
        writer.WriteOptionalStruct(sound.FixedRange, static (ref PacketWriter w, float r) => w.WriteFloat(r));
    }

    /// <summary>A holder set starts with a VarInt marker: 0 means a tag identifier follows, while <c>n</c> means <c>n - 1</c> direct holder ids. The zero value selects the tag branch rather than an empty list.</summary>
    internal static HolderSetRef ReadHolderSetRef(ref PacketReader reader)
    {
        int marker = reader.ReadVarInt();
        if (marker == 0)
            return new HolderSetRef(Identifier.Parse(reader.ReadString()), []);

        int count = marker - 1;
        if (count < 0)
            throw new ProtocolViolationException($"A holder set carries a negative entry count ({count}).");

        var ids = new int[count];
        for (int i = 0; i < count; i++)
            ids[i] = reader.ReadVarInt();

        return new HolderSetRef(null, ids);
    }

    internal static void WriteHolderSetRef(ref PacketWriter writer, HolderSetRef set)
    {
        if (set.Tag is { } tag)
        {
            writer.WriteVarInt(0);
            writer.WriteString(tag.ToString());
            return;
        }

        writer.WriteVarInt(set.Ids.Count + 1);
        foreach (int id in set.Ids)
            writer.WriteVarInt(id);

    }

    /// <summary>A bare tag identifier, which some components carry where a later protocol has a holder set.</summary>
    private static HolderSetRef ReadTagRef(ref PacketReader reader) => new(Identifier.Parse(reader.ReadString()), []);

    private static void WriteTagRef(ref PacketWriter writer, HolderSetRef set) =>
        writer.WriteString((set.Tag ?? throw new ProtocolViolationException("This protocol carries a bare tag here, but the value is a direct holder set.")).ToString());

    /// <summary>A holder marker: 0 announces an inline value, and <c>n</c> is the registry entry <c>n - 1</c>.</summary>
    private static int ReadHolderMarker(ref PacketReader reader)
    {
        int marker = reader.ReadVarInt();
        return marker >= 0 ? marker : throw new ProtocolViolationException($"Registry holder marker {marker} is negative.");
    }

    /// <summary>One consume effect: a plain VarInt type id followed by the selected payload. The five types and their id order are unchanged from protocol 768. From 777 <c>teleport_randomly</c> carries a directional-particles flag after its diameter.</summary>
    /// <remarks>The <c>apply_effects</c> branch reuses the potion effect reader and writer. Unlike potion contents it keeps an effect's hidden effects, because vanilla writes and hashes them here.</remarks>
    private static ConsumeEffectEntry ReadConsumeEffect(ref PacketReader reader, bool v26_3)
    {
        int typeId = reader.ReadVarInt();
        switch (typeId)
        {
            case 0:
                {
                    // apply_effects: effect list followed by a float probability.
                    MobEffectDetail[] effects = reader.ReadList((ref PacketReader r) => PotionContentsCodecImpl.ReadEffect(ref r, keepsHiddenEffect: true));
                    float probability = reader.ReadFloat();
                    return new ConsumeEffectEntry(typeId, effects, probability);
                }

            case 1:
                return new ConsumeEffectEntry(typeId, RemoveEffects: ReadHolderSetRef(ref reader));

            case 2:
                // clear_all_effects has zero payload bytes.
                return new ConsumeEffectEntry(typeId);

            case 3:
                return new ConsumeEffectEntry(typeId, TeleportDiameter: reader.ReadFloat()) { DirectionalParticles = !v26_3 || reader.ReadBool() };

            case 4:
                return new ConsumeEffectEntry(typeId, Sound: ReadSoundEvent(ref reader));

            default:
                // A type id outside the five vanilla ones cannot be parsed and the compact wire has no length prefix to skip past, so this is a genuine framing dead end rather than a modeling gap. Faulting here is the same call the era table makes for an out-of-range component id.
                throw new ProtocolViolationException(
                    $"Consume-effect type id {typeId} is not one of the five vanilla types, so the rest of the payload cannot be located.");
        }
    }

    private static void WriteConsumeEffect(ref PacketWriter writer, ConsumeEffectEntry effect, bool v26_3)
    {
        writer.WriteVarInt(effect.TypeId);
        switch (effect.TypeId)
        {
            case 0:
                writer.WriteList(
                    effect.ApplyEffects ?? [],
                    (ref PacketWriter w, MobEffectDetail e) => PotionContentsCodecImpl.WriteEffect(ref w, e, keepsHiddenEffect: true));
                writer.WriteFloat(effect.Probability);
                break;

            case 1:
                WriteHolderSetRef(ref writer, effect.RemoveEffects ?? new HolderSetRef(null, []));
                break;

            case 2:
                break;

            case 3:
                writer.WriteFloat(effect.TeleportDiameter);
                if (v26_3)
                    writer.WriteBool(effect.DirectionalParticles);

                break;

            case 4:
                WriteSoundEvent(ref writer, effect.Sound ?? new SoundEventRef(0));
                break;

            default:
                throw new ProtocolViolationException(
                    $"Consume-effect type id {effect.TypeId} is not one of the five vanilla types and cannot be encoded.");
        }
    }

    /// <summary>The data form dispatches on the effect type's name.</summary>
    private static int HashConsumeEffect(in HashOps ops, PacketCodecContext context, ConsumeEffectEntry effect)
    {
        var fields = new HashFields(ops);
        switch (effect.TypeId)
        {
            case 0:
                return fields.String("type", "minecraft:apply_effects")
                    .Add("effects", ops.List(HashEach(ops, effect.ApplyEffects ?? [], (o, e) => HashEffect(o, context, e))))
                    .Float("probability", effect.Probability, 1.0f)
                    .Build();
            case 1:
                return fields.String("type", "minecraft:remove_effects")
                    .Add("effects", HashHolderSet(ops, context, RegistryNames.MobEffect, effect.RemoveEffects ?? new HolderSetRef(null, [])))
                    .Build();
            case 2:
                return fields.String("type", "minecraft:clear_all_effects").Build();
            case 3:
                return fields.String("type", "minecraft:teleport_randomly")
                    .Float("diameter", effect.TeleportDiameter, 16.0f)
                    .Bool("directional_particles", effect.DirectionalParticles, true)
                    .Build();
            case 4:
                return fields.String("type", "minecraft:play_sound")
                    .Add("sound", HashSound(ops, context, effect.Sound ?? new SoundEventRef(0)))
                    .Build();
            default:
                throw new ComponentHashUnavailableException($"Consume-effect type id {effect.TypeId} has no data form.");
        }
    }

    // Concrete codec kinds

    /// <summary>A component whose entire payload is one holder set. Its data form is the set itself, or a map that holds the set under <paramref name="field"/>. With <paramref name="bareTag"/> the wire has a tag identifier and no holder set.</summary>
    private sealed class HolderSetComponentCodec(DataComponentType type, Identifier registryId, string? field, Func<HolderSetRef, object> wrap, Func<object, HolderSetRef> unwrap, bool bareTag = false)
        : ItemComponentCodec(type)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            wrap(bareTag ? ReadTagRef(ref reader) : ReadHolderSetRef(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            if (bareTag)
                WriteTagRef(ref writer, unwrap(value));
            else
                WriteHolderSetRef(ref writer, unwrap(value));
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            int set = HashHolderSet(ops, context, registryId, unwrap(value));
            return field is null ? set : new HashFields(ops).Add(field, set).Build();
        }
    }

    /// <summary><c>minecraft:enchantable</c>: one VarInt, which the data form wraps in a map.</summary>
    private sealed class EnchantableCodecImpl() : ItemComponentCodec(DataComponents.Enchantable)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new EnchantableComponent(reader.ReadVarInt());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteVarInt(((EnchantableComponent)value).Value);

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) =>
            new HashFields(ops).Int("value", ((EnchantableComponent)value).Value).Build();
    }

    /// <summary><c>minecraft:banner_patterns</c>: a VarInt-counted list of (pattern holder, dye-color VarInt). The pattern holder's inline branch is an asset identifier followed by a translation key; both values are retained so the inline branch re-encodes exactly.</summary>
    private sealed class BannerPatternsCodecImpl() : ItemComponentCodec(DataComponents.BannerPatterns)
    {
        private const string ReferencePrefix = "banner_pattern_";

        private const string DirectId = "banner_pattern_direct";

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            BannerPatternLayer[] layers = reader.ReadList(static (ref PacketReader r) => ReadLayer(ref r));
            return new BannerPatternsComponent(layers);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteList(((BannerPatternsComponent)value).Layers, static (ref PacketWriter w, BannerPatternLayer l) => WriteLayer(ref w, l));

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            IReadOnlyList<BannerPatternLayer> layers = ((BannerPatternsComponent)value).Layers;
            return ops.List(HashEach(ops, layers, (o, layer) => new HashFields(o)
                .Add("pattern", HashPattern(o, context, layer))
                .String("color", layer.Color)
                .Build()));
        }

        private static int HashPattern(HashOps ops, PacketCodecContext context, BannerPatternLayer layer) =>
            layer.AssetId is { } assetId
                ? new HashFields(ops).Id("asset_id", assetId).String("translation_key", layer.TranslationKey ?? string.Empty).Build()
                : HashPlaceholder(ops, context, RegistryNames.BannerPattern, layer.Pattern, ReferencePrefix);

        private static BannerPatternLayer ReadLayer(ref PacketReader reader)
        {
            int marker = reader.ReadVarInt();
            if (marker != 0)
                return new BannerPatternLayer(
                    new Identifier("umpk", $"{ReferencePrefix}{marker - 1}"),
                    DyeColorNames.Name(reader.ReadVarInt()));

            var assetId = Identifier.Parse(reader.ReadString());
            string translationKey = reader.ReadString();
            return new BannerPatternLayer(
                new Identifier("umpk", DirectId), DyeColorNames.Name(reader.ReadVarInt()), assetId, translationKey);
        }

        private static void WriteLayer(ref PacketWriter writer, BannerPatternLayer layer)
        {
            if (layer.AssetId is { } assetId)
            {
                writer.WriteVarInt(0);
                writer.WriteString(assetId.ToString());
                writer.WriteString(layer.TranslationKey ?? string.Empty);
            }
            else
                writer.WriteVarInt(ParseReference(layer.Pattern) + 1);

            writer.WriteVarInt(DyeColorNames.Id(layer.Color));
        }

        private static int ParseReference(Identifier id) =>
            string.Equals(id.Namespace, "umpk", StringComparison.Ordinal)
            && id.Path.StartsWith(ReferencePrefix, StringComparison.Ordinal)
            && int.TryParse(id.Path.AsSpan(ReferencePrefix.Length), out int raw)
                ? raw
                : 0;
    }

    /// <summary><c>minecraft:bees</c>: a VarInt-counted list of occupants, each an entity-data payload then two VarInts (ticks in hive, minimum ticks in hive). The entity-data payload is a bare network-NBT compound through 772 and a VarInt entity-type id plus the compound from 773.</summary>
    private sealed class BeesCodecImpl(bool typedEntityData) : ItemComponentCodec(DataComponents.Bees)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            bool typed = typedEntityData;
            BeeOccupant[] occupants = reader.ReadList((ref PacketReader r) =>
            {
                int? entityTypeId = typed ? r.ReadVarInt() : null;
                NbtCompound data = AsCompound(r.ReadNbt(ItemCodecPrimitives.NetworkNbt));
                int ticksInHive = r.ReadVarInt();
                int minTicksInHive = r.ReadVarInt();
                return new BeeOccupant(data, ticksInHive, minTicksInHive, entityTypeId);
            });

            return new BeesComponent(occupants);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            bool typed = typedEntityData;
            writer.WriteList(((BeesComponent)value).Occupants, (ref PacketWriter w, BeeOccupant o) =>
            {
                if (typed)
                {
                    if (o.EntityTypeId is not { } typeId)
                    {
                        // 1.21.9 put the entity type on the wire ahead of the tag and gave it no default;
                        // guessing one would desynchronize the rest of the component list.
                        throw new ProtocolViolationException(
                            "A bee occupant needs an entity-type id on this protocol (1.21.9 moved it onto the wire).");
                    }

                    w.WriteVarInt(typeId);
                }

                w.WriteNbt(o.EntityData, ItemCodecPrimitives.NetworkNbt);
                w.WriteVarInt(o.TicksInHive);
                w.WriteVarInt(o.MinTicksInHive);
            });
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            IReadOnlyList<BeeOccupant> occupants = ((BeesComponent)value).Occupants;
            var hashes = new int[occupants.Count];
            for (int i = 0; i < hashes.Length; i++)
                hashes[i] = ops.Map(
                [
                    (ops.String("entity_data"), HashTypedNbt(ops, context, RegistryNames.EntityType, occupants[i].EntityTypeId, occupants[i].EntityData)),
                    (ops.String("ticks_in_hive"), ops.Int(occupants[i].TicksInHive)),
                    (ops.String("min_ticks_in_hive"), ops.Int(occupants[i].MinTicksInHive)),
                ]);

            return ops.List(hashes);
        }
    }

    /// <summary><c>minecraft:can_break</c> and <c>minecraft:can_place_on</c> on 766-769 only: a VarInt-counted predicate list followed by <c>showInTooltip</c>. The layout is unchanged across those protocols.</summary>
    /// <remarks>This codec is deliberately unbound on 770-776. Those protocols remove the trailing tooltip boolean and append component matchers to every block predicate. The predicate-dispatch half is a VarInt-counted list of type VarInts and self-delimiting NBT values, so unknown predicate types could be skipped. The exact-match half instead carries component-type VarInts followed by compact, recursive component payloads with no length prefix. An unknown component therefore loses framing. A partial model would turn one dropped packet into a session-level framing failure.</remarks>
    private sealed class AdventureModePredicateCodecImpl(DataComponentType type) : ItemComponentCodec(type)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            BlockPredicateEntry[] predicates = reader.ReadList(static (ref PacketReader r) => ReadPredicate(ref r));
            bool showInTooltip = reader.ReadBool();
            return new AdventureModePredicateComponent(predicates, showInTooltip);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var predicate = (AdventureModePredicateComponent)value;
            writer.WriteList(predicate.Predicates, static (ref PacketWriter w, BlockPredicateEntry p) => WritePredicate(ref w, p));
            writer.WriteBool(predicate.ShowInTooltip);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            // Not reachable in practice: hashing only runs on the 1.21.5+ hashed-slot click path, and this codec is bound only on 766-769. Kept structural rather than throwing.
            var predicate = (AdventureModePredicateComponent)value;
            return ops.Map([(ops.String("predicates"), ops.Int(predicate.Predicates.Count))]);
        }

        /// <summary>One 766-769 block predicate: optional block holder set, optional state-property matchers, then an optional NBT predicate.</summary>
        private static BlockPredicateEntry ReadPredicate(ref PacketReader reader)
        {
            HolderSetRef? blocks = reader.ReadBool() ? ReadHolderSetRef(ref reader) : null;
            StatePropertyMatcher[]? properties = reader.ReadBool()
                ? reader.ReadList(static (ref PacketReader r) => ReadMatcher(ref r))
                : null;
            NbtCompound? nbt = reader.ReadBool() ? AsCompound(reader.ReadNbt(ItemCodecPrimitives.NetworkNbt)) : null;
            return new BlockPredicateEntry(blocks, properties, nbt);
        }

        private static void WritePredicate(ref PacketWriter writer, BlockPredicateEntry predicate)
        {
            if (predicate.Blocks is { } blocks)
            {
                writer.WriteBool(true);
                WriteHolderSetRef(ref writer, blocks);
            }
            else
                writer.WriteBool(false);

            if (predicate.Properties is { } properties)
            {
                writer.WriteBool(true);
                writer.WriteList(properties, static (ref PacketWriter w, StatePropertyMatcher m) => WriteMatcher(ref w, m));
            }
            else
                writer.WriteBool(false);

            if (predicate.Nbt is { } nbt)
            {
                writer.WriteBool(true);
                writer.WriteNbt(nbt, ItemCodecPrimitives.NetworkNbt);
            }
            else
                writer.WriteBool(false);

        }

        /// <summary>One state-property matcher: a name followed by a boolean that selects either one exact string or a pair of optional range-bound strings.</summary>
        private static StatePropertyMatcher ReadMatcher(ref PacketReader reader)
        {
            string name = reader.ReadString();
            if (reader.ReadBool())
                return new StatePropertyMatcher(name, Exact: true, reader.ReadString());

            string? min = reader.ReadOptional(static (ref PacketReader r) => r.ReadString());
            string? max = reader.ReadOptional(static (ref PacketReader r) => r.ReadString());
            return new StatePropertyMatcher(name, Exact: false, null, min, max);
        }

        private static void WriteMatcher(ref PacketWriter writer, StatePropertyMatcher matcher)
        {
            writer.WriteString(matcher.Name);
            if (matcher.Exact)
            {
                writer.WriteBool(true);
                writer.WriteString(matcher.Value ?? string.Empty);
                return;
            }

            writer.WriteBool(false);
            writer.WriteOptional(matcher.MinValue, static (ref PacketWriter w, string s) => w.WriteString(s));
            writer.WriteOptional(matcher.MaxValue, static (ref PacketWriter w, string s) => w.WriteString(s));
        }
    }

    // The value a component record holds when a 26.4+ optional sound is absent; the record's own flag says so.
    private static readonly SoundEventRef AbsentSound = new(0);

    /// <summary><c>minecraft:consumable</c> from 768.</summary>
    private sealed class ConsumableCodecImpl(bool tridentAnimation, bool v26_3Effects, bool optionalSound) : ItemComponentCodec(DataComponents.Consumable)
    {
        private readonly string[] _animations = tridentAnimation
            ? ["none", "eat", "drink", "block", "bow", "trident", "crossbow", "spyglass", "toot_horn", "brush", "bundle", "spear"]
            : ["none", "eat", "drink", "block", "bow", "spear", "crossbow", "spyglass", "toot_horn", "brush", "bundle"];

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            float consumeSeconds = reader.ReadFloat();
            int animation = reader.ReadVarInt();
            SoundEventRef? sound = optionalSound && !reader.ReadBool() ? null : ReadSoundEvent(ref reader);
            bool hasConsumeParticles = reader.ReadBool();
            ConsumeEffectEntry[] effects = reader.ReadList((ref PacketReader r) => ReadConsumeEffect(ref r, v26_3Effects));
            return new ConsumableComponent(consumeSeconds, animation, sound ?? AbsentSound, hasConsumeParticles, effects) { HasSound = sound is not null };
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var consumable = (ConsumableComponent)value;
            writer.WriteFloat(consumable.ConsumeSeconds);
            writer.WriteVarInt(consumable.Animation);
            if (optionalSound)
                writer.WriteBool(consumable.HasSound);

            if (consumable.HasSound || !optionalSound)
                WriteSoundEvent(ref writer, consumable.Sound);

            writer.WriteBool(consumable.HasConsumeParticles);
            writer.WriteList(consumable.OnConsumeEffects, (ref PacketWriter w, ConsumeEffectEntry e) => WriteConsumeEffect(ref w, e, v26_3Effects));
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var consumable = (ConsumableComponent)value;
            HashFields fields = new HashFields(ops)
                .Float("consume_seconds", consumable.ConsumeSeconds, 1.6f)
                .String("animation", consumable.Animation == 1 ? null : AnimationName(consumable.Animation));

            // Through 777 the sound is always on the wire and the data form omits the default one; from 778 absence is spelled on the wire.
            if (optionalSound ? consumable.HasSound : !IsSound(context, consumable.Sound, "entity.generic.eat"))
                fields.Add("sound", HashSound(ops, context, consumable.Sound));

            fields.Bool("has_consume_particles", consumable.HasConsumeParticles, true);
            if (consumable.OnConsumeEffects.Count > 0)
                fields.Add("on_consume_effects", ops.List(HashEach(ops, consumable.OnConsumeEffects, (o, e) => HashConsumeEffect(o, context, e))));

            return fields.Build();
        }

        private string AnimationName(int id) => id >= 0 && id < _animations.Length ? _animations[id] : _animations[0];
    }

    /// <summary><c>minecraft:damage_resistant</c>. On 768-774 the payload is a bare tag identifier; from 775 it is a full holder set. The two shapes share one record: the tag form decodes into <see cref="HolderSetRef.Tag"/>.</summary>
    private sealed class DamageResistantCodecImpl(bool holderSetForm) : ItemComponentCodec(DataComponents.DamageResistant)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new DamageResistantComponent(
                holderSetForm ? ReadHolderSetRef(ref reader) : ReadTagRef(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            HolderSetRef types = ((DamageResistantComponent)value).Types;
            if (holderSetForm)
                WriteHolderSetRef(ref writer, types);
            else
                WriteTagRef(ref writer, types);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) =>
            ops.Map([(ops.String("types"), HashHolderSet(ops, context, RegistryNames.DamageType, ((DamageResistantComponent)value).Types))]);
    }

    /// <summary><c>minecraft:death_protection</c> from 768: a list of consume effects.</summary>
    private sealed class DeathProtectionCodecImpl(bool v26_3Effects) : ItemComponentCodec(DataComponents.DeathProtection)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new DeathProtectionComponent(reader.ReadList((ref PacketReader r) => ReadConsumeEffect(ref r, v26_3Effects)));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteList(
                ((DeathProtectionComponent)value).DeathEffects,
                (ref PacketWriter w, ConsumeEffectEntry e) => WriteConsumeEffect(ref w, e, v26_3Effects));

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            IReadOnlyList<ConsumeEffectEntry> effects = ((DeathProtectionComponent)value).DeathEffects;
            var fields = new HashFields(ops);
            if (effects.Count > 0)
                fields.Add("death_effects", ops.List(HashEach(ops, effects, (o, e) => HashConsumeEffect(o, context, e))));

            return fields.Build();
        }
    }

    /// <summary><c>minecraft:equippable</c> from 768; four era shapes, see the bound properties.</summary>
    private sealed class EquippableCodecImpl(bool hasEquipOnInteract, bool hasShearing, bool optionalSounds = false) : ItemComponentCodec(DataComponents.Equippable)
    {
        private static readonly string[] Slots = ["mainhand", "feet", "legs", "chest", "head", "offhand", "body", "saddle"];

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int slot = reader.ReadVarInt();
            SoundEventRef? equipSound = optionalSounds && !reader.ReadBool() ? null : ReadSoundEvent(ref reader);
            Identifier? assetId = ReadOptionalIdentifier(ref reader);
            Identifier? cameraOverlay = ReadOptionalIdentifier(ref reader);
            HolderSetRef? allowedEntities = reader.ReadBool() ? ReadHolderSetRef(ref reader) : null;
            bool dispensable = reader.ReadBool();
            bool swappable = reader.ReadBool();
            bool damageOnHurt = reader.ReadBool();
            bool equipOnInteract = hasEquipOnInteract && reader.ReadBool();
            bool canBeSheared = hasShearing && reader.ReadBool();
            SoundEventRef? shearingSound = hasShearing && (!optionalSounds || reader.ReadBool()) ? ReadSoundEvent(ref reader) : null;
            return new EquippableComponent(
                slot, equipSound ?? AbsentSound, assetId, cameraOverlay, allowedEntities,
                dispensable, swappable, damageOnHurt, equipOnInteract, canBeSheared, shearingSound)
            {
                HasEquipSound = equipSound is not null,
            };
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var equippable = (EquippableComponent)value;
            writer.WriteVarInt(equippable.Slot);
            if (optionalSounds)
                writer.WriteBool(equippable.HasEquipSound);

            if (equippable.HasEquipSound || !optionalSounds)
                WriteSoundEvent(ref writer, equippable.EquipSound);

            WriteOptionalIdentifier(ref writer, equippable.AssetId);
            WriteOptionalIdentifier(ref writer, equippable.CameraOverlay);
            if (equippable.AllowedEntities is { } allowed)
            {
                writer.WriteBool(true);
                WriteHolderSetRef(ref writer, allowed);
            }
            else
                writer.WriteBool(false);

            writer.WriteBool(equippable.Dispensable);
            writer.WriteBool(equippable.Swappable);
            writer.WriteBool(equippable.DamageOnHurt);
            if (hasEquipOnInteract)
                writer.WriteBool(equippable.EquipOnInteract);

            if (hasShearing)
            {
                writer.WriteBool(equippable.CanBeSheared);
                if (optionalSounds)
                    writer.WriteBool(equippable.ShearingSound is not null);

                if (equippable.ShearingSound is not null || !optionalSounds)
                    WriteSoundEvent(ref writer, equippable.ShearingSound ?? new SoundEventRef(0));
            }
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var equippable = (EquippableComponent)value;
            HashFields fields = new HashFields(ops)
                .String("slot", equippable.Slot >= 0 && equippable.Slot < Slots.Length ? Slots[equippable.Slot] : Slots[0]);

            // Through 777 both sounds are always on the wire and the data form omits the default ones; from 778 absence is spelled on the wire.
            if (optionalSounds ? equippable.HasEquipSound : !IsSound(context, equippable.EquipSound, "item.armor.equip_generic"))
                fields.Add("equip_sound", HashSound(ops, context, equippable.EquipSound));

            fields.Id("asset_id", equippable.AssetId).Id("camera_overlay", equippable.CameraOverlay);
            if (equippable.AllowedEntities is { } allowed)
                fields.Add("allowed_entities", HashHolderSet(ops, context, RegistryNames.EntityType, allowed));

            fields.Bool("dispensable", equippable.Dispensable, true)
                .Bool("swappable", equippable.Swappable, true)
                .Bool("damage_on_hurt", equippable.DamageOnHurt, true)
                .Bool("equip_on_interact", equippable.EquipOnInteract, false)
                .Bool("can_be_sheared", equippable.CanBeSheared, false);
            if (equippable.ShearingSound is { } shearing && (optionalSounds || !IsSound(context, shearing, "item.shears.snip")))
                fields.Add("shearing_sound", HashSound(ops, context, shearing));

            return fields.Build();
        }
    }

    /// <summary><c>minecraft:instrument</c>; five era shapes, see the bound properties.</summary>
    private sealed class InstrumentCodecImpl(bool v1_21_2Form, bool eitherWrapped, ComponentWireEra era, bool hasDurabilityDamage = false)
        : ItemComponentCodec(DataComponents.Instrument)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            if (eitherWrapped && !reader.ReadBool())
            {
                // The wrapper's right branch is a bare registry-key identifier.
                return new InstrumentComponent(null, null, Identifier.Parse(reader.ReadString()));
            }

            int marker = reader.ReadVarInt();
            if (marker != 0)
                return new InstrumentComponent(marker - 1, null);

            SoundEventRef sound = ReadSoundEvent(ref reader);
            int? useDurationTicks = v1_21_2Form ? null : reader.ReadVarInt();
            float? useDurationSeconds = v1_21_2Form ? reader.ReadFloat() : null;
            float range = reader.ReadFloat();
            int durabilityDamage = hasDurabilityDamage ? reader.ReadVarInt() : 0;
            Component? description = v1_21_2Form ? ItemTextCodec.Read(ref reader, era) : null;
            return new InstrumentComponent(
                null, new InstrumentDetails(sound, useDurationTicks, useDurationSeconds, range, description) { DurabilityDamage = durabilityDamage });
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var instrument = (InstrumentComponent)value;
            if (eitherWrapped)
            {
                if (instrument.ReferenceKey is { } key)
                {
                    writer.WriteBool(false);
                    writer.WriteString(key.ToString());
                    return;
                }

                writer.WriteBool(true);
            }

            if (instrument.HolderId is { } id)
            {
                writer.WriteVarInt(id + 1);
                return;
            }

            InstrumentDetails details = instrument.Direct
                ?? throw new ProtocolViolationException("An instrument component carries neither a holder id nor an inline instrument.");

            writer.WriteVarInt(0);
            WriteSoundEvent(ref writer, details.Sound);
            if (v1_21_2Form)
                writer.WriteFloat(details.UseDurationSeconds ?? 0.0f);

            else
                writer.WriteVarInt(details.UseDurationTicks ?? 0);

            writer.WriteFloat(details.Range);
            if (hasDurabilityDamage)
                writer.WriteVarInt(details.DurabilityDamage);

            if (v1_21_2Form)
                ItemTextCodec.Write(ref writer, details.Description ?? Component.Text(string.Empty), era);

        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var instrument = (InstrumentComponent)value;
            if (instrument.HolderId is { } id)
                return HashHolder(ops, context, RegistryNames.Instrument, id);

            if (instrument.ReferenceKey is { } key)
                return ops.String(key.ToString());

            if (instrument.Direct is not { UseDurationSeconds: { } useDuration, Description: { } description } details)
                throw new ComponentHashUnavailableException("The inline instrument lacks a field that its data form requires.");

            return new HashFields(ops)
                .Add("sound_event", HashSound(ops, context, details.Sound))
                .Float("use_duration", useDuration)
                .Float("range", details.Range)
                .Int("durability_damage", details.DurabilityDamage, 0)
                .Add("description", ItemTextCodec.Hash(ops, description, era))
                .Build();
        }
    }

    /// <summary><c>minecraft:painting/variant</c>; the wire form is stable from protocol 770 onward.</summary>
    private sealed class PaintingVariantCodecImpl(bool inlineDataForm) : ItemComponentCodec(DataComponents.PaintingVariant)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int marker = reader.ReadVarInt();
            if (marker != 0)
                return new PaintingVariantComponent(marker - 1, null);

            int width = reader.ReadVarInt();
            int height = reader.ReadVarInt();
            Identifier assetId = Identifier.Parse(reader.ReadString());
            Component? title = reader.ReadOptional(static (ref PacketReader r) =>
                ItemTextCodec.Read(ref r, ComponentWireEra.Modern));
            Component? author = reader.ReadOptional(static (ref PacketReader r) =>
                ItemTextCodec.Read(ref r, ComponentWireEra.Modern));
            return new PaintingVariantComponent(
                null,
                new PaintingVariantDetails(width, height, assetId, title, author));
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var painting = (PaintingVariantComponent)value;
            if (painting.HolderId is { } id)
            {
                writer.WriteVarInt(id + 1);
                return;
            }

            PaintingVariantDetails direct = painting.Direct
                ?? throw new ProtocolViolationException("A painting-variant component carries neither a holder id nor an inline variant.");

            writer.WriteVarInt(0);
            writer.WriteVarInt(direct.Width);
            writer.WriteVarInt(direct.Height);
            writer.WriteString(direct.AssetId.ToString());
            writer.WriteOptional(direct.Title, static (ref PacketWriter w, Component component) =>
                ItemTextCodec.Write(ref w, component, ComponentWireEra.Modern));
            writer.WriteOptional(direct.Author, static (ref PacketWriter w, Component component) =>
                ItemTextCodec.Write(ref w, component, ComponentWireEra.Modern));
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var painting = (PaintingVariantComponent)value;
            if (painting.HolderId is { } id)
                return HashHolder(ops, context, RegistryNames.PaintingVariant, id);

            if (!inlineDataForm || painting.Direct is not { } direct)
                throw new ComponentHashUnavailableException("An inline painting variant has no data form on this protocol.");

            HashFields fields = new HashFields(ops)
                .Int("width", direct.Width)
                .Int("height", direct.Height)
                .Id("asset_id", direct.AssetId);
            if (direct.Title is { } title)
                fields.Add("title", ItemTextCodec.Hash(ops, title, ComponentWireEra.Modern));

            if (direct.Author is { } author)
                fields.Add("author", ItemTextCodec.Hash(ops, author, ComponentWireEra.Modern));

            return fields.Build();
        }
    }

    /// <summary><c>minecraft:jukebox_playable</c> from 767; three era shapes, see the bound properties.</summary>
    private sealed class JukeboxPlayableCodecImpl(bool eitherWrapped, bool hasShowInTooltip, ComponentWireEra era)
        : ItemComponentCodec(DataComponents.JukeboxPlayable)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int? holderId = null;
            JukeboxSongDetails? direct = null;
            Identifier? referenceKey = null;

            if (eitherWrapped && !reader.ReadBool())
                referenceKey = Identifier.Parse(reader.ReadString());

            else
            {
                int marker = reader.ReadVarInt();
                if (marker != 0)
                    holderId = marker - 1;

                else
                {
                    SoundEventRef sound = ReadSoundEvent(ref reader);
                    Component description = ItemTextCodec.Read(ref reader, era);
                    float lengthInSeconds = reader.ReadFloat();
                    int comparatorOutput = reader.ReadVarInt();
                    direct = new JukeboxSongDetails(sound, description, lengthInSeconds, comparatorOutput);
                }
            }

            bool showInTooltip = !hasShowInTooltip || reader.ReadBool();
            return new JukeboxPlayableComponent(holderId, direct, referenceKey, showInTooltip);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var playable = (JukeboxPlayableComponent)value;
            if (eitherWrapped && playable.ReferenceKey is { } key)
            {
                writer.WriteBool(false);
                writer.WriteString(key.ToString());
            }
            else
            {
                if (eitherWrapped)
                    writer.WriteBool(true);

                if (playable.HolderId is { } id)
                    writer.WriteVarInt(id + 1);

                else
                {
                    JukeboxSongDetails details = playable.Direct
                        ?? throw new ProtocolViolationException("A jukebox_playable component carries neither a holder id nor an inline song.");

                    writer.WriteVarInt(0);
                    WriteSoundEvent(ref writer, details.Sound);
                    ItemTextCodec.Write(ref writer, details.Description, era);
                    writer.WriteFloat(details.LengthInSeconds);
                    writer.WriteVarInt(details.ComparatorOutput);
                }
            }

            if (hasShowInTooltip)
                writer.WriteBool(playable.ShowInTooltip);

        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var playable = (JukeboxPlayableComponent)value;
            if (playable.HolderId is { } id)
                return HashHolder(ops, context, RegistryNames.JukeboxSong, id);

            return playable.ReferenceKey is { } key
                ? ops.String(key.ToString())
                : throw new ComponentHashUnavailableException("An inline jukebox song has no data form.");
        }
    }

    /// <summary><c>minecraft:lodestone_tracker</c>: an optional dimension identifier and 1.14+ packed block-position long (x, z, y), followed by a tracked boolean.</summary>
    private sealed class LodestoneTrackerCodecImpl() : ItemComponentCodec(DataComponents.LodestoneTracker)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            Identifier? dimension = null;
            BlockPos? position = null;
            if (reader.ReadBool())
            {
                dimension = Identifier.Parse(reader.ReadString());
                position = reader.ReadBlockPos(BlockPosLayout.Packed114);
            }

            return new LodestoneTrackerComponent(dimension, position, reader.ReadBool());
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var tracker = (LodestoneTrackerComponent)value;
            if (tracker.Dimension is { } dimension && tracker.Position is { } position)
            {
                writer.WriteBool(true);
                writer.WriteString(dimension.ToString());
                writer.WriteBlockPos(position, BlockPosLayout.Packed114);
            }
            else
                writer.WriteBool(false);

            writer.WriteBool(tracker.Tracked);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var tracker = (LodestoneTrackerComponent)value;
            var fields = new HashFields(ops);
            if (tracker.Dimension is { } dimension && tracker.Position is { } position)
                fields.Add("target", new HashFields(ops)
                    .Id("dimension", dimension)
                    .Add("pos", ops.IntList([position.X, position.Y, position.Z]))
                    .Build());

            return fields.Bool("tracked", tracker.Tracked, true).Build();
        }
    }

    /// <summary><c>minecraft:suspicious_stew_effects</c>: a list of (mob-effect holder id, VarInt duration).</summary>
    private sealed class SuspiciousStewEffectsCodecImpl() : ItemComponentCodec(DataComponents.SuspiciousStewEffects)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            MobEffectDetail[] effects = reader.ReadList(static (ref PacketReader r) =>
            {
                int effectId = ItemCodecPrimitives.ReadHolderId(ref r);
                int duration = r.ReadVarInt();

                // The stew wire carries only the effect and its duration; the remaining MobEffectDetail members keep their defaults and are not written back, so the round trip stays exact.
                return new MobEffectDetail(new Identifier("umpk", $"effect_{effectId}"), 0, duration);
            });

            return new SuspiciousStewEffectsComponent(effects);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteList(((SuspiciousStewEffectsComponent)value).Effects, static (ref PacketWriter w, MobEffectDetail e) =>
            {
                ItemCodecPrimitives.WriteHolderId(ref w, ParseEffectId(e.Effect));
                w.WriteVarInt(e.Duration);
            });

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            IReadOnlyList<MobEffectDetail> effects = ((SuspiciousStewEffectsComponent)value).Effects;
            return ops.List(HashEach(ops, effects, (o, effect) => new HashFields(o)
                .Add("id", HashEffectId(o, context, effect.Effect))
                .Int("duration", effect.Duration, 160)
                .Build()));
        }

        private static int ParseEffectId(Identifier id)
        {
            const string prefix = "effect_";
            return string.Equals(id.Namespace, "umpk", StringComparison.Ordinal)
                && id.Path.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(id.Path.AsSpan(prefix.Length), out int raw)
                    ? raw
                    : 0;
        }
    }

    /// <summary><c>minecraft:use_cooldown</c> from 768: a FLOAT then an optional identifier.</summary>
    private sealed class UseCooldownCodecImpl() : ItemComponentCodec(DataComponents.UseCooldown)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            float seconds = reader.ReadFloat();
            return new UseCooldownComponent(seconds, ReadOptionalIdentifier(ref reader));
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var cooldown = (UseCooldownComponent)value;
            writer.WriteFloat(cooldown.Seconds);
            WriteOptionalIdentifier(ref writer, cooldown.CooldownGroup);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var cooldown = (UseCooldownComponent)value;
            var entries = new List<(int, int)> { (ops.String("seconds"), ops.Float(cooldown.Seconds)) };
            if (cooldown.CooldownGroup is { } group)
                entries.Add((ops.String("cooldown_group"), ops.String(group.ToString())));

            return ops.Map(entries);
        }
    }

    private static Identifier? ReadOptionalIdentifier(ref PacketReader reader) =>
        reader.ReadBool() ? Identifier.Parse(reader.ReadString()) : null;

    private static void WriteOptionalIdentifier(ref PacketWriter writer, Identifier? id)
    {
        if (id is { } present)
        {
            writer.WriteBool(true);
            writer.WriteString(present.ToString());
        }
        else
            writer.WriteBool(false);

    }
}
