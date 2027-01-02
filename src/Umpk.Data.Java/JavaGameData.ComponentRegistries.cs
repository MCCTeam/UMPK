using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Data.Java;

public static partial class JavaGameData
{
    private static readonly Identifier BlockEntityTypeRegistry = Identifier.Minecraft("block_entity_type");

    /// <summary>Adds the built-in registries that item-component hashes name their entries from (see <c>Emitter.InternComponentRegistries</c> for the layout). They carry identity only, as the sound-event registry does. A protocol without hashed clicks has none.</summary>
    private static void AddComponentRegistries(RegistrySnapshotBuilder snapshot, int protocol)
    {
        ReadOnlySpan<byte> table = ComponentRegistryNames(protocol);
        if (table.IsEmpty)
            return;

        var reader = new PacketReader(table);
        object identity = new();
        for (int registries = reader.ReadVarInt(); registries > 0; registries--)
        {
            Identifier registry = Identifier.Parse(reader.ReadString());
            int count = reader.ReadVarInt();
            snapshot.Add(registry == BlockEntityTypeRegistry
                ? ReadNames(ref reader, registry, count, new BlockEntityTypeDefinition())
                : ReadNames(ref reader, registry, count, identity));
        }
    }

    private static IRegistry ReadNames<T>(ref PacketReader reader, Identifier registry, int count, T definition)
        where T : class
    {
        var builder = new RegistryBuilder<T>(registry, count);
        for (int id = 0; id < count; id++)
            builder.Add(id, Identifier.Parse(reader.ReadString()), definition);

        return builder.Build();
    }
}
