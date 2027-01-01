using System.Buffers;
using Umpk.Game.World;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Protocol.Java.Tests;

/// <summary>Where each chunk format keeps its biomes. Every frame here marks one cell with its own id, so a wrong offset, axis order or element width reads another value. The recorded-frame check in <c>BiomeNameTests</c> covers real server bytes; these cover the shapes the recordings do not hold, such as dimensions without sky light and chunks without sections.</summary>
public sealed class ChunkBiomeDecodeTests
{
    private const int Background = 1;
    private const int Marker = 9;

    // Column (3, 5) of the 16x16 grid, and cell (3, 1, 2) of the 4x4x4 one.
    private const int MarkedColumn = (5 * 16) + 3;
    private const int MarkedCell = (1 * 16) + (2 * 4) + 3;

    /// <summary>1.8 keeps all light after all blocks, so the biomes move with both the section count and the sky light.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(3, false)]
    public void V1_8_ReadsTheByteArrayAfterTheLight(int sections, bool skyLight)
    {
        var blob = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(blob);
        w.WriteBytes(new byte[sections * 8192]);
        w.WriteBytes(Light(sections, skyLight));
        w.WriteBytes(ByteBiomes());

        AssertMarkedColumn(Decode(ChunkCodecs.V1_8, LegacyFrame(fullChunk: true, sections, blob.WrittenSpan)));
    }

    /// <summary>1.9 to 1.12.2 send a byte per column and 1.13 an int. The light of the last section separates it from the blocks.</summary>
    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 1, true)]
    [InlineData(false, 1, false)]
    [InlineData(false, 3, true)]
    [InlineData(false, 3, false)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 1, false)]
    [InlineData(true, 3, true)]
    [InlineData(true, 3, false)]
    public void V1_9To1_13_ReadsTheArrayAfterTheLastSection(bool flattened, int sections, bool skyLight)
    {
        ClientboundLevelChunkPacket packet = DecodePre1_14(flattened, sections, skyLight, flattened ? IntBiomes() : ByteBiomes());

        AssertMarkedColumn(packet);
        for (int i = 0; i < sections; i++)
            Assert.Equal(1, packet.Column.GetBlockStateId(0, i * 16, 0));

    }

    /// <summary>A 1.9 server sizes each section as 4096 longs, whatever it really holds, and leaves the surplus as zeros after the biomes. 1.9.1 corrected that. The surplus must not pass for sky light in the Nether or the End.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(3, false)]
    public void V1_9_IgnoresTheUnusedBufferAfterTheBiomes(int sections, bool skyLight)
    {
        byte[] padding = new byte[sections * (4096 - 256) * 8];

        AssertMarkedColumn(DecodePre1_14(flattened: false, sections, skyLight, [.. ByteBiomes(), .. padding]));
    }

    /// <summary>A server that stops short must not cost the client its blocks.</summary>
    [Fact]
    public void V1_9_AShortArrayLeavesBiomesUnknownAndKeepsTheBlocks()
    {
        ClientboundLevelChunkPacket packet = DecodePre1_14(flattened: false, sections: 1, skyLight: true, biomes: []);

        Assert.Null(packet.Column.Biomes);
        Assert.Equal(1, packet.Column.GetBlockStateId(0, 0, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void V1_14_ReadsTheIntArrayAtTheEndOfTheBuffer(int sections)
    {
        byte[] buffer = [.. ModernSections(sections), .. IntBiomes()];

        AssertMarkedColumn(Decode(ChunkCodecs.V1_14, NbtFrame(sections, forgetOldData: false, biomes: [], buffer)));
    }

    /// <summary>1.15 to 1.16.1 send 1024 ints ahead of the section buffer. Only 1.16 adds the forget-old-data flag.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    public void V1_15To1_16_1_ReadTheCellsBeforeTheBuffer(bool forgetOldData, int sections)
    {
        var biomes = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(biomes);
        foreach (int id in Cells(1024))
            w.WriteInt(id);

        AssertMarkedCell(Decode(
            forgetOldData ? ChunkCodecs.V1_16 : ChunkCodecs.V1_15,
            NbtFrame(sections, forgetOldData, biomes.WrittenSpan, ModernSections(sections))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void V1_16_2_ReadsTheVarIntCells(int sections) =>
        AssertMarkedCell(Decode(ChunkCodecs.V1_16_2, NbtFrame(sections, forgetOldData: false, VarIntCells(1024), ModernSections(sections))));

    /// <summary>1.17 has no full-chunk flag, and a datapack dimension can be taller than 256 blocks.</summary>
    [Theory]
    [InlineData(0, 1024)]
    [InlineData(2, 1024)]
    [InlineData(2, 1536)]
    public void V1_17_ReadsTheVarIntCells(int sections, int cells)
    {
        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        w.WriteVarInt(1);
        w.WriteLong((1L << sections) - 1);
        w.WriteNbt(new NbtCompound(), NbtWireFormat.JavaNamedRoot);
        w.WriteBytes(VarIntCells(cells));
        WriteBuffer(ref w, ModernSections(sections));

        AssertMarkedCell(Decode(ChunkCodecs.V1_17, frame.WrittenSpan));
    }

    /// <summary>A partial frame has no biome array, so it must report none instead of reading light or padding as ids.</summary>
    [Fact]
    public void APartialFrameStatesNoBiomes()
    {
        var blob = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(blob);
        w.WriteBytes(new byte[8192]);
        w.WriteBytes(Light(1, skyLight: true));

        Assert.Null(Decode(ChunkCodecs.V1_8, LegacyFrame(fullChunk: false, 1, blob.WrittenSpan)).Column.Biomes);
        Assert.Null(DecodePre1_14(flattened: false, sections: 1, skyLight: true, biomes: new byte[256], fullChunk: false).Column.Biomes);
        Assert.Null(Decode(ChunkCodecs.V1_14, NbtFrame(1, false, [], [.. ModernSections(1), .. new byte[1024]], fullChunk: false)).Column.Biomes);
        Assert.Null(Decode(ChunkCodecs.V1_15, NbtFrame(1, false, [], ModernSections(1), fullChunk: false)).Column.Biomes);
        Assert.Null(Decode(ChunkCodecs.V1_16_2, NbtFrame(1, false, [], ModernSections(1), fullChunk: false)).Column.Biomes);
    }

    /// <summary>A section with more than eight biomes drops the palette and packs the ids themselves. Those ids used to be thrown away, which left the whole section on id 0.</summary>
    [Theory]
    [InlineData(765)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(777)]
    public void V1_18AndLater_ReadDirectBiomeIds(int protocol)
    {
        const int Bits = 6;
        long[] packed = new long[7];
        for (int i = 0; i < 64; i++)
            packed[i / 10] |= (long)(63 - i) << (i % 10 * Bits);

        bool prefixed = protocol < 770;
        var section = new ArrayBufferWriter<byte>();
        var s = new PacketWriter(section);
        s.WriteShort(0);
        if (protocol >= 775)
            s.WriteShort(0);

        s.WriteByte(0);
        s.WriteVarInt(0);
        if (prefixed)
            s.WriteVarInt(0);

        s.WriteByte(Bits);
        if (prefixed)
            s.WriteVarInt(packed.Length);

        foreach (long word in packed)
            s.WriteLong(word);

        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        if (prefixed)
            w.WriteNbt(new NbtCompound(), NbtWireFormat.JavaUnnamedRoot);

        else
            w.WriteVarInt(0);

        WriteBuffer(ref w, section.WrittenSpan);

        ChunkColumn column = Decode(
            protocol switch { 765 => ChunkCodecs.V1_20_2, 769 => ChunkCodecs.V1_21_2, 770 => ChunkCodecs.V1_21_5, _ => ChunkCodecs.V26_1 },
            frame.WrittenSpan).Column;
        ChunkSection decoded = column.GetSection(0)!;
        for (int i = 0; i < 64; i++)
            Assert.Equal(63 - i, decoded.GetBiomeId(i & 3, i >> 4, (i >> 2) & 3));

    }

    private static void AssertMarkedColumn(ClientboundLevelChunkPacket packet)
    {
        ColumnBiomes biomes = Assert.IsType<ColumnBiomes>(packet.Column.Biomes);
        for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
                Assert.Equal((z * 16) + x == MarkedColumn ? Marker : Background, biomes.GetBiomeId(x, 70, z));

    }

    private static void AssertMarkedCell(ClientboundLevelChunkPacket packet)
    {
        ColumnBiomes biomes = Assert.IsType<ColumnBiomes>(packet.Column.Biomes);
        for (int y = 0; y < 256; y += 4)
            for (int z = 0; z < 16; z += 4)
                for (int x = 0; x < 16; x += 4)
                    Assert.Equal((x, y, z) == (12, 4, 8) ? Marker : Background, biomes.GetBiomeId(x, y, z));

    }

    private static ClientboundLevelChunkPacket Decode(PacketCodec<ClientboundLevelChunkPacket> codec, ReadOnlySpan<byte> frame)
    {
        var reader = new PacketReader(frame);
        return codec.Decode(ref reader, PacketCodecContext.Registryless);
    }

    private static byte[] ByteBiomes()
    {
        byte[] ids = new byte[256];
        Array.Fill(ids, (byte)Background);
        ids[MarkedColumn] = Marker;
        return ids;
    }

    private static byte[] IntBiomes()
    {
        var buffer = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(buffer);
        foreach (byte id in ByteBiomes())
            w.WriteInt(id);

        return buffer.WrittenSpan.ToArray();
    }

    private static int[] Cells(int count)
    {
        int[] ids = new int[count];
        Array.Fill(ids, Background);
        ids[MarkedCell] = Marker;
        return ids;
    }

    private static byte[] VarIntCells(int count)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(buffer);
        w.WriteVarInt(count);
        foreach (int id in Cells(count))
            w.WriteVarInt(id);

        return buffer.WrittenSpan.ToArray();
    }

    // Filled with a value no biome here uses, so reading light as biomes fails the assertions.
    private static byte[] Light(int sections, bool skyLight)
    {
        byte[] light = new byte[sections * (skyLight ? 4096 : 2048)];
        Array.Fill(light, (byte)0xFF);
        return light;
    }

    private static byte[] LegacyFrame(bool fullChunk, int sections, ReadOnlySpan<byte> blob)
    {
        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        w.WriteBool(fullChunk);
        w.WriteUShort((ushort)((1 << sections) - 1));
        WriteBuffer(ref w, blob);
        return frame.WrittenSpan.ToArray();
    }

    private static ClientboundLevelChunkPacket DecodePre1_14(
        bool flattened, int sections, bool skyLight, byte[] biomes, bool fullChunk = true)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var b = new PacketWriter(buffer);
        for (int i = 0; i < sections; i++)
        {
            // One palette entry, so every cell of the section is state 1.
            b.WriteByte(4);
            b.WriteVarInt(1);
            b.WriteVarInt(1);
            b.WriteVarInt(256);
            b.WriteBytes(new byte[2048]);
            b.WriteBytes(Light(1, skyLight));
        }

        b.WriteBytes(biomes);

        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        w.WriteBool(fullChunk);
        w.WriteVarInt((1 << sections) - 1);
        WriteBuffer(ref w, buffer.WrittenSpan);
        w.WriteVarInt(0);
        return Decode(flattened ? ChunkCodecs.V1_13 : ChunkCodecs.V1_9, frame.WrittenSpan);
    }

    private static byte[] ModernSections(int count)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(buffer);
        for (int i = 0; i < count; i++)
        {
            w.WriteShort(4096);
            w.WriteByte(4);
            w.WriteVarInt(1);
            w.WriteVarInt(1);
            w.WriteVarInt(256);
            w.WriteBytes(new byte[2048]);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static byte[] NbtFrame(
        int sections, bool forgetOldData, ReadOnlySpan<byte> biomes, ReadOnlySpan<byte> buffer, bool fullChunk = true)
    {
        var frame = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(frame);
        w.WriteInt(0);
        w.WriteInt(0);
        w.WriteBool(fullChunk);
        if (forgetOldData)
            w.WriteBool(true);

        w.WriteVarInt((1 << sections) - 1);
        w.WriteNbt(new NbtCompound(), NbtWireFormat.JavaNamedRoot);
        w.WriteBytes(biomes);
        WriteBuffer(ref w, buffer);
        return frame.WrittenSpan.ToArray();
    }

    private static void WriteBuffer(ref PacketWriter w, ReadOnlySpan<byte> buffer)
    {
        w.WriteVarInt(buffer.Length);
        w.WriteBytes(buffer);
        w.WriteVarInt(0);
    }
}
