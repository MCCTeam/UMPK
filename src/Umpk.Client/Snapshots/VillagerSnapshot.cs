using Umpk.Game.Entities;

namespace Umpk.Client.Snapshots;

/// <summary>A villager's or zombie villager's biome type, profession and trading level.</summary>
/// <param name="TypeId">The <c>minecraft:villager_type</c> name, or null when a modded server sent an id vanilla does not have.</param>
/// <param name="ProfessionId">The <c>minecraft:villager_profession</c> name, or null when a modded server sent an id vanilla does not have. An unemployed villager has <c>minecraft:none</c>.</param>
/// <param name="Level">The trading level, from 1 (novice) to 5 (master).</param>
public sealed record VillagerSnapshot(Identifier? TypeId, Identifier? ProfessionId, int Level)
{
    /// <summary>Names the raw ids of decoded villager data.</summary>
    public static VillagerSnapshot Project(VillagerData data) =>
        new(VillagerDataNames.TypeName(data.Type), VillagerDataNames.ProfessionName(data.Profession), data.Level);
}
