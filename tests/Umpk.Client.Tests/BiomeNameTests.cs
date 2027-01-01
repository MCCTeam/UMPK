using System.Buffers;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit;
using Umpk.TestKit.Corpus;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A biome lookup needs two halves: the id the chunk carries and the name the version or the server gives it. Each half can fail silently, because id 0 is a real biome on every version.</summary>
public sealed class BiomeNameTests
{
    /// <summary>What the recorded vanilla servers sent: every biome in the first chunks of each protocol's join, by name. 26.3 has no recording.</summary>
    public static TheoryData<int, string> RecordedBiomes => new()
    {
        { 47, "desert,plains" },
        { 107, "plains" },
        { 108, "beaches,ocean,river" },
        { 109, "plains" },
        { 110, "beaches,river,roofed_forest,swampland" },
        { 210, "extreme_hills,extreme_hills_with_trees,roofed_forest" },
        { 315, "plains" },
        { 316, "plains,roofed_forest,swampland" },
        { 335, "plains" },
        { 338, "plains" },
        { 340, "plains" },
        { 393, "snowy_tundra" },
        { 401, "forest,plains" },
        { 404, "deep_ocean,ocean" },
        { 477, "plains" },
        { 480, "plains" },
        { 485, "plains" },
        { 490, "plains" },
        { 498, "plains" },
        { 573, "plains" },
        { 575, "plains" },
        { 578, "plains" },
        { 735, "plains" },
        { 736, "plains" },
        { 751, "plains" },
        { 753, "plains" },
        { 754, "plains" },
        { 755, "plains" },
        { 756, "plains" },
        { 757, "plains" },
        { 758, "plains" },
        { 759, "plains" },
        { 760, "plains" },
        { 761, "plains" },
        { 762, "plains" },
        { 763, "plains" },
        { 764, "plains" },
        { 765, "plains" },
        { 766, "plains" },
        { 767, "plains" },
        { 768, "dripstone_caves,plains" },
        { 769, "deep_dark,jungle,lush_caves" },
        { 770, "forest,old_growth_birch_forest" },
        { 771, "plains" },
        { 772, "deep_dark,dripstone_caves,forest" },
        { 773, "birch_forest,dark_forest,lush_caves" },
        { 774, "frozen_ocean,lush_caves,taiga" },
        { 775, "jungle,lush_caves,stony_shore" },
        { 776, "forest" },
    };

    [Theory]
    [MemberData(nameof(RecordedBiomes))]
    public async Task RecordedJoin_NamesTheBiomesAroundThePlayer(int protocol, string expected) =>
        Assert.Equal(expected, await ReplayAsync(protocol));

    /// <summary>The ids follow the order of the server's entries, including the ones it sends without an element because the client said it knows the pack.</summary>
    [Fact]
    public async Task PackedRegistry_NamesIdsInEntryOrder()
    {
        ApplierHarness harness = NewHarness(JavaVersions.V1_21_5);
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(
            RegistryIds.Biome,
            [
                new PackedRegistryEntry(Identifier.Minecraft("badlands"), null),
                new PackedRegistryEntry(new Identifier("mypack", "glow_caves"), new NbtCompound()),
            ]));
        await JoinAsync(harness);

        World world = harness.State.World;
        world.LoadColumn(new ChunkPos(0, 0)).SetSection(0, ChunkSection.Filled(0, biomeId: 1));

        Assert.Equal(new Identifier("mypack", "glow_caves"), world.GetBiome(new BlockPos(0, world.Dimension.MinY, 0)).Id);
        Assert.Equal(2, harness.State.Registries!.Biomes.Count);
    }

    /// <summary>A proxy can move the client to a server with other biomes. The new table replaces the old one whole, even when it is empty.</summary>
    [Fact]
    public async Task ASecondRegistry_ReplacesTheFirst()
    {
        ApplierHarness harness = NewHarness(JavaVersions.V1_21_5);
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(
            RegistryIds.Biome, [new PackedRegistryEntry(Identifier.Minecraft("badlands"), null)]));
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(RegistryIds.Biome, []));

        Assert.Empty(harness.State.Registries!.Biomes);
    }

    /// <summary>1.20.2 and 1.20.4 send one blob for every registry, and its ids are explicit.</summary>
    [Fact]
    public async Task ConfigurationBlob_NamesIdsByTheirStatedNumber()
    {
        ApplierHarness harness = NewHarness(JavaVersions.V1_20_4);
        await harness.ApplyAsync(new ClientboundConfigRegistryBlobPacket(Blob((7, "mypack:attic"), (2, "minecraft:desert"))));

        Registry<BiomeDefinition> biomes = harness.State.Registries!.Biomes;
        Assert.Equal(new Identifier("mypack", "attic"), biomes[7].Id);
        Assert.Equal(Identifier.Minecraft("desert"), biomes[2].Id);
        Assert.Equal(2, biomes.Count);
    }

    /// <summary>Without a registry the world must not guess. It used to answer plains for id 0 everywhere.</summary>
    [Fact]
    public async Task WithoutARegistry_ABiomeIsUnknown()
    {
        ApplierHarness harness = NewHarness(JavaVersions.V1_21_5);
        await JoinAsync(harness);

        World world = harness.State.World;
        world.LoadColumn(new ChunkPos(0, 0)).SetSection(0, ChunkSection.Filled(0));

        Assert.True(world.GetBiome(new BlockPos(0, world.Dimension.MinY, 0)).IsDefault);
    }

    /// <summary>The live update (<c>/fillbiome</c>) in each of its three framings. It replaces every section of a loaded chunk, skips one that is not loaded, and ignores the spare bytes a server leaves at the end.</summary>
    [Theory]
    [InlineData(762)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(777)]
    public async Task BiomeUpdate_ReplacesTheLoadedChunk(int protocol)
    {
        ApplierHarness harness = await LoadedAsync(protocol);
        World world = harness.State.World;
        int sections = world.Dimension.SectionCount;
        ChunkBiomesUpdated? seen = null;
        harness.Events.Subscribe<ChunkBiomesUpdated>(e => seen = e);

        byte[] buffer = [.. UpdateBuffer(protocol, sections), 0, 0, 0];
        await harness.ApplyAsync(new ClientboundChunksBiomesPacket(
            [new ChunkBiomeEntry(new ChunkPos(0, 0), buffer), new ChunkBiomeEntry(new ChunkPos(9, 9), [1, 2, 3])]));

        int floor = world.Dimension.MinY;
        Assert.Equal(1, BiomeId(world, 0, floor, 0));
        Assert.Equal(2, BiomeId(world, 4, floor, 0));
        Assert.Equal(63, BiomeId(world, 0, floor + 16, 0));
        Assert.Equal(0, BiomeId(world, 15, floor + 31, 15));
        Assert.Equal(5, BiomeId(world, 0, floor + 32, 0));
        Assert.Equal(5, BiomeId(world, 15, world.GetColumn(new ChunkPos(0, 0))!.MaxY - 1, 15));
        Assert.Equal(2, seen!.ChunkCount);
        Assert.Null(world.GetColumn(new ChunkPos(9, 9)));
    }

    /// <summary>A malformed chunk must not leave the ones before it half updated.</summary>
    [Theory]
    [InlineData(767, "truncated")]
    [InlineData(770, "truncated")]
    [InlineData(767, "palette")]
    [InlineData(770, "palette")]
    [InlineData(769, "length")]
    public async Task AMalformedBiomeUpdate_ChangesNothing(int protocol, string fault)
    {
        ApplierHarness harness = await LoadedAsync(protocol);
        World world = harness.State.World;
        world.LoadColumn(new ChunkPos(1, 0)).SetSection(0, ChunkSection.Filled(0, biomeId: 3));
        byte[] good = UpdateBuffer(protocol, world.Dimension.SectionCount);
        byte[] bad = fault switch
        {
            "truncated" => good[..^1],
            // A one-entry palette with a cell that points at entry 1.
            "palette" => protocol >= 770 ? [1, 1, 4, 0, 0, 0, 0, 0, 0, 0, 2] : [1, 1, 4, 1, 0, 0, 0, 0, 0, 0, 0, 2],
            // Two longs where 64 one-bit cells need one. 1.21.2 does not check the count while reading.
            _ => [1, 2, 4, 5, 2, .. new byte[16]],
        };

        await Assert.ThrowsAsync<ProtocolViolationException>(async () => await harness.ApplyAsync(new ClientboundChunksBiomesPacket(
            [new ChunkBiomeEntry(new ChunkPos(0, 0), good), new ChunkBiomeEntry(new ChunkPos(1, 0), bad)])));

        Assert.Equal(3, BiomeId(world, 0, world.Dimension.MinY, 0));
        Assert.Equal(3, BiomeId(world, 16, world.Dimension.MinY, 0));
    }

    private static int BiomeId(World world, int x, int y, int z)
    {
        Assert.True(world.GetColumn(new BlockPos(x, y, z))!.TryGetBiomeId(x, y, z, out int id));
        return id;
    }

    // Section 0 uses a palette, section 1 packs 64 raw ids, and the rest hold one value: all three container forms.
    private static byte[] UpdateBuffer(int protocol, int sections)
    {
        bool prefixed = protocol < 770;
        var buffer = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(buffer);

        w.WriteByte(1);
        w.WriteVarInt(2);
        w.WriteVarInt(1);
        w.WriteVarInt(2);
        if (prefixed)
            w.WriteVarInt(1);

        w.WriteLong(0b10);

        long[] packed = new long[7];
        for (int i = 0; i < 64; i++)
            packed[i / 10] |= (long)(63 - i) << (i % 10 * 6);

        w.WriteByte(6);
        if (prefixed)
            w.WriteVarInt(packed.Length);

        foreach (long word in packed)
            w.WriteLong(word);

        for (int i = 2; i < sections; i++)
        {
            w.WriteByte(0);
            w.WriteVarInt(5);
            if (prefixed)
                w.WriteVarInt(0);

        }

        return buffer.WrittenSpan.ToArray();
    }

    private static async Task<ApplierHarness> LoadedAsync(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        ApplierHarness harness = NewHarness(version!);
        await JoinAsync(harness);
        ChunkColumn column = harness.State.World.LoadColumn(new ChunkPos(0, 0));
        for (int i = 0; i < column.SectionCount; i++)
            column.SetSection(i, ChunkSection.Filled(0, biomeId: 3));

        return harness;
    }

    private static ApplierHarness NewHarness(JavaVersion version) =>
        new(version) { State = { Registries = JavaGameData.Registries(version.Version.Protocol) } };

    private static async Task JoinAsync(ApplierHarness harness)
    {
        var spawn = new CommonPlayerSpawnInfo(
            DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1,
            IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);
        await harness.ApplyAsync(new ClientboundLoginPacket(
            PlayerId: 1, Hardcore: false, Dimensions: [], MaxPlayers: 20,
            ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
            DoLimitedCrafting: false, SpawnInfo: spawn, OnlineMode: false, EnforcesSecureChat: false, Legacy: null));
    }

    private static NbtCompound Blob(params (int Id, string Name)[] entries)
    {
        var values = new NbtList(NbtTagType.Compound);
        foreach ((int id, string name) in entries)
        {
            var record = new NbtCompound();
            record.PutString("name", name);
            record.PutInt("id", id);
            record.Put("element", new NbtCompound());
            values.Add(record);
        }

        var section = new NbtCompound();
        section.PutString("type", "minecraft:worldgen/biome");
        section.Put("value", values);

        var root = new NbtCompound();
        root.Put("minecraft:worldgen/biome", section);
        return root;
    }

    // Runs the recorded join through the real codecs and appliers up to the third chunk frame.
    private static async Task<string> ReplayAsync(int protocol)
    {
        string capture = Path.Combine(FixturePaths.CorpusRoot, $"{protocol}", protocol == 47 ? "login-join.umpkcap" : "chunk-join.umpkcap");
        LoadedCorpus corpus = await CorpusLoader.LoadFileAsync(capture);
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        ProtocolDescriptor descriptor = version!.Protocol;
        ApplierHarness harness = NewHarness(version);
        bool hasConfiguration = descriptor.TryGetRegistry(ProtocolPhase.Configuration, PacketFlow.Clientbound, out _);
        bool loggedIn = false;
        int chunkFrames = 0;
        foreach (RecordedFrame frame in corpus.Frames)
        {
            if (frame.Direction != CorpusDirection.Clientbound)
                continue;

            // Before 1.20.2 the recorder can label the first play frames as login.
            ProtocolPhase phase = CorpusEnumMapping.ToProtocolPhase(frame.Phase);
            if (phase == ProtocolPhase.Login && loggedIn && !hasConfiguration)
                phase = ProtocolPhase.Play;

            if (!descriptor.TryGetRegistry(phase, PacketFlow.Clientbound, out PhaseRegistry registry)
                || !registry.TryGetInbound(frame.WireId, out BoundPacketCodec codec))
                continue;

            loggedIn |= codec.Type.Id == LoginPackets.Clientbound.LoginFinished.Id;
            if (codec.Type.Id.Path is not ("login" or "registry_data" or "level_chunk" or "level_chunk_with_light" or "map_chunk_bulk")
                || phase == ProtocolPhase.Login)
                continue;

            object packet = codec.Decode(frame.Body, new PacketCodecContext(harness.State.Registries!, IConnectionCodecState.Empty));
            await harness.ApplyAsync(packet);
            if (packet is ClientboundLevelChunkPacket or ClientboundMapChunkBulkPacket && ++chunkFrames == 3)
                break;

        }

        World world = harness.State.World;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (ChunkColumn column in world.LoadedColumns)
            for (int y = column.MinY; y < column.MaxY; y += 4)
                for (int z = 0; z < 16; z++)
                    for (int x = 0; x < 16; x++)
                    {
                        RegistryEntry<BiomeDefinition> biome = world.GetBiome(new BlockPos((column.Position.X * 16) + x, y, (column.Position.Z * 16) + z));
                        names.Add(biome.IsDefault ? "?" : biome.Id.Path);
                    }

        return string.Join(',', names);
    }
}
