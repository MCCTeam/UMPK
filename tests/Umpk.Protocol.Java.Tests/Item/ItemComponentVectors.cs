using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Protocol.Java.Codecs;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>The item components that the official 26.2, 26.3 and 26.4 server classes wrote: one payload and one structural hash per component value, and from 26.3 the default components of every item as one stack.</summary>
/// <remarks>The dynamic registries are bound in the order that the fixture names, because their ids belong to the session. The 26.4.1 classes wrote the same bytes as the 26.4 ones.</remarks>
internal sealed class ItemComponentVectors
{
    private static readonly Lazy<ItemComponentVectors> V26_2 = new(() => new ItemComponentVectors("ItemComponents26_2.native.json.gz"));

    private static readonly Lazy<ItemComponentVectors> V26_3 = new(() => new ItemComponentVectors("ItemComponents26_3.native.json.gz"));

    private static readonly Lazy<ItemComponentVectors> V26_4 = new(() => new ItemComponentVectors("ItemComponents26_4.native.json.gz"));

    private readonly Dictionary<string, string[]> _registries;

    private ItemComponentVectors(string resource)
    {
        using Stream compressed = typeof(ItemComponentVectors).Assembly.GetManifestResourceStream($"Umpk.Protocol.Java.Tests.Fixtures.{resource}")
            ?? throw new InvalidOperationException($"The fixture '{resource}' is not embedded.");
        using var stream = new GZipStream(compressed, CompressionMode.Decompress);
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        _registries = root.GetProperty("registries").EnumerateObject()
            .ToDictionary(row => row.Name, row => row.Value.EnumerateArray().Select(name => name.GetString()!).ToArray());
        Components = [.. root.GetProperty("vectors").EnumerateArray().Select(row => new ComponentVector(
            Identifier.Parse(row.GetProperty("component").GetString()!),
            row.GetProperty("name").GetString()!,
            row.TryGetProperty("input_hex", out JsonElement input) ? Convert.FromHexString(input.GetString()!) : null,
            Convert.FromHexString(row.GetProperty("payload_hex").GetString()!),
            NullableInt(row.GetProperty("hash"))))];
        Items = !root.TryGetProperty("items", out JsonElement items) ? [] : [.. items.EnumerateArray().Select(row => new ItemVector(
            Identifier.Parse(row.GetProperty("item").GetString()!),
            Convert.FromHexString(row.GetProperty("stack_hex").GetString()!),
            row.GetProperty("hashes").EnumerateArray().ToDictionary(pair => pair[0].GetInt32(), pair => NullableInt(pair[1]))))];
    }

    public IReadOnlyList<ComponentVector> Components { get; }

    public IReadOnlyList<ItemVector> Items { get; }

    public static ItemComponentVectors At(int protocol) => protocol switch
    {
        JavaProtocols.V26_2 => V26_2.Value,
        JavaProtocols.V26_3 => V26_3.Value,
        JavaProtocols.V26_4 or JavaProtocols.V26_4_1 => V26_4.Value,
        _ => throw new InvalidOperationException($"Protocol {protocol} has no native component vectors. Generate them from its official classes."),
    };

    public static ItemComponentTable Table(int protocol) => protocol switch
    {
        JavaProtocols.V26_2 => ItemStackCodecs.ComponentsV26_2,
        JavaProtocols.V26_3 => ItemStackCodecs.ComponentsV26_3,
        JavaProtocols.V26_4 or JavaProtocols.V26_4_1 => ItemStackCodecs.ComponentsV26_4,
        _ => throw new InvalidOperationException($"Protocol {protocol} has no component table here."),
    };

    public ComponentVector this[string component, string name] =>
        Components.Single(vector => vector.Component == Identifier.Minecraft(component) && vector.Name == name);

    public IReadOnlyList<string> Registry(string path) => _registries["minecraft:" + path];

    /// <summary>The generated registries of a protocol, with the entry names that only the fixture knows.</summary>
    public PacketCodecContext Context(int protocol)
    {
        RegistrySnapshot snapshot = JavaGameData.Registries(protocol).Snapshot;
        RegistryAccess generated = RegistryAccess.FromSnapshot(snapshot);
        foreach ((string id, string[] names) in _registries)
        {
            Identifier registryId = Identifier.Parse(id);
            if (registryId == RegistryIds.Item)
            {
                // Without default components a stack keeps every component of its patch, also one that equals the item's default.
                snapshot = snapshot.With(Build(registryId, names, new ItemDefinition(64)));
            }
            else if (registryId == RegistryIds.Enchantment)
                snapshot = snapshot.With(Build(registryId, names, new EnchantmentDefinition(5)));
            else if (!generated.TryGetRegistry(registryId, out _))
                snapshot = snapshot.With(Build(registryId, names, new object()));
        }

        return new PacketCodecContext(RegistryAccess.FromSnapshot(snapshot), IConnectionCodecState.Empty);
    }

    private static Registry<T> Build<T>(Identifier registryId, string[] names, T value)
        where T : class
    {
        var builder = new RegistryBuilder<T>(registryId, names.Length);
        for (int i = 0; i < names.Length; i++)
            builder.Add(i, Identifier.Parse(names[i]), value);

        return builder.Build();
    }

    /// <summary>The codec a protocol binds for a component.</summary>
    public static ItemComponentCodec Codec(int protocol, string component) => Codec(Table(protocol), component);

    public static ItemComponentCodec Codec(ItemComponentTable table, string component) =>
        table.CompactCodec(table.WireId(DataComponents.Unmodeled(Identifier.Parse(component))));

    /// <summary>Decodes one payload and requires that the codec reads all of it.</summary>
    public static object Decode(ItemComponentCodec codec, byte[] payload, PacketCodecContext context)
    {
        var reader = new PacketReader(payload);
        object value = codec.Decode(ref reader, context);
        Assert.Equal(0, reader.Remaining);
        return value;
    }

    public static byte[] Encode(ItemComponentCodec codec, object value, PacketCodecContext context)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        codec.Encode(ref writer, value, context);
        return buffer.WrittenSpan.ToArray();
    }

    private static int? NullableInt(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetInt32();
}

/// <summary>One component value.</summary>
/// <param name="Component">The component id.</param>
/// <param name="Name">The variant name.</param>
/// <param name="Input">Bytes that vanilla accepts but writes back as <paramref name="Payload"/>; null when it writes them unchanged.</param>
/// <param name="Payload">The bytes vanilla writes.</param>
/// <param name="Hash">The vanilla hash, or null when the value has no data form.</param>
internal sealed record ComponentVector(Identifier Component, string Name, byte[]? Input, byte[] Payload, int? Hash)
{
    public override string ToString() => $"{Component} {Name}";
}

/// <summary>One item with every default component written into its patch.</summary>
/// <param name="Item">The item id.</param>
/// <param name="Stack">The stack bytes: count, item id, patch.</param>
/// <param name="Hashes">The vanilla hash by component wire id.</param>
internal sealed record ItemVector(Identifier Item, byte[] Stack, IReadOnlyDictionary<int, int?> Hashes);
