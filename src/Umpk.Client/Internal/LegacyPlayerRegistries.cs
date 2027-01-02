using Umpk.Game.Registries;

namespace Umpk.Client.Internal;

/// <summary>The attributes of 1.8 through 1.15.2 (protocols 47 to 578), which the wire names by string and which have no registry. Names, defaults and limits come from <c>SharedMonsterAttributes</c>.</summary>
internal static class LegacyAttributes
{
    /// <summary>Every attribute of the band under the name that 1.16 gave it. The network ids only order the entries; no packet carries them.</summary>
    private static readonly Registry<AttributeDefinition> s_all = new RegistryBuilder<AttributeDefinition>(RegistryIds.Attribute)
        .Add(0, Identifier.Minecraft("generic.max_health"), new AttributeDefinition(20.0, 0.0, 1024.0))
        .Add(1, Identifier.Minecraft("generic.knockback_resistance"), new AttributeDefinition(0.0, 0.0, 1.0))
        .Add(2, Identifier.Minecraft("generic.movement_speed"), new AttributeDefinition(0.7F, 0.0, 1024.0))
        .Add(3, Identifier.Minecraft("generic.attack_damage"), new AttributeDefinition(2.0, 0.0, 2048.0))
        .Add(4, Identifier.Minecraft("generic.follow_range"), new AttributeDefinition(32.0, 0.0, 2048.0))
        .Add(5, Identifier.Minecraft("generic.flying_speed"), new AttributeDefinition(0.4F, 0.0, 1024.0))
        .Add(6, Identifier.Minecraft("generic.attack_knockback"), new AttributeDefinition(0.0, 0.0, 5.0))
        .Add(7, Identifier.Minecraft("generic.attack_speed"), new AttributeDefinition(4.0, 0.0, 1024.0))
        .Add(8, Identifier.Minecraft("generic.armor"), new AttributeDefinition(0.0, 0.0, 30.0))
        .Add(9, Identifier.Minecraft("generic.armor_toughness"), new AttributeDefinition(0.0, 0.0, 20.0))
        .Add(10, Identifier.Minecraft("generic.luck"), new AttributeDefinition(0.0, -1024.0, 1024.0))
        .Add(11, Identifier.Minecraft("horse.jump_strength"), new AttributeDefinition(0.7, 0.0, 2.0))
        .Add(12, Identifier.Minecraft("zombie.spawn_reinforcements"), new AttributeDefinition(0.0, 0.0, 1.0))
        .Build();

    private static readonly Dictionary<string, int> s_wireNames = new(StringComparer.Ordinal)
    {
        ["generic.maxHealth"] = 0,
        ["generic.knockbackResistance"] = 1,
        ["generic.movementSpeed"] = 2,
        ["generic.attackDamage"] = 3,
        ["generic.followRange"] = 4,
        ["generic.flyingSpeed"] = 5,
        ["generic.attackKnockback"] = 6,
        ["generic.attackSpeed"] = 7,
        ["generic.armor"] = 8,
        ["generic.armorToughness"] = 9,
        ["generic.luck"] = 10,
        ["horse.jumpStrength"] = 11,
        ["zombie.spawnReinforcements"] = 12,
    };

    /// <summary>The attributes that a player has on every release of the band. The others arrive in 1.9 or never belong to a player, and a packet that names one still adds it.</summary>
    public static Registry<AttributeDefinition> EveryPlayer { get; } = new RegistryBuilder<AttributeDefinition>(RegistryIds.Attribute)
        .Add(0, s_all[0].Id, s_all[0].Value)
        .Add(1, s_all[1].Id, s_all[1].Value)
        .Add(2, s_all[2].Id, s_all[2].Value)
        .Add(3, s_all[3].Id, s_all[3].Value)
        .Build();

    /// <summary>Resolves an attribute by its wire name.</summary>
    public static bool TryGet(string wireName, out RegistryEntry<AttributeDefinition> attribute)
    {
        attribute = default;
        return s_wireNames.TryGetValue(wireName, out int id) && s_all.TryGet(id, out attribute);
    }
}

/// <summary>The effect numbers of 1.9 through 1.13.2 (protocols 107 to 404), where vanilla fixed them in its source and the dataset has no table.</summary>
internal static class LegacyMobEffects
{
    /// <summary>The number of an effect that changes how the player moves or breathes, or null for any other name.</summary>
    public static int? NetworkId(Identifier effect) => effect.Path switch
    {
        "jump_boost" => 8,
        "water_breathing" => 13,
        "blindness" => 15,
        "levitation" => 25,
        "slow_falling" => 28,
        "conduit_power" => 29,
        "dolphins_grace" => 30,
        _ => null,
    };
}
