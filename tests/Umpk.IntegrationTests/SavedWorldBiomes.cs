using System.Buffers.Binary;
using System.IO.Compression;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.IntegrationTests;

/// <summary>Reads the biomes a vanilla server saved in its region files. The server writes them from its own world, so they are an answer to compare the client against that shares no code with the client's chunk decoding.</summary>
internal sealed class SavedWorldBiomes
{
    private readonly Dictionary<ChunkPos, NbtCompound> _chunks = [];

    /// <summary>Reads every region file of a directory.</summary>
    public static SavedWorldBiomes Read(string regionDirectory)
    {
        var world = new SavedWorldBiomes();
        foreach (string file in Directory.GetFiles(regionDirectory, "r.*.mca"))
            world.ReadRegion(File.ReadAllBytes(file));

        return world;
    }

    /// <summary>The number of chunks found.</summary>
    public int Count => _chunks.Count;

    /// <summary>The saved biome at a block: a name from 1.18, a numeric id before. Null when the chunk or section was not saved.</summary>
    public string? At(int x, int y, int z)
    {
        if (!_chunks.TryGetValue(new ChunkPos(x >> 4, z >> 4), out NbtCompound? chunk))
            return null;

        int cellX = (x & 15) >> 2;
        int cellZ = (z & 15) >> 2;
        if (chunk.GetCompound("Level") is { } level)
            return level["Biomes"] switch
            {
                NbtByteArray bytes => Number((byte)bytes.Value[((z & 15) * 16) + (x & 15)]),
                NbtIntArray { Value.Length: 256 } columns => Number(columns.Value[((z & 15) * 16) + (x & 15)]),
                NbtIntArray cells => Number(cells.Value[((y >> 2) * 16) + (cellZ * 4) + cellX]),
                _ => null,
            };

        foreach (NbtTag tag in chunk.GetList("sections")!)
        {
            var section = (NbtCompound)tag;
            if (section.GetByte("Y") != y >> 4 || section.GetCompound("biomes") is not { } biomes)
                continue;

            NbtList palette = biomes.GetList("palette")!;
            if (!biomes.TryGet("data", out NbtLongArray? data))
                return ((NbtString)palette[0]).Value;

            int bits = 1;
            while (1 << bits < palette.Count)
                bits++;

            // 26.4 saves one biome per block. The older 64 cells fit in 7 longs, and 4096 blocks need at least 64.
            int cell = data.Value.Length >= 64
                ? ((y & 15) * 256) + ((z & 15) * 16) + (x & 15)
                : (((y & 15) >> 2) * 16) + (cellZ * 4) + cellX;
            int perLong = 64 / bits;
            long index = (data.Value[cell / perLong] >> (cell % perLong * bits)) & ((1L << bits) - 1);
            return ((NbtString)palette[(int)index]).Value;
        }

        return null;
    }

    private static string Number(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // A region starts with 1024 entries of (sector offset, sector count). Each chunk is a length, a compression type and the compressed NBT.
    private void ReadRegion(byte[] file)
    {
        for (int i = 0; i < 1024 && file.Length >= 8192; i++)
        {
            int offset = (BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(i * 4)) >>> 8) * 4096;
            if (offset == 0)
                continue;

            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(offset));
            using var compressed = new MemoryStream(file, offset + 5, length - 1);
            using Stream plain = file[offset + 4] switch
            {
                1 => new GZipStream(compressed, CompressionMode.Decompress),
                2 => new ZLibStream(compressed, CompressionMode.Decompress),
                byte other => throw new InvalidDataException($"Region chunk compression {other} is not supported."),
            };
            using var buffer = new MemoryStream();
            plain.CopyTo(buffer);

            var reader = new PacketReader(buffer.ToArray());
            var chunk = (NbtCompound)reader.ReadNbt(NbtWireFormat.JavaNamedRoot);
            NbtCompound owner = chunk.GetCompound("Level") ?? chunk;
            _chunks[new ChunkPos(owner.GetInt("xPos"), owner.GetInt("zPos"))] = chunk;
        }
    }
}
