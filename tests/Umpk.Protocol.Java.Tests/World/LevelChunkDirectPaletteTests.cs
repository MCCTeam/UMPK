using System.Buffers;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Protocol.Java.Tests.World;

/// <summary>Sections with more than 256 different block states use the direct palette. The server writes an empty palette (one zero VarInt) for it through 1.12.2 and writes no palette field at all in 1.13-1.13.2.</summary>
/// <remarks>Vanilla evidence: the direct palette's write method in 1.12.2 (<c>axu.b</c>) writes a zero VarInt, and the same method in 1.13 (<c>bmx.b</c>) and 1.13.2 (<c>bng.b</c>) is empty.</remarks>
public sealed class LevelChunkDirectPaletteTests
{
    private const int CellCount = 4096;

    [Theory]
    [InlineData(false, 13, true)]    // 1.9-1.12.2, overworld
    [InlineData(false, 13, false)]   // 1.9-1.12.2, no sky light
    [InlineData(true, 14, true)]     // 1.13-1.13.2, overworld
    [InlineData(true, 14, false)]    // 1.13-1.13.2, no sky light
    public void DirectSectionsDecodeEveryBlockState(bool flattened, int bits, bool skyLight)
    {
        ClientboundLevelChunkPacket packet = Decode(flattened, bits, skyLight);

        for (int section = 0; section < 2; section++)
            for (int cell = 0; cell < CellCount; cell++)
                Assert.Equal(
                    State(section, cell),
                    packet.Column.GetBlockStateId(cell & 15, (section * 16) + (cell >> 8), (cell >> 4) & 15));
    }

    // More than 256 different values, and each one fits in 13 bits.
    private static int State(int section, int cell) => ((cell * 7) + (section * 31) + 1) % 8000;

    private static ClientboundLevelChunkPacket Decode(bool flattened, int bits, bool skyLight)
    {
        var body = new ArrayBufferWriter<byte>();
        var bw = new PacketWriter(body);
        for (int section = 0; section < 2; section++)
        {
            var packed = new ulong[CellCount * bits / 64];
            for (int cell = 0; cell < CellCount; cell++)
            {
                ulong state = (ulong)State(section, cell);
                int bit = cell * bits;
                packed[bit >> 6] |= state << (bit & 63);
                if ((bit & 63) + bits > 64)
                    packed[(bit >> 6) + 1] |= state >> (64 - (bit & 63));
            }

            bw.WriteByte((byte)bits);
            if (!flattened)
                bw.WriteVarInt(0);

            bw.WriteVarInt(packed.Length);
            foreach (ulong value in packed)
                bw.WriteLong((long)value);

            bw.WriteBytes(new byte[skyLight ? 4096 : 2048]);
        }

        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        w.WriteBool(false);
        w.WriteVarInt(0b11);
        w.WriteVarInt(body.WrittenCount);
        w.WriteBytes(body.WrittenSpan);
        w.WriteVarInt(0);

        var reader = new PacketReader(frame.WrittenSpan.ToArray());
        return (flattened ? ChunkCodecs.V1_13 : ChunkCodecs.V1_9).Decode(ref reader, PacketCodecContext.Registryless);
    }
}
