using Umpk.Game.Entities;

namespace Umpk.Client.Internal;

/// <summary>The villager data an entity has before any metadata arrives. From 1.19.3 a server leaves default values out of the spawn metadata, so an unemployed plains villager never states its data at all.</summary>
internal static class VillagerDefaults
{
    /// <summary>1.14 added the field. Earlier villagers carry a numeric profession with other meanings.</summary>
    private const int FirstVillagerDataProtocol = 477;

    /// <summary>From 1.21.9 a zombie villager's default is random on each side, so a server that omits it tells the client nothing.</summary>
    private const int FirstRandomZombieVillagerProtocol = 773;

    private static readonly Identifier Villager = Identifier.Minecraft("villager");
    private static readonly Identifier ZombieVillager = Identifier.Minecraft("zombie_villager");

    // Plains, no profession, level 1.
    private static readonly VillagerData Default = new(Type: 2, Profession: 0, Level: 1);

    /// <summary>The data to assume at spawn, or null for another entity type or an unknowable default.</summary>
    public static VillagerData? For(Identifier entityType, int protocol)
    {
        if (protocol < FirstVillagerDataProtocol)
            return null;

        if (entityType == Villager || (entityType == ZombieVillager && protocol < FirstRandomZombieVillagerProtocol))
            return Default;

        return null;
    }
}
