using Umpk.Text;

namespace Umpk.Game.Items.Components;

// Payload records of the weapon, entity-variant and 26.3 component families. Registry holders keep their network id, because the id is the wire value and the registry that names it belongs to the session.

/// <summary>A component whose whole payload is one reference into a registry: <c>minecraft:damage_type</c>, <c>minecraft:block_transformer</c>, <c>minecraft:provides_pottery_pattern</c> and the data-driven entity variants and sound variants.</summary>
/// <param name="NetworkId">The entry's network id in the registry that the component key implies.</param>
public sealed record RegistryHolderComponent(int NetworkId)
{
    /// <summary>The entry's name, for the unresolved branch that <c>damage_type</c>, <c>chicken/variant</c> and <c>zombie_nautilus/variant</c> have through 1.21.11. When it is set, <see cref="NetworkId"/> is not used.</summary>
    public Identifier? Key { get; init; }
}

/// <summary>A built-in entity variant, such as <c>minecraft:fox/variant</c>, <c>minecraft:salmon/size</c> or <c>minecraft:tropical_fish/pattern</c>.</summary>
/// <param name="Name">The vanilla variant name.</param>
public sealed record NamedVariantComponent(string Name);

/// <summary>What the player can do while using an item (<c>minecraft:use_effects</c>).</summary>
/// <param name="CanSprint">Whether the player can sprint while using the item.</param>
/// <param name="InteractVibrations">Whether starting and stopping the use emits vibrations.</param>
/// <param name="SpeedMultiplier">The movement input multiplier while using the item.</param>
public sealed record UseEffectsComponent(bool CanSprint = false, bool InteractVibrations = true, float SpeedMultiplier = 0.2f);

/// <summary>How an item behaves as a weapon (<c>minecraft:weapon</c>).</summary>
/// <param name="ItemDamagePerAttack">The durability lost per attack.</param>
/// <param name="DisableBlockingForSeconds">How long a hit disables the target's blocking item, in seconds.</param>
public sealed record WeaponComponent(int ItemDamagePerAttack = 1, float DisableBlockingForSeconds = 0.0f);

/// <summary>The attack reach an item grants (<c>minecraft:attack_range</c>).</summary>
/// <param name="MinReach">The minimum reach in blocks.</param>
/// <param name="MaxReach">The maximum reach in blocks.</param>
/// <param name="MinCreativeReach">The minimum reach in creative mode.</param>
/// <param name="MaxCreativeReach">The maximum reach in creative mode.</param>
/// <param name="HitboxMargin">The margin added to the target's hitbox.</param>
/// <param name="MobFactor">The reach multiplier when a mob uses the item.</param>
public sealed record AttackRangeComponent(
    float MinReach = 0.0f,
    float MaxReach = 3.0f,
    float MinCreativeReach = 0.0f,
    float MaxCreativeReach = 5.0f,
    float HitboxMargin = 0.3f,
    float MobFactor = 1.0f);

/// <summary>How an item blocks attacks while it is used (<c>minecraft:blocks_attacks</c>).</summary>
/// <param name="BlockDelaySeconds">The use time before blocking starts, in seconds.</param>
/// <param name="DisableCooldownScale">The multiplier on the cooldown that an attack puts on the item.</param>
/// <param name="DamageReductions">The damage reductions, in wire order.</param>
/// <param name="ItemDamage">The durability cost of a blocked attack.</param>
/// <param name="BypassedBy">The damage types that ignore the block, when present.</param>
/// <param name="BlockSound">The sound of a blocked attack, when present.</param>
/// <param name="DisabledSound">The sound played when the item is disabled, when present.</param>
public sealed record BlocksAttacksComponent(
    float BlockDelaySeconds,
    float DisableCooldownScale,
    IReadOnlyList<BlockDamageReduction> DamageReductions,
    BlockItemDamage ItemDamage,
    HolderSetRef? BypassedBy = null,
    SoundEventRef? BlockSound = null,
    SoundEventRef? DisabledSound = null);

/// <summary>One damage reduction of <see cref="BlocksAttacksComponent"/>. The blocked amount is <paramref name="Base"/> plus <paramref name="Factor"/> times the dealt damage.</summary>
/// <param name="HorizontalBlockingAngle">The widest horizontal angle that is still blocked, in degrees.</param>
/// <param name="Types">The damage types that the entry applies to; null applies to all.</param>
/// <param name="Base">The constant part of the blocked damage.</param>
/// <param name="Factor">The part of the dealt damage that is blocked.</param>
public sealed record BlockDamageReduction(float HorizontalBlockingAngle, HolderSetRef? Types, float Base, float Factor);

/// <summary>The durability cost of an attack blocked through <see cref="BlocksAttacksComponent"/>.</summary>
/// <param name="Threshold">The dealt damage below which the item takes no durability damage.</param>
/// <param name="Base">The constant durability damage.</param>
/// <param name="Factor">The durability damage per point of dealt damage.</param>
public sealed record BlockItemDamage(float Threshold = 1.0f, float Base = 0.0f, float Factor = 1.0f);

/// <summary>How an item deals damage from its wielder's motion (<c>minecraft:kinetic_weapon</c>).</summary>
/// <param name="ContactCooldownTicks">The ticks before the same target can be hit again.</param>
/// <param name="DelayTicks">The use ticks before the weapon becomes active.</param>
/// <param name="DismountConditions">When a hit dismounts the target; null for never.</param>
/// <param name="KnockbackConditions">When a hit knocks the target back; null for never.</param>
/// <param name="DamageConditions">When a hit damages the target; null for never.</param>
/// <param name="ForwardMovement">How far the item moves forward in its use animation.</param>
/// <param name="DamageMultiplier">The multiplier on the relative speed that gives the damage.</param>
/// <param name="Sound">The use sound, when present.</param>
/// <param name="HitSound">The hit sound, when present.</param>
public sealed record KineticWeaponComponent(
    int ContactCooldownTicks = 10,
    int DelayTicks = 0,
    KineticWeaponCondition? DismountConditions = null,
    KineticWeaponCondition? KnockbackConditions = null,
    KineticWeaponCondition? DamageConditions = null,
    float ForwardMovement = 0.0f,
    float DamageMultiplier = 1.0f,
    SoundEventRef? Sound = null,
    SoundEventRef? HitSound = null);

/// <summary>The limits within which one effect of a <see cref="KineticWeaponComponent"/> applies.</summary>
/// <param name="MaxDurationTicks">The last use tick at which the effect applies.</param>
/// <param name="MinSpeed">The minimum speed of the wielder.</param>
/// <param name="MinRelativeSpeed">The minimum speed relative to the target.</param>
public sealed record KineticWeaponCondition(int MaxDurationTicks, float MinSpeed = 0.0f, float MinRelativeSpeed = 0.0f);

/// <summary>The arm animation of an attack or an interaction (<c>minecraft:attack_animation</c> and <c>minecraft:interact_animation</c>, or <c>minecraft:swing_animation</c> through 26.2).</summary>
/// <param name="Type">The animation name: none, whack or stab.</param>
/// <param name="DurationTicks">The animation length in ticks.</param>
public sealed record SwingAnimationComponent(string Type = "whack", int DurationTicks = 6);

/// <summary>How much an item feeds a villager (<c>minecraft:villager_food</c>).</summary>
/// <param name="Nutrition">The food points.</param>
public sealed record VillagerFoodComponent(int Nutrition);

/// <summary>An integer that is either constant or computed by a server-side number provider.</summary>
/// <param name="Constant">The constant value, for the constant branch.</param>
/// <param name="Provider">The number provider's registry key, for the reference branch.</param>
public sealed record ResolvableIntValue(int? Constant, Identifier? Provider = null);

/// <summary>A float that is either constant or computed by a server-side number provider.</summary>
/// <param name="Constant">The constant value, for the constant branch.</param>
/// <param name="Provider">The number provider's registry key, for the reference branch.</param>
public sealed record ResolvableFloatValue(float? Constant, Identifier? Provider = null);

/// <summary>What an item adds to a composter (<c>minecraft:compostable</c>).</summary>
/// <param name="Layers">The added layers.</param>
public sealed record CompostableComponent(ResolvableIntValue Layers);

/// <summary>An item that fuels furnaces (<c>minecraft:cooking_fuel</c>).</summary>
/// <param name="BurnTime">The burn time in ticks.</param>
/// <param name="SpeedMultiplier">The cooking speed multiplier.</param>
public sealed record CookingFuelComponent(ResolvableIntValue BurnTime, ResolvableFloatValue SpeedMultiplier);

/// <summary>An item that fuels brewing stands (<c>minecraft:brewing_fuel</c>).</summary>
/// <param name="Uses">The brewing operations one item pays for.</param>
/// <param name="SpeedMultiplier">The brewing speed multiplier.</param>
public sealed record BrewingFuelComponent(ResolvableIntValue Uses, ResolvableFloatValue SpeedMultiplier);

/// <summary>How visible a worn item makes its wearer to mobs (<c>minecraft:mob_visibility</c>).</summary>
/// <param name="TargetingEntityTypes">The mobs that the change applies to.</param>
/// <param name="Visibility">The visibility multiplier.</param>
public sealed record MobVisibilityComponent(HolderSetRef TargetingEntityTypes, float Visibility);

/// <summary>The sound an item makes when it breaks (<c>minecraft:break_sound</c>).</summary>
/// <param name="Sound">The sound.</param>
public sealed record BreakSoundComponent(SoundEventRef Sound);

/// <summary>The trim material an item provides in a smithing table (<c>minecraft:provides_trim_material</c>). Exactly one of the two parameters and <see cref="Key"/> is set.</summary>
/// <param name="HolderId">The trim-material network id, for the reference branch.</param>
/// <param name="Direct">The inline trim material, for the direct branch.</param>
public sealed record ProvidesTrimMaterialComponent(int? HolderId, TrimMaterialDetails? Direct = null)
{
    /// <summary>The material's name, for the unresolved branch that exists through 1.21.11.</summary>
    public Identifier? Key { get; init; }
}

/// <summary>The banner patterns an item unlocks in a loom (<c>minecraft:provides_banner_patterns</c>).</summary>
/// <param name="Patterns">The pattern set.</param>
public sealed record ProvidesBannerPatternsComponent(HolderSetRef Patterns);

/// <summary>One side of a sign item's text (<c>minecraft:sign_text_front</c> and <c>minecraft:sign_text_back</c>).</summary>
/// <param name="Messages">The four lines.</param>
/// <param name="FilteredMessages">The four filtered lines; null when they do not differ.</param>
/// <param name="Color">The dye-color name.</param>
/// <param name="HasGlowingText">Whether the text glows.</param>
public sealed record SignTextComponent(
    IReadOnlyList<Component> Messages,
    IReadOnlyList<Component>? FilteredMessages = null,
    string Color = "black",
    bool HasGlowingText = false);

/// <summary>An inline trim material. Through 26.2 it names an asset suffix with per-equipment overrides; from 26.3 it names a palette instead.</summary>
/// <param name="AssetName">The asset suffix, through 26.2.</param>
/// <param name="Overrides">The per-equipment asset suffixes, through 26.2.</param>
/// <param name="PaletteId">The palette identifier, from 26.3.</param>
/// <param name="Description">The material description.</param>
public sealed record TrimMaterialDetails(
    string? AssetName,
    IReadOnlyList<TrimAssetOverride> Overrides,
    Identifier? PaletteId,
    Component Description);

/// <summary>One per-equipment asset override of an inline trim material.</summary>
/// <param name="EquipmentAsset">The equipment asset that the override applies to.</param>
/// <param name="AssetName">The asset suffix used for it.</param>
public sealed record TrimAssetOverride(Identifier EquipmentAsset, string AssetName);

/// <summary>An inline trim pattern.</summary>
/// <param name="AssetId">The pattern asset.</param>
/// <param name="Description">The pattern description.</param>
/// <param name="Decal">Whether the pattern is drawn as a decal.</param>
public sealed record TrimPatternDetails(Identifier AssetId, Component Description, bool Decal);

/// <summary>How the tooltip shows one attribute modifier.</summary>
/// <param name="Kind">The display kind.</param>
/// <param name="Text">The replacement text, for <see cref="AttributeModifierDisplayKind.Override"/>.</param>
public sealed record AttributeModifierDisplay(AttributeModifierDisplayKind Kind, Component? Text = null);

/// <summary>The kinds of <see cref="AttributeModifierDisplay"/>. The numeric values are the vanilla wire ids.</summary>
public enum AttributeModifierDisplayKind
{
    /// <summary>The computed line.</summary>
    Default = 0,

    /// <summary>No line.</summary>
    Hidden = 1,

    /// <summary>A replacement text.</summary>
    Override = 2,
}
