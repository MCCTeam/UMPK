namespace Umpk.Client.Commands.Suggestions;

/// <summary>The inventory slot names of a version.</summary>
/// <param name="Single">The names of one slot.</param>
/// <param name="All">The names of one slot and of slot ranges.</param>
internal sealed record SlotNames(IReadOnlyList<string> Single, IReadOnlyList<string> All)
{
    private static readonly (string Name, int Count)[] Containers = [("container.", 54), ("hotbar.", 9), ("inventory.", 27), ("enderchest.", 27)];
    private static readonly string[] Equipment = ["weapon", "weapon.mainhand", "weapon.offhand", "armor.head", "armor.chest", "armor.legs", "armor.feet"];

    /// <summary>1.13 to 1.20.4, which have no slot ranges.</summary>
    public static SlotNames Classic { get; } = Create([.. Containers, ("villager.", 8), ("horse.", 15)], [.. Equipment, "horse.saddle", "horse.armor", "horse.chest"], []);

    /// <summary>1.20.5 to 1.21.4.</summary>
    public static SlotNames Ranges { get; } = Modern("villager.", "horse.saddle");

    /// <summary>1.21.5 to 1.21.11: every mob has the same saddle slot.</summary>
    public static SlotNames SharedSaddle { get; } = Modern("villager.", "saddle");

    /// <summary>26.1 and later: the villager slots became the inventory of any mob.</summary>
    public static SlotNames MobInventory { get; } = Modern("mob.inventory.", "saddle");

    private static SlotNames Modern(string mobInventory, string saddle) => Create(
        [.. Containers, (mobInventory, 8), ("horse.", 15), ("player.crafting.", 4)],
        [.. Equipment, "contents", "armor.body", saddle, "horse.chest", "player.cursor"],
        ["weapon.*", "armor.*"]);

    private static SlotNames Create((string Name, int Count)[] groups, string[] slots, string[] ranges)
    {
        string[] single = [.. groups.SelectMany(static group => Enumerable.Range(0, group.Count).Select(i => $"{group.Name}{i}")), .. slots];
        return new SlotNames(single, ranges.Length == 0 ? single : [.. single, .. groups.Select(static group => group.Name + "*"), .. ranges]);
    }
}
