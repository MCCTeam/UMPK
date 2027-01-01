using Umpk.Game.World;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>Applies <c>minecraft:chunks_biomes</c>, which a server sends when <c>/fillbiome</c> or a plugin changes the biomes of chunks the client already holds.</summary>
internal static class ChunkBiomeUpdates
{
    /// <summary>Replaces the biomes of every loaded chunk the packet names. Vanilla skips a chunk it does not hold. Everything is decoded before anything is written, so a malformed chunk leaves the world as it was.</summary>
    /// <exception cref="ProtocolViolationException">The data of a loaded chunk is malformed.</exception>
    public static void Apply(ClientboundChunksBiomesPacket packet, World world, int protocol)
    {
        ChunkSectionLayout layout = LayoutFor(protocol);
        var decoded = new List<(ChunkColumn Column, IReadOnlyList<ChunkPalettedContainerWire> Sections)>(packet.Chunks.Count);
        foreach (ChunkBiomeEntry entry in packet.Chunks)
            if (world.GetColumn(entry.Chunk) is { } column)
                decoded.Add((column, ChunkCodecs.DecodeBiomeUpdate(entry.Buffer, column.SectionCount, layout)));

        foreach ((ChunkColumn column, IReadOnlyList<ChunkPalettedContainerWire> sections) in decoded)
            for (int i = 0; i < sections.Count; i++)
                ChunkCodecs.ApplyBiomes(column.GetOrCreateSection(i), sections[i], layout.HasBlockBiomes);

    }

    // The buffer holds the same containers a chunk frame does, framed the way that era's chunk frames are. The packet itself has one wire form since 1.19.4 and cannot say which.
    private static ChunkSectionLayout LayoutFor(int protocol) => protocol switch
    {
        >= JavaProtocols.V26_4 => ChunkSectionLayout.V26_4,
        >= JavaProtocols.V1_21_5 => ChunkSectionLayout.V1_21_5,
        >= JavaProtocols.V1_21_2 => ChunkSectionLayout.V1_21_2,
        _ => ChunkSectionLayout.V1_20_2,
    };
}
