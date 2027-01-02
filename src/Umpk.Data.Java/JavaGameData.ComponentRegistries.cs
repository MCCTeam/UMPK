using Umpk.Game.Registries;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Data.Java;

public static partial class JavaGameData
{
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
            var builder = new RegistryBuilder<object>(registry, count);
            for (int id = 0; id < count; id++)
                builder.Add(id, Identifier.Parse(reader.ReadString()), identity);
            snapshot.Add(builder.Build());
        }
    }
}
