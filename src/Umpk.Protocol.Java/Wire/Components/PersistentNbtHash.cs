using Umpk.Nbt;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>Hashes NBT that a vanilla data codec wrote, as opposed to NBT that vanilla itself carries opaquely.</summary>
/// <remarks>NBT stores a boolean as a byte, while the structural hash tells the two apart. In the data forms reachable from an item component every byte is a boolean, except the two unsigned-byte fields <c>amplifier</c> and <c>flight_duration</c>, the numeric <c>with</c> arguments of a translation, and the opaque tags listed in <see cref="IsOpaque"/>.</remarks>
internal static class PersistentNbtHash
{
    public static int Hash(in HashOps ops, NbtTag tag)
    {
        switch (tag)
        {
            case NbtByte value:
                return ops.Boolean(value.Value != 0);
            case NbtList list:
                {
                    var hashes = new int[list.Count];
                    for (int i = 0; i < hashes.Length; i++)
                        hashes[i] = Hash(ops, list[i]);

                    return ops.List(hashes);
                }

            case NbtCompound compound:
                return HashCompound(ops, compound);
            default:
                return ItemCodecPrimitives.HashNbt(ops, tag);
        }
    }

    private static int HashCompound(in HashOps ops, NbtCompound compound)
    {
        bool showsItem = compound.GetString("action") == "show_item";
        var entries = new List<(int, int)>(compound.Count);
        foreach ((string name, NbtTag value) in compound)
        {
            // The text model always writes the count of a hovered item, while the data form omits a count of one from 775 on.
            if (showsItem && !ops.WritesHoverCountOfOne && name == "count" && value is NbtInt { Value: 1 })
                continue;

            IReadOnlyList<NbtTag>? arguments = name == "with" ? Arguments(value) : null;

            // Vanilla omits an empty list of arguments.
            if (arguments is { Count: 0 })
                continue;

            int hash = arguments is not null ? HashArguments(ops, arguments)
                : IsOpaque(name) || value is NbtByte && name is "amplifier" or "flight_duration" ? ItemCodecPrimitives.HashNbt(ops, value)
                : Hash(ops, value);
            entries.Add((ops.String(name), hash));
        }

        return ops.Map(entries);
    }

    /// <summary>Translation arguments are texts or bare primitives. NBT has no boolean, so a received boolean argument is a byte to vanilla as well.</summary>
    private static int HashArguments(in HashOps ops, IReadOnlyList<NbtTag> arguments)
    {
        var hashes = new int[arguments.Count];
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = arguments[i] is NbtNumeric number ? ItemCodecPrimitives.HashNbt(ops, number) : Hash(ops, arguments[i]);

        return ops.List(hashes);
    }

    /// <summary>The arguments a <c>with</c> tag holds, or null when the tag holds none. Vanilla reads an array tag as a list of numbers.</summary>
    private static IReadOnlyList<NbtTag>? Arguments(NbtTag with) => with switch
    {
        NbtList list => [.. list],
        NbtByteArray bytes => [.. bytes.Value.Select(static value => new NbtByte(value))],
        NbtIntArray integers => [.. integers.Value.Select(static value => new NbtInt(value))],
        NbtLongArray longs => [.. longs.Value.Select(static value => new NbtLong(value))],
        _ => null,
    };

    private static bool IsOpaque(string name) =>
        name is "payload" or "entity_data" or "minecraft:custom_data" or "minecraft:entity_data" or "minecraft:block_entity_data" or "minecraft:bucket_entity_data";
}
