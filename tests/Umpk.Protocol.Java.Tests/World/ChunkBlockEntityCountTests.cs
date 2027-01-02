using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;
using static Umpk.Protocol.Java.Tests.Support.LiteralFrame;

namespace Umpk.Protocol.Java.Tests.World;

/// <summary>A chunk holds one block entity per block, which is far more than one section's worth.</summary>
public sealed class ChunkBlockEntityCountTests
{
    [Theory]
    [InlineData(770)]
    [InlineData(778)]
    public void AChunkKeepsMoreThanOneSectionOfBlockEntities(int protocol)
    {
        const int Count = 5000;
        var entities = new List<byte>();
        for (int i = 0; i < Count; i++)
            entities.AddRange([(byte)i, .. I16((short)(i >> 8)), 7, 0]);

        byte[] frame = [.. I32(1), .. I32(-1), 0, 0, .. VarInt(Count), .. entities, 0, 0, 0, 0, 0, 0];
        var chunk = Assert.IsType<ClientboundLevelChunkPacket>(Clientbound(protocol, "level_chunk_with_light").DecodeFrame(frame));

        Assert.Equal(Count, chunk.BlockEntities.Count);
        Assert.Equal(new BlockPos(16 + 8, 19, -16 + 7), chunk.BlockEntities[^1].Position);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_000)]
    public void AnImpossibleCountLeavesTheChunkUsable(int count)
    {
        byte[] frame = [.. I32(1), .. I32(-1), 0, 0, .. VarInt(count), 0, 0, 0, 0, 0, 0];

        Assert.Empty(Assert.IsType<ClientboundLevelChunkPacket>(Clientbound(778, "level_chunk_with_light").DecodeFrame(frame)).BlockEntities);
    }
}
