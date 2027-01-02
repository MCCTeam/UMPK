using System.Text.Json;

namespace Umpk.DataGen;

/// <summary>The measured default maximum stack sizes of one flattened version. The dataset lists only the items that differ from <see cref="Default"/>.</summary>
internal sealed record ItemStackSizeTable(int Schema, int Default, int ItemCount, IReadOnlyList<KeyValuePair<string, int>> Sizes)
{
    public const string FileName = "item-stack-sizes.json";
    public const int DefaultSize = 64;

    /// <summary>Vanilla's upper bound for the max_stack_size component.</summary>
    private const int MaxSize = 99;

    public static ItemStackSizeTable? Load(VersionData version)
    {
        if (!version.RawFiles.TryGetValue(FileName, out JsonElement root))
            return null;

        List<KeyValuePair<string, int>> sizes = [];
        foreach (JsonProperty entry in root.GetProperty("items").EnumerateObject())
            sizes.Add(new(entry.Name, entry.Value.GetInt32()));
        return new ItemStackSizeTable(root.GetProperty("schema").GetInt32(), root.GetProperty("default").GetInt32(), root.GetProperty("item_count").GetInt32(), sizes);
    }

    /// <summary>Checks a version's measurement. Every flattened version must have one, because a missing file would make every item stack to 64. Pre-flattening versions must not have one.</summary>
    public static void Validate(VersionData version, List<string> problems)
    {
        void Reject(string message) => problems.Add($"proto {version.Protocol}: {FileName} {message}");
        bool legacy = version.Identity == "legacy";
        if (Load(version) is not { } table)
        {
            if (!legacy)
                Reject("is missing for a flattened protocol");
            return;
        }

        if (legacy)
            Reject("is not supported for a pre-flattening protocol");
        if (table.Schema != 1)
            Reject("has an unsupported schema");
        if (table.Default != DefaultSize)
            Reject($"must declare the default size {DefaultSize}");
        if (table.ItemCount != version.Items.Count)
            Reject($"measured {table.ItemCount} items, but items.json has {version.Items.Count}");

        HashSet<string> names = [.. version.Items.Select(item => item.Name)];
        string? previous = null;
        foreach ((string item, int size) in table.Sizes)
        {
            if (!names.Contains(item))
                Reject($"names the unknown item '{item}'");
            if (size is < 1 or > MaxSize)
                Reject($"has the size {size} for '{item}', outside 1..{MaxSize}");
            if (size == DefaultSize)
                Reject($"lists '{item}' with the default size");
            if (previous is not null && StringComparer.Ordinal.Compare(previous, item) >= 0)
                Reject($"is not sorted or repeats an item at '{item}'");
            previous = item;
        }
    }

    /// <summary>The sizes as runs of equal values over the items in network id order. Related items have neighboring ids, so the runs stay far smaller than a table of names.</summary>
    public IReadOnlyList<(int Length, int Size)> Runs(IReadOnlyList<RegistryItem> items)
    {
        Dictionary<string, int> sizes = new(Sizes, StringComparer.Ordinal);
        List<(int Length, int Size)> runs = [];
        foreach (RegistryItem item in items)
        {
            int size = sizes.GetValueOrDefault(item.Name, Default);
            if (runs.Count > 0 && runs[^1].Size == size)
                runs[^1] = (runs[^1].Length + 1, size);
            else
                runs.Add((1, size));
        }
        return runs;
    }
}
