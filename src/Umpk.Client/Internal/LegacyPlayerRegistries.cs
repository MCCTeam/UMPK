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

/// <summary>The numbers of the status effects on the wire, by name and back. They come from the session's registry. The dataset has none for 1.9 through 1.13.2 (protocols 107 to 404), where vanilla fixed the numbers in its source.</summary>
internal static class MobEffectNumbers
{
    /// <summary>The effects of 1.13.2 from number 1 on. The older versions end earlier and agree on the rest.</summary>
    private static readonly string[] s_fixed =
    [
        "speed", "slowness", "haste", "mining_fatigue", "strength", "instant_health", "instant_damage", "jump_boost", "nausea", "regeneration",
        "resistance", "fire_resistance", "water_breathing", "invisibility", "blindness", "night_vision", "hunger", "weakness", "poison", "wither",
        "health_boost", "absorption", "saturation", "glowing", "levitation", "luck", "unluck", "slow_falling", "conduit_power", "dolphins_grace",
    ];

    private static readonly Registry<MobEffectDefinition> s_fixedRegistry = BuildFixed();

    private static Registry<MobEffectDefinition> BuildFixed()
    {
        var effects = new RegistryBuilder<MobEffectDefinition>(RegistryIds.MobEffect);
        for (int i = 0; i < s_fixed.Length; i++)
            effects.Add(i + 1, Identifier.Minecraft(s_fixed[i]), new MobEffectDefinition());

        return effects.Build();
    }

    public static bool TryGetEntry(RegistryAccess registries, int number, out RegistryEntry<MobEffectDefinition> effect) =>
        (registries.MobEffects.Count > 0 ? registries.MobEffects : s_fixedRegistry).TryGet(number, out effect);

    public static bool TryGetNumber(RegistryAccess registries, Identifier effect, out int number)
    {
        if (registries.MobEffects.Count > 0)
            return registries.MobEffects.TryGetNetworkId(effect, out number);

        number = effect.Namespace == "minecraft" ? Array.IndexOf(s_fixed, effect.Path) + 1 : 0;
        return number > 0;
    }

    public static bool TryGetName(RegistryAccess registries, int number, out Identifier effect)
    {
        if (registries.MobEffects.Count > 0)
            return registries.MobEffects.TryGetKey(number, out effect);

        bool known = number > 0 && number <= s_fixed.Length;
        effect = known ? Identifier.Minecraft(s_fixed[number - 1]) : default;
        return known;
    }
}
