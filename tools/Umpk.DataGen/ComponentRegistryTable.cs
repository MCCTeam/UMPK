using System.Text.Json;

namespace Umpk.DataGen;

/// <summary>The built-in registries whose entry names vanilla hashes inside item components. The server never synchronizes them, so the client takes the names from the dataset. The other registries that the hashes need have a table of their own or arrive during configuration.</summary>
internal static class ComponentRegistryTable
{
    private const string Flag = "hashedSlots";

    public static IReadOnlyList<string> RegistryNames { get; } =
    [
        "minecraft:block_entity_type",
        "minecraft:potion",
        "minecraft:villager_profession",
        "minecraft:villager_type",
    ];

    /// <summary>Whether the version's container clicks carry component hashes. Only those versions need the names.</summary>
    public static bool IsNeeded(VersionData version) =>
        version.Features.Flags.TryGetValue(Flag, out JsonElement hashed) && hashed.ValueKind == JsonValueKind.True;

    /// <summary>Checks that every registry is present and lists its entries without gaps in network id order, because the generated names are positional.</summary>
    public static void Validate(VersionData version, List<string> problems)
    {
        if (!IsNeeded(version))
            return;

        foreach (string registry in RegistryNames)
        {
            if (!version.Registries.TryGetValue(registry, out IReadOnlyList<RegistryItem>? entries) || entries.Count == 0)
            {
                problems.Add($"proto {version.Protocol}: registries.json has no {registry}, which the component hashes need");
                continue;
            }

            for (int id = 0; id < entries.Count; id++)
            {
                if (entries[id].Id == id)
                    continue;

                problems.Add($"proto {version.Protocol}: registries.json {registry} not gapless from 0 in file order (index {id} carries id {entries[id].Id})");
                break;
            }
        }
    }
}
