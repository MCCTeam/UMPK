using Umpk.Game.Registries;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>Turns the server's own <c>minecraft:worldgen/biome</c> data into the registry that gives chunk biome ids their names. The ids are assigned per server and datapacks add their own, so no built-in table can stand in for it.</summary>
/// <remarks>
/// <para>The data has the two shapes <see cref="DimensionTypes"/> reads: one packed <c>registry_data</c> packet from 1.20.5, and one NBT blob for every registry from 1.16.2 to 1.20.4. Protocols before that send nothing and use the built-in ids.</para>
/// <para>Only the id and the name are kept, so an entry the server sent without its element (the known-packs handshake) is as good as a full one.</para>
/// </remarks>
internal static class Biomes
{
    /// <summary>Builds the registry from a <c>registry_data</c> packet, whose entry order is the network id order.</summary>
    public static Registry<BiomeDefinition> FromPackedEntries(IReadOnlyList<PackedRegistryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var builder = new RegistryBuilder<BiomeDefinition>(RegistryIds.Biome, entries.Count);
        var definition = new BiomeDefinition();
        for (int id = 0; id < entries.Count; id++)
            builder.Add(id, entries[id].Id, definition);

        return builder.Build();
    }

    /// <summary>Builds the registry from the JoinGame blob (1.16.2-1.20.1) or the configuration-phase blob of the same shape (1.20.2-1.20.4). Returns null when the blob has no biome section.</summary>
    public static Registry<BiomeDefinition>? FromJoinGameRegistry(NbtTag? blob)
    {
        if (blob is not NbtCompound root
            || root.GetCompound(RegistryIds.Biome.ToString())?.GetList("value") is not { } values)
            return null;

        var builder = new RegistryBuilder<BiomeDefinition>(RegistryIds.Biome, values.Count);
        var definition = new BiomeDefinition();
        foreach (NbtTag item in values)
            if (item is NbtCompound record
                && record.ContainsKey("id")
                && Identifier.TryParse(record.GetString("name"), out Identifier name))
                builder.Add(record.GetInt("id"), name, definition);

        return builder.Build();
    }
}
