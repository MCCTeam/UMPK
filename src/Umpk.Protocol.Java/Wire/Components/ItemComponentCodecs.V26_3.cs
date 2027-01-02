using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

// The weapon, entity-variant and 26.3 component families, in the order of the vanilla component registry where that is practical. Together with the older families they give every component id from protocol 770 on a codec.
internal static partial class ItemComponentCodecs
{
    /// <summary>Builds the codecs of these families for one era. A codec whose id the era does not declare drops out of the table.</summary>
    /// <param name="unwrappedHolders">775+: the references are plain holders and the sets are holder sets. Before that some references are either a holder or a bare name, and some sets are a bare tag.</param>
    /// <param name="paletteForm">777+: an inline trim material names a palette.</param>
    /// <returns>The codecs.</returns>
    public static ItemComponentCodec[] MakeLateComponents(bool unwrappedHolders, bool paletteForm) =>
    [
        new UseEffectsCodecImpl(),
        MakeHolder(DataComponents.DamageType, RegistryNames.DamageType, eitherWrapped: !unwrappedHolders),
        new WeaponCodecImpl(),
        new AttackRangeCodecImpl(),
        new BlocksAttacksCodecImpl(bypassedByTag: !unwrappedHolders),
        new KineticWeaponCodecImpl(),
        new SwingAnimationCodecImpl(DataComponents.SwingAnimation),
        new SwingAnimationCodecImpl(DataComponents.AttackAnimation),
        new SwingAnimationCodecImpl(DataComponents.InteractAnimation),
        MakeHolder(DataComponents.BlockTransformer, RegistryNames.BlockTransformer),
        new VillagerFoodCodecImpl(),

        // dispense_behavior has no network codec of its own, so its data form travels as one NBT tag.
        new NbtPayloadCodec(DataComponents.DispenseBehavior),
        new ProvidesTrimMaterialCodecImpl(eitherWrapped: !unwrappedHolders, paletteForm),
        new HolderSetComponentCodec(
            DataComponents.ProvidesBannerPatterns,
            RegistryNames.BannerPattern,
            field: null,
            static set => new ProvidesBannerPatternsComponent(set),
            static v => ((ProvidesBannerPatternsComponent)v).Patterns,
            bareTag: !unwrappedHolders),
        new BreakSoundCodecImpl(),
        new CompostableCodecImpl(),
        new CookingFuelCodecImpl(),
        new BrewingFuelCodecImpl(),
        new MobVisibilityCodecImpl(),
        MakeHolder(DataComponents.VillagerVariant, RegistryNames.VillagerType),
        MakeHolder(DataComponents.WolfVariant, RegistryNames.WolfVariant),
        MakeHolder(DataComponents.WolfSoundVariant, RegistryNames.WolfSoundVariant),
        new NamedVariantCodec(DataComponents.FoxVariant, VariantFallback.First, "red", "snow"),
        new NamedVariantCodec(DataComponents.SalmonSize, VariantFallback.Clamp, "small", "medium", "large"),
        new NamedVariantCodec(DataComponents.ParrotVariant, VariantFallback.Clamp, "red_blue", "blue", "green", "yellow_blue", "gray"),
        new TropicalFishPatternCodecImpl(),
        new NamedVariantCodec(DataComponents.MooshroomVariant, VariantFallback.Clamp, "red", "brown"),
        new RabbitVariantCodecImpl(),
        MakeHolder(DataComponents.PigVariant, RegistryNames.PigVariant),
        MakeHolder(DataComponents.PigSoundVariant, RegistryNames.PigSoundVariant),
        MakeHolder(DataComponents.CowVariant, RegistryNames.CowVariant),
        MakeHolder(DataComponents.CowSoundVariant, RegistryNames.CowSoundVariant),
        MakeHolder(DataComponents.ChickenVariant, RegistryNames.ChickenVariant, eitherWrapped: !unwrappedHolders),
        MakeHolder(DataComponents.ChickenSoundVariant, RegistryNames.ChickenSoundVariant),
        MakeHolder(DataComponents.ZombieNautilusVariant, RegistryNames.ZombieNautilusVariant, eitherWrapped: !unwrappedHolders),
        MakeHolder(DataComponents.FrogVariant, RegistryNames.FrogVariant),
        new NamedVariantCodec(DataComponents.HorseVariant, VariantFallback.Wrap, "white", "creamy", "chestnut", "brown", "black", "gray", "dark_brown"),
        new NamedVariantCodec(DataComponents.LlamaVariant, VariantFallback.Clamp, "creamy", "white", "brown", "gray"),
        new NamedVariantCodec(DataComponents.AxolotlVariant, VariantFallback.First, "lucy", "wild", "gold", "cyan", "blue"),
        MakeHolder(DataComponents.CatVariant, RegistryNames.CatVariant),
        MakeHolder(DataComponents.CatSoundVariant, RegistryNames.CatSoundVariant),
        MakeHolder(DataComponents.ProvidesPotteryPattern, RegistryNames.DecoratedPotPattern),
        new SignTextCodecImpl(DataComponents.SignTextFront),
        new SignTextCodecImpl(DataComponents.SignTextBack),
        new UnitMarkerCodec(DataComponents.Waxed),
        MakeDyeColor(DataComponents.CushionColor),
    ];

    private static RegistryHolderCodec MakeHolder(DataComponentType type, Identifier registryId, bool eitherWrapped = false) => new(type, registryId, eitherWrapped);

    /// <summary>A plain registry reference: the VarInt network id, with no inline branch and no offset. The either-wrapped form has a leading boolean, and its false branch is the entry's name. The data form is the name in both cases.</summary>
    private sealed class RegistryHolderCodec(DataComponentType type, Identifier registryId, bool eitherWrapped) : ItemComponentCodec(type)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            eitherWrapped && !reader.ReadBool()
                ? new RegistryHolderComponent(-1) { Key = Identifier.Parse(reader.ReadString()) }
                : new RegistryHolderComponent(reader.ReadVarInt());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var holder = (RegistryHolderComponent)value;
            if (!eitherWrapped && holder.Key is not null)
                throw new ProtocolViolationException($"{Type.Id} has no branch for a bare name on this protocol.");

            if (eitherWrapped)
                writer.WriteBool(holder.Key is null);

            if (holder.Key is { } key)
                writer.WriteString(key.ToString());
            else
                writer.WriteVarInt(holder.NetworkId);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var holder = (RegistryHolderComponent)value;
            return holder.Key is { } key ? ops.String(key.ToString()) : HashHolder(ops, context, registryId, holder.NetworkId);
        }
    }

    /// <summary>What vanilla makes of a variant id outside its table.</summary>
    private enum VariantFallback
    {
        /// <summary>The first variant.</summary>
        First,

        /// <summary>The nearest variant.</summary>
        Clamp,

        /// <summary>The id modulo the variant count.</summary>
        Wrap,
    }

    /// <summary>A built-in variant: a VarInt index, named in the data form.</summary>
    private sealed class NamedVariantCodec(DataComponentType type, VariantFallback fallback, params string[] names) : ItemComponentCodec(type)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int id = reader.ReadVarInt();
            if (id < 0 || id >= names.Length)
                id = fallback switch
                {
                    VariantFallback.Clamp => Math.Clamp(id, 0, names.Length - 1),
                    VariantFallback.Wrap => ((id % names.Length) + names.Length) % names.Length,
                    _ => 0,
                };

            return new NamedVariantComponent(names[id]);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteVarInt(IndexOfVariant(Type, names, ((NamedVariantComponent)value).Name));

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) => ops.String(((NamedVariantComponent)value).Name);
    }

    private static int IndexOfVariant(DataComponentType type, string[] names, string name)
    {
        int index = Array.IndexOf(names, name);
        return index >= 0 ? index : throw new ProtocolViolationException($"Component '{type.Id}' has no variant named '{name}'.");
    }

    /// <summary><c>minecraft:rabbit/variant</c>: ids 0 through 5, and 99 for the killer rabbit. Any other id is the brown rabbit.</summary>
    private sealed class RabbitVariantCodecImpl() : ItemComponentCodec(DataComponents.RabbitVariant)
    {
        private const int EvilId = 99;

        private static readonly string[] Names = ["brown", "white", "black", "white_splotched", "gold", "salt", "evil"];

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int id = reader.ReadVarInt();
            return new NamedVariantComponent(id == EvilId ? Names[^1] : id >= 0 && id < Names.Length - 1 ? Names[id] : Names[0]);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            int index = IndexOfVariant(Type, Names, ((NamedVariantComponent)value).Name);
            writer.WriteVarInt(index == Names.Length - 1 ? EvilId : index);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) => ops.String(((NamedVariantComponent)value).Name);
    }

    /// <summary><c>minecraft:tropical_fish/pattern</c>: a VarInt that packs the body size in the low byte and the pattern index above it. An unknown value is the first pattern.</summary>
    private sealed class TropicalFishPatternCodecImpl() : ItemComponentCodec(DataComponents.TropicalFishPattern)
    {
        private const int PatternsPerSize = 6;

        private static readonly string[] Names =
        [
            "kob", "sunstreak", "snooper", "dasher", "brinely", "spotty",
            "flopper", "stripey", "glitter", "blockfish", "betty", "clayfish",
        ];

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int packed = reader.ReadVarInt();
            int size = packed & 0xFF;
            int pattern = packed >> 8;
            return new NamedVariantComponent(size is 0 or 1 && pattern is >= 0 and < PatternsPerSize ? Names[(size * PatternsPerSize) + pattern] : Names[0]);
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            int index = IndexOfVariant(Type, Names, ((NamedVariantComponent)value).Name);
            writer.WriteVarInt((index / PatternsPerSize) | ((index % PatternsPerSize) << 8));
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) => ops.String(((NamedVariantComponent)value).Name);
    }

    private sealed class UseEffectsCodecImpl() : ItemComponentCodec(DataComponents.UseEffects)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new UseEffectsComponent(reader.ReadBool(), reader.ReadBool(), reader.ReadFloat());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var effects = (UseEffectsComponent)value;
            writer.WriteBool(effects.CanSprint);
            writer.WriteBool(effects.InteractVibrations);
            writer.WriteFloat(effects.SpeedMultiplier);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var effects = (UseEffectsComponent)value;
            return new HashFields(ops)
                .Bool("can_sprint", effects.CanSprint, false)
                .Bool("interact_vibrations", effects.InteractVibrations, true)
                .Float("speed_multiplier", effects.SpeedMultiplier, 0.2f)
                .Build();
        }
    }

    private sealed class WeaponCodecImpl() : ItemComponentCodec(DataComponents.Weapon)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new WeaponComponent(reader.ReadVarInt(), reader.ReadFloat());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var weapon = (WeaponComponent)value;
            writer.WriteVarInt(weapon.ItemDamagePerAttack);
            writer.WriteFloat(weapon.DisableBlockingForSeconds);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var weapon = (WeaponComponent)value;
            return new HashFields(ops)
                .Int("item_damage_per_attack", weapon.ItemDamagePerAttack, 1)
                .Float("disable_blocking_for_seconds", weapon.DisableBlockingForSeconds, 0.0f)
                .Build();
        }
    }

    private sealed class AttackRangeCodecImpl() : ItemComponentCodec(DataComponents.AttackRange)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new AttackRangeComponent(
            reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var range = (AttackRangeComponent)value;
            writer.WriteFloat(range.MinReach);
            writer.WriteFloat(range.MaxReach);
            writer.WriteFloat(range.MinCreativeReach);
            writer.WriteFloat(range.MaxCreativeReach);
            writer.WriteFloat(range.HitboxMargin);
            writer.WriteFloat(range.MobFactor);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var range = (AttackRangeComponent)value;
            return new HashFields(ops)
                .Float("min_reach", range.MinReach, 0.0f)
                .Float("max_reach", range.MaxReach, 3.0f)
                .Float("min_creative_reach", range.MinCreativeReach, 0.0f)
                .Float("max_creative_reach", range.MaxCreativeReach, 5.0f)
                .Float("hitbox_margin", range.HitboxMargin, 0.3f)
                .Float("mob_factor", range.MobFactor, 1.0f)
                .Build();
        }
    }

    private sealed class BlocksAttacksCodecImpl(bool bypassedByTag) : ItemComponentCodec(DataComponents.BlocksAttacks)
    {
        private static readonly BlockDamageReduction DefaultReduction = new(90.0f, null, 0.0f, 1.0f);

        private static readonly BlockItemDamage DefaultItemDamage = new(1.0f, 0.0f, 1.0f);

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            float delay = reader.ReadFloat();
            float cooldownScale = reader.ReadFloat();
            BlockDamageReduction[] reductions = reader.ReadList(static (ref PacketReader r) => new BlockDamageReduction(
                r.ReadFloat(), r.ReadOptional(ReadHolderSetRef), r.ReadFloat(), r.ReadFloat()));
            var itemDamage = new BlockItemDamage(reader.ReadFloat(), reader.ReadFloat(), reader.ReadFloat());
            return new BlocksAttacksComponent(
                delay, cooldownScale, reductions, itemDamage,
                bypassedByTag ? reader.ReadOptional(ReadTagRef) : reader.ReadOptional(ReadHolderSetRef), reader.ReadOptional(ReadSoundEvent), reader.ReadOptional(ReadSoundEvent));
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var blocks = (BlocksAttacksComponent)value;
            writer.WriteFloat(blocks.BlockDelaySeconds);
            writer.WriteFloat(blocks.DisableCooldownScale);
            writer.WriteList(blocks.DamageReductions, static (ref PacketWriter w, BlockDamageReduction reduction) =>
            {
                w.WriteFloat(reduction.HorizontalBlockingAngle);
                w.WriteOptional(reduction.Types, WriteHolderSetRef);
                w.WriteFloat(reduction.Base);
                w.WriteFloat(reduction.Factor);
            });
            writer.WriteFloat(blocks.ItemDamage.Threshold);
            writer.WriteFloat(blocks.ItemDamage.Base);
            writer.WriteFloat(blocks.ItemDamage.Factor);
            if (bypassedByTag)
                writer.WriteOptional(blocks.BypassedBy, WriteTagRef);
            else
                writer.WriteOptional(blocks.BypassedBy, WriteHolderSetRef);

            writer.WriteOptional(blocks.BlockSound, WriteSoundEvent);
            writer.WriteOptional(blocks.DisabledSound, WriteSoundEvent);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var blocks = (BlocksAttacksComponent)value;
            HashFields fields = new HashFields(ops)
                .Float("block_delay_seconds", blocks.BlockDelaySeconds, 0.0f)
                .Float("disable_cooldown_scale", blocks.DisableCooldownScale, 1.0f);
            if (blocks.DamageReductions.Count != 1 || blocks.DamageReductions[0] != DefaultReduction)
                fields.Add("damage_reductions", ops.List(HashEach(ops, blocks.DamageReductions, (o, reduction) => HashReduction(o, reduction, context))));

            if (blocks.ItemDamage != DefaultItemDamage)
                fields.Add("item_damage", new HashFields(ops)
                    .Float("threshold", blocks.ItemDamage.Threshold)
                    .Float("base", blocks.ItemDamage.Base)
                    .Float("factor", blocks.ItemDamage.Factor)
                    .Build());

            if (blocks.BypassedBy is { } bypassedBy)
                fields.Add("bypassed_by", HashHolderSet(ops, context, RegistryNames.DamageType, bypassedBy));

            if (blocks.BlockSound is { } blockSound)
                fields.Add("block_sound", HashSound(ops, context, blockSound));

            if (blocks.DisabledSound is { } disabledSound)
                fields.Add("disabled_sound", HashSound(ops, context, disabledSound));

            return fields.Build();
        }

        private static int HashReduction(HashOps ops, BlockDamageReduction reduction, PacketCodecContext context)
        {
            HashFields fields = new HashFields(ops).Float("horizontal_blocking_angle", reduction.HorizontalBlockingAngle, 90.0f);
            if (reduction.Types is { } types)
                fields.Add("type", HashHolderSet(ops, context, RegistryNames.DamageType, types));

            return fields.Float("base", reduction.Base).Float("factor", reduction.Factor).Build();
        }
    }

    private sealed class KineticWeaponCodecImpl() : ItemComponentCodec(DataComponents.KineticWeapon)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new KineticWeaponComponent(
            reader.ReadVarInt(), reader.ReadVarInt(),
            reader.ReadOptional(ReadCondition), reader.ReadOptional(ReadCondition), reader.ReadOptional(ReadCondition),
            reader.ReadFloat(), reader.ReadFloat(),
            reader.ReadOptional(ReadSoundEvent), reader.ReadOptional(ReadSoundEvent));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var weapon = (KineticWeaponComponent)value;
            writer.WriteVarInt(weapon.ContactCooldownTicks);
            writer.WriteVarInt(weapon.DelayTicks);
            writer.WriteOptional(weapon.DismountConditions, WriteCondition);
            writer.WriteOptional(weapon.KnockbackConditions, WriteCondition);
            writer.WriteOptional(weapon.DamageConditions, WriteCondition);
            writer.WriteFloat(weapon.ForwardMovement);
            writer.WriteFloat(weapon.DamageMultiplier);
            writer.WriteOptional(weapon.Sound, WriteSoundEvent);
            writer.WriteOptional(weapon.HitSound, WriteSoundEvent);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var weapon = (KineticWeaponComponent)value;
            HashFields fields = new HashFields(ops)
                .Int("contact_cooldown_ticks", weapon.ContactCooldownTicks, 10)
                .Int("delay_ticks", weapon.DelayTicks, 0);
            AddCondition(fields, ops, "dismount_conditions", weapon.DismountConditions);
            AddCondition(fields, ops, "knockback_conditions", weapon.KnockbackConditions);
            AddCondition(fields, ops, "damage_conditions", weapon.DamageConditions);
            fields.Float("forward_movement", weapon.ForwardMovement, 0.0f).Float("damage_multiplier", weapon.DamageMultiplier, 1.0f);
            if (weapon.Sound is { } sound)
                fields.Add("sound", HashSound(ops, context, sound));

            if (weapon.HitSound is { } hitSound)
                fields.Add("hit_sound", HashSound(ops, context, hitSound));

            return fields.Build();
        }

        private static void AddCondition(HashFields fields, in HashOps ops, string name, KineticWeaponCondition? condition)
        {
            if (condition is not null)
                fields.Add(name, new HashFields(ops)
                    .Int("max_duration_ticks", condition.MaxDurationTicks)
                    .Float("min_speed", condition.MinSpeed, 0.0f)
                    .Float("min_relative_speed", condition.MinRelativeSpeed, 0.0f)
                    .Build());
        }

        private static KineticWeaponCondition ReadCondition(ref PacketReader reader) =>
            new(reader.ReadVarInt(), reader.ReadFloat(), reader.ReadFloat());

        private static void WriteCondition(ref PacketWriter writer, KineticWeaponCondition condition)
        {
            writer.WriteVarInt(condition.MaxDurationTicks);
            writer.WriteFloat(condition.MinSpeed);
            writer.WriteFloat(condition.MinRelativeSpeed);
        }
    }

    /// <summary><c>minecraft:attack_animation</c> and <c>minecraft:interact_animation</c>: an animation id, where an unknown id is the first one, then the length in ticks.</summary>
    private sealed class SwingAnimationCodecImpl(DataComponentType type) : ItemComponentCodec(type)
    {
        private static readonly string[] Names = ["none", "whack", "stab"];

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int id = reader.ReadVarInt();
            return new SwingAnimationComponent(id >= 0 && id < Names.Length ? Names[id] : Names[0], reader.ReadVarInt());
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var animation = (SwingAnimationComponent)value;
            writer.WriteVarInt(IndexOfVariant(Type, Names, animation.Type));
            writer.WriteVarInt(animation.DurationTicks);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var animation = (SwingAnimationComponent)value;
            return new HashFields(ops)
                .String("type", animation.Type == "whack" ? null : animation.Type)
                .Int("duration", animation.DurationTicks, 6)
                .Build();
        }
    }

    private sealed class VillagerFoodCodecImpl() : ItemComponentCodec(DataComponents.VillagerFood)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new VillagerFoodComponent(reader.ReadVarInt());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            writer.WriteVarInt(((VillagerFoodComponent)value).Nutrition);

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) =>
            new HashFields(ops).Int("nutrition", ((VillagerFoodComponent)value).Nutrition).Build();
    }

    private sealed class ProvidesTrimMaterialCodecImpl(bool eitherWrapped, bool paletteForm) : ItemComponentCodec(DataComponents.ProvidesTrimMaterial)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            if (eitherWrapped && !reader.ReadBool())
                return new ProvidesTrimMaterialComponent(null) { Key = Identifier.Parse(reader.ReadString()) };

            int marker = ReadHolderMarker(ref reader);
            return marker != 0
                ? new ProvidesTrimMaterialComponent(marker - 1)
                : new ProvidesTrimMaterialComponent(null, ReadTrimMaterial(ref reader, paletteForm));
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var provides = (ProvidesTrimMaterialComponent)value;
            if (!eitherWrapped && provides.Key is not null)
                throw new ProtocolViolationException("provides_trim_material has no branch for a bare name on this protocol.");

            if (eitherWrapped)
                writer.WriteBool(provides.Key is null);

            if (provides.Key is { } key)
            {
                writer.WriteString(key.ToString());
                return;
            }

            if (provides.HolderId is { } id)
            {
                writer.WriteVarInt(id + 1);
                return;
            }

            writer.WriteVarInt(0);
            WriteTrimMaterial(
                ref writer,
                provides.Direct ?? throw new ProtocolViolationException("A provides_trim_material component carries neither a holder id nor an inline material."),
                paletteForm);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var provides = (ProvidesTrimMaterialComponent)value;
            if (provides.Key is { } key)
                return ops.String(key.ToString());

            return provides.HolderId is { } id
                ? HashHolder(ops, context, RegistryNames.TrimMaterial, id)
                : HashTrimMaterial(ops, provides.Direct ?? throw new ComponentHashUnavailableException("The trim material is missing."), paletteForm);
        }
    }

    private sealed class BreakSoundCodecImpl() : ItemComponentCodec(DataComponents.BreakSound)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new BreakSoundComponent(ReadSoundEvent(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            WriteSoundEvent(ref writer, ((BreakSoundComponent)value).Sound);

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) =>
            HashSound(ops, context, ((BreakSoundComponent)value).Sound);
    }

    // A resolvable number is a bool, then the constant as four bytes when it is true or the number provider's identifier when it is false.

    private static ResolvableIntValue ReadResolvableInt(ref PacketReader reader) =>
        reader.ReadBool() ? new ResolvableIntValue(reader.ReadInt()) : new ResolvableIntValue(null, Identifier.Parse(reader.ReadString()));

    private static ResolvableFloatValue ReadResolvableFloat(ref PacketReader reader) =>
        reader.ReadBool() ? new ResolvableFloatValue(reader.ReadFloat()) : new ResolvableFloatValue(null, Identifier.Parse(reader.ReadString()));

    private static void WriteResolvable(ref PacketWriter writer, ResolvableIntValue value)
    {
        writer.WriteBool(value.Constant is not null);
        if (value.Constant is { } constant)
            writer.WriteInt(constant);
        else
            writer.WriteString(RequireProvider(value.Provider));
    }

    private static void WriteResolvable(ref PacketWriter writer, ResolvableFloatValue value)
    {
        writer.WriteBool(value.Constant is not null);
        if (value.Constant is { } constant)
            writer.WriteFloat(constant);
        else
            writer.WriteString(RequireProvider(value.Provider));
    }

    private static int HashResolvable(in HashOps ops, ResolvableIntValue value) =>
        value.Constant is { } constant ? ops.Int(constant) : ops.String(RequireProvider(value.Provider));

    private static int HashResolvable(in HashOps ops, ResolvableFloatValue value) =>
        value.Constant is { } constant ? ops.Float(constant) : ops.String(RequireProvider(value.Provider));

    private static string RequireProvider(Identifier? provider) =>
        provider?.ToString() ?? throw new ProtocolViolationException("A resolvable number carries neither a constant nor a number provider.");

    private sealed class CompostableCodecImpl() : ItemComponentCodec(DataComponents.Compostable)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new CompostableComponent(ReadResolvableInt(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context) =>
            WriteResolvable(ref writer, ((CompostableComponent)value).Layers);

        public override int Hash(in HashOps ops, object value, PacketCodecContext context) =>
            new HashFields(ops).Add("layers", HashResolvable(ops, ((CompostableComponent)value).Layers)).Build();
    }

    private sealed class CookingFuelCodecImpl() : ItemComponentCodec(DataComponents.CookingFuel)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new CookingFuelComponent(ReadResolvableInt(ref reader), ReadResolvableFloat(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var fuel = (CookingFuelComponent)value;
            WriteResolvable(ref writer, fuel.BurnTime);
            WriteResolvable(ref writer, fuel.SpeedMultiplier);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var fuel = (CookingFuelComponent)value;
            return new HashFields(ops)
                .Add("burn_time", HashResolvable(ops, fuel.BurnTime))
                .Add("speed_multiplier", HashResolvable(ops, fuel.SpeedMultiplier))
                .Build();
        }
    }

    private sealed class BrewingFuelCodecImpl() : ItemComponentCodec(DataComponents.BrewingFuel)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new BrewingFuelComponent(ReadResolvableInt(ref reader), ReadResolvableFloat(ref reader));

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var fuel = (BrewingFuelComponent)value;
            WriteResolvable(ref writer, fuel.Uses);
            WriteResolvable(ref writer, fuel.SpeedMultiplier);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var fuel = (BrewingFuelComponent)value;
            return new HashFields(ops)
                .Add("uses", HashResolvable(ops, fuel.Uses))
                .Add("speed_multiplier", HashResolvable(ops, fuel.SpeedMultiplier))
                .Build();
        }
    }

    private sealed class MobVisibilityCodecImpl() : ItemComponentCodec(DataComponents.MobVisibility)
    {
        public override object Decode(ref PacketReader reader, PacketCodecContext context) =>
            new MobVisibilityComponent(ReadHolderSetRef(ref reader), reader.ReadFloat());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var visibility = (MobVisibilityComponent)value;
            WriteHolderSetRef(ref writer, visibility.TargetingEntityTypes);
            writer.WriteFloat(visibility.Visibility);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var visibility = (MobVisibilityComponent)value;
            return new HashFields(ops)
                .Add("targeting_entity_types", HashHolderSet(ops, context, RegistryNames.EntityType, visibility.TargetingEntityTypes))
                .Float("visibility", visibility.Visibility)
                .Build();
        }
    }

    /// <summary>A sign side: four texts without a count, four optional filtered texts, the dye color and the glow flag.</summary>
    private sealed class SignTextCodecImpl(DataComponentType type) : ItemComponentCodec(type)
    {
        private const int LineCount = 4;

        public override object Decode(ref PacketReader reader, PacketCodecContext context) => new SignTextComponent(
            ReadLines(ref reader), reader.ReadOptional(ReadLines), DyeColorNames.Name(reader.ReadVarInt()), reader.ReadBool());

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var text = (SignTextComponent)value;
            WriteLines(ref writer, text.Messages);
            writer.WriteOptional(text.FilteredMessages, WriteLines);
            writer.WriteVarInt(DyeColorNames.Id(text.Color));
            writer.WriteBool(text.HasGlowingText);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var text = (SignTextComponent)value;
            HashFields fields = new HashFields(ops).Add("messages", HashLines(ops, text.Messages));
            if (text.FilteredMessages is { } filtered)
                fields.Add("filtered_messages", HashLines(ops, filtered));

            return fields.String("color", text.Color).Bool("has_glowing_text", text.HasGlowingText).Build();
        }

        private static Component[] ReadLines(ref PacketReader reader)
        {
            var lines = new Component[LineCount];
            for (int i = 0; i < lines.Length; i++)
                lines[i] = ItemTextCodec.Read(ref reader, ComponentWireEra.Modern);

            return lines;
        }

        private static void WriteLines(ref PacketWriter writer, IReadOnlyList<Component> lines)
        {
            if (lines.Count != LineCount)
                throw new ProtocolViolationException($"A sign text has exactly {LineCount} lines, not {lines.Count}.");

            foreach (Component line in lines)
                ItemTextCodec.Write(ref writer, line, ComponentWireEra.Modern);
        }

        private static int HashLines(in HashOps ops, IReadOnlyList<Component> lines) =>
            ops.List(HashEach(ops, lines, static (o, line) => ItemTextCodec.Hash(o, line, ComponentWireEra.Modern)));
    }
}
