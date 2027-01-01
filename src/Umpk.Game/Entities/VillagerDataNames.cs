namespace Umpk.Game.Entities;

/// <summary>The registry names behind the numeric ids in <see cref="VillagerData"/>. Vanilla registers both sets in code and no server sends them. Every protocol with the field (477 and up) uses the same ids.</summary>
public static class VillagerDataNames
{
    private static readonly Identifier[] Types =
    [
        Identifier.Minecraft("desert"),
        Identifier.Minecraft("jungle"),
        Identifier.Minecraft("plains"),
        Identifier.Minecraft("savanna"),
        Identifier.Minecraft("snow"),
        Identifier.Minecraft("swamp"),
        Identifier.Minecraft("taiga"),
    ];

    private static readonly Identifier[] Professions =
    [
        Identifier.Minecraft("none"),
        Identifier.Minecraft("armorer"),
        Identifier.Minecraft("butcher"),
        Identifier.Minecraft("cartographer"),
        Identifier.Minecraft("cleric"),
        Identifier.Minecraft("farmer"),
        Identifier.Minecraft("fisherman"),
        Identifier.Minecraft("fletcher"),
        Identifier.Minecraft("leatherworker"),
        Identifier.Minecraft("librarian"),
        Identifier.Minecraft("mason"),
        Identifier.Minecraft("nitwit"),
        Identifier.Minecraft("shepherd"),
        Identifier.Minecraft("toolsmith"),
        Identifier.Minecraft("weaponsmith"),
    ];

    /// <summary>The <c>minecraft:villager_type</c> name of an id, or null for an id vanilla does not register.</summary>
    public static Identifier? TypeName(int id) => NameOf(Types, id);

    /// <summary>The <c>minecraft:villager_profession</c> name of an id, or null for an id vanilla does not register.</summary>
    public static Identifier? ProfessionName(int id) => NameOf(Professions, id);

    private static Identifier? NameOf(Identifier[] names, int id) => (uint)id < (uint)names.Length ? names[id] : null;
}
