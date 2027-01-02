using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Snapshots;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Against real vanilla servers: every biome of every loaded chunk must equal what the server then saves to disk, and every villager must match what the server's own <c>/data get</c> says.</summary>
/// <remarks>Each leg has its own ports, so several test processes can run legs of this class at once.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed partial class BiomeAndVillagerLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkBiomeTest";
    private const int FirstVillagerDataProtocol = 477;
    private const int FirstNamedBiomeStorageProtocol = 757;
    private const int FirstFillBiomeProtocol = 762;
    private const int FirstRandomZombieVillagerProtocol = 773;
    private const int FirstBlockBiomeProtocol = 778;
    private const int FirstCommandDimensionProtocol = 777;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // More than eight in one section makes the server drop the palette and send raw ids.
    private static readonly string[] FilledBiomes =
    [
        "badlands", "beach", "birch_forest", "dark_forest", "desert", "jungle",
        "mushroom_fields", "ocean", "river", "savanna", "snowy_plains", "taiga",
    ];

    public static IEnumerable<object[]> Versions => LiveMatrix.Legs();

    /// <summary>The Nether and the End have no sky light, which moves the biomes in every chunk through 1.13.2. The End's outer void also has chunks without any section.</summary>
    public static TheoryData<string, int, int> OtherDimensions => new()
    {
        { "1.8", 47, -1 },
        { "1.9", 107, -1 },
        { "1.9", 107, 1 },
        { "1.9.1", 108, -1 },
        { "1.12.2", 340, -1 },
        { "1.12.2", 340, 1 },
        { "1.13", 393, -1 },
        { "1.13.2", 404, 1 },
        { "1.14.4", 498, 1 },
        { "1.15.2", 578, -1 },
        { "1.15.2", 578, 1 },
        { "1.16.1", 736, -1 },
        { "1.16.5", 754, 1 },
        { "1.17.1", 756, 1 },
        { "26.3", 777, -1 },
        { "26.4", 778, -1 },
        { "26.4", 778, 1 },
        { "26.4.1", 779, -1 },
        { "26.4.1", 779, 1 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task Overworld_MatchesTheServer(string versionName, int protocol)
    {
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using LocalServer server = await StartAsync(versionName, protocol, dimension: 0, ct.Token);
        var seen = new List<Dictionary<BlockPos, (int Id, string Name)>>();
        await using (UmpkClient client = await ConnectAsync(server, protocol, ct.Token))
        {
            await WaitForTerrainAsync(client, ct.Token);
            if (protocol >= FirstVillagerDataProtocol)
                await AssertVillagersAsync(server, client, protocol, ct.Token);

            if (protocol >= FirstFillBiomeProtocol)
                await FillBiomesAsync(server, client, protocol, ct.Token);

            seen.Add(await client.InvokeAsync(static c => CollectBiomes(c.State.World), ct.Token));
            await client.DisconnectAsync(CancellationToken.None);
        }

        // A second join receives the filled section inside a chunk frame instead of an update.
        if (protocol >= FirstFillBiomeProtocol)
            await using (UmpkClient client = await ConnectAsync(server, protocol, ct.Token))
            {
                await WaitForTerrainAsync(client, ct.Token);
                seen.Add(await client.InvokeAsync(static c => CollectBiomes(c.State.World), ct.Token));
                await client.DisconnectAsync(CancellationToken.None);
            }

        await AssertSavedAsync(server, protocol, dimension: 0, seen, ct.Token);
    }

    [NightlyTheory]
    [MemberData(nameof(OtherDimensions))]
    public async Task OtherDimension_MatchesTheServer(string versionName, int protocol, int dimension)
    {
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using LocalServer server = await StartAsync(versionName, protocol, dimension, ct.Token);
        Dictionary<BlockPos, (int Id, string Name)> seen;
        await using (UmpkClient client = await ConnectAsync(server, protocol, ct.Token))
        {
            await WaitForTerrainAsync(client, ct.Token);
            if (protocol >= FirstCommandDimensionProtocol)
            {
                World before = client.State.World;
                await server.SendConsoleAsync($"execute in minecraft:{DimensionFolder(dimension)} run tp {Username} {(dimension == 1 ? 100.5 : 8.5)} 80 0.5", ct.Token);
                Assert.True(await WaitUntilAsync(client, () => client.State.HasWorld && !ReferenceEquals(client.State.World, before), ct.Token), Tail(server));
                Assert.Equal(Identifier.Minecraft(DimensionFolder(dimension)), client.State.World.Dimension.DimensionName);
                await WaitForTerrainAsync(client, ct.Token);
            }

            seen = await client.InvokeAsync(static c => CollectBiomes(c.State.World), ct.Token);
            await client.DisconnectAsync(CancellationToken.None);
        }

        await AssertSavedAsync(server, protocol, dimension, [seen], ct.Token);
    }

    private static string DimensionFolder(int dimension) => dimension switch { -1 => "the_nether", 1 => "the_end", _ => "overworld" };

    private async Task AssertSavedAsync(
        LocalServer server, int protocol, int dimension, List<Dictionary<BlockPos, (int Id, string Name)>> seen, CancellationToken ct)
    {
        await server.StopAsync(TimeSpan.FromSeconds(90), ct);
        string world = Path.Combine(server.WorkDirectory, "world");
        string folder = dimension == 0 ? "region" : Path.Combine($"DIM{dimension}", "region");
        string current = Path.Combine(world, "dimensions", "minecraft", DimensionFolder(dimension), "region");
        SavedWorldBiomes saved = SavedWorldBiomes.Read(Directory.Exists(current) ? current : Path.Combine(world, folder));

        foreach (Dictionary<BlockPos, (int Id, string Name)> biomes in seen)
        {
            int wrong = 0;
            string first = string.Empty;
            foreach ((BlockPos pos, (int id, string name)) in biomes)
            {
                string expected = saved.At(pos.X, pos.Y, pos.Z) ?? "not saved";
                string actual = protocol >= FirstNamedBiomeStorageProtocol ? name : id.ToString(CultureInfo.InvariantCulture);
                if (expected != actual && wrong++ == 0)
                    first = $"{pos}: server {expected}, client {actual}";

            }

            int chunks = biomes.Keys.Select(static p => (p.X >> 4, p.Z >> 4)).Distinct().Count();
            output.WriteLine(
                $"[{protocol}/{dimension}] chunks={chunks} positions={biomes.Count} wrong={wrong} " +
                $"biomes={string.Join(',', biomes.Values.Select(static b => b.Name).Distinct().Order(StringComparer.Ordinal))}");
            Assert.True(wrong == 0, $"{wrong} of {biomes.Count} positions differ. First: {first}");
            Assert.DoesNotContain("?", biomes.Values.Select(static b => b.Name));
            Assert.True(chunks >= 80, $"Only {chunks} chunks were compared.");
        }
    }

    private static Dictionary<BlockPos, (int Id, string Name)> CollectBiomes(World world)
    {
        var biomes = new Dictionary<BlockPos, (int, string)>();
        foreach (ChunkColumn column in world.LoadedColumns)
        {
            // With one biome per block, a step of 7 still reaches every height inside a section, and both places that FillBiomesAsync changes.
            bool perBlock = Enumerable.Range(0, column.SectionCount).Any(i => column.GetSection(i)?.HasBlockBiomes == true);
            int step = column.Biomes is null && !perBlock ? 4 : 1;
            for (int y = column.MinY; y < column.MaxY; y += perBlock ? 7 : 4)
                for (int z = 0; z < 16; z += step)
                    for (int x = 0; x < 16; x += step)
                    {
                        var pos = new BlockPos((column.Position.X * 16) + x, y, (column.Position.Z * 16) + z);
                        int id = column.TryGetBiomeId(pos.X, pos.Y, pos.Z, out int known) ? known : -1;
                        RegistryEntry<BiomeDefinition> biome = world.GetBiome(pos);
                        biomes[pos] = (id, biome.IsDefault ? "?" : biome.Id.ToString());
                    }

        }

        return biomes;
    }

    private static async Task FillBiomesAsync(LocalServer server, UmpkClient client, int protocol, CancellationToken ct)
    {
        Vec3d at = client.State.Self.Position;
        int baseX = (int)Math.Floor(at.X) & ~15;
        int baseZ = (int)Math.Floor(at.Z) & ~15;
        World world = client.State.World;
        for (int i = 0; i < FilledBiomes.Length; i++)
        {
            int x = baseX + (i % 4 * 4);
            int z = baseZ + (i / 4 * 4);
            await server.SendConsoleAsync(Invariant($"fillbiome {x} 32 {z} {x + 3} 35 {z + 3} minecraft:{FilledBiomes[i]}"), ct);
        }

        // A whole section of one biome is the single-value form.
        await server.SendConsoleAsync(Invariant($"fillbiome {baseX} 48 {baseZ} {baseX + 15} 63 {baseZ + 15} minecraft:mushroom_fields"), ct);

        // From 26.4 one block can differ from the rest of its 4x4x4 cell.
        var single = new BlockPos(baseX + 5, 41, baseZ + 6);
        if (protocol >= FirstBlockBiomeProtocol)
            await server.SendConsoleAsync(Invariant($"fillbiome {single.X} {single.Y} {single.Z} {single.X} {single.Y} {single.Z} minecraft:cherry_grove"), ct);

        bool Arrived() =>
            world.GetBiome(new BlockPos(baseX + 15, 63, baseZ + 15)).Id == Identifier.Minecraft("mushroom_fields")
            && (protocol < FirstBlockBiomeProtocol || (world.GetBiome(single).Id == Identifier.Minecraft("cherry_grove")
                && world.GetBiome(new BlockPos(single.X + 1, single.Y, single.Z)).Id != Identifier.Minecraft("cherry_grove")))
            && Enumerable.Range(0, FilledBiomes.Length).All(i =>
                world.GetBiome(new BlockPos(baseX + (i % 4 * 4), 32, baseZ + (i / 4 * 4))).Id == Identifier.Minecraft(FilledBiomes[i]));

        Assert.True(await WaitUntilAsync(client, Arrived, ct), $"The biome updates did not arrive.\n{Tail(server)}");
    }

    private async Task AssertVillagersAsync(LocalServer server, UmpkClient client, int protocol, CancellationToken ct)
    {
        Vec3d at = client.State.Self.Position;
        (string Tag, string Entity, string Type, string Profession, int Level)[] summoned =
        [
            ("v1", "villager", "taiga", "librarian", 4),
            ("v2", "villager", "plains", "none", 1),
            ("v3", "villager", "swamp", "nitwit", 1),
            ("v4", "zombie_villager", "desert", "weaponsmith", 2),
            ("v5", "zombie_villager", "plains", "none", 1),
        ];

        for (int i = 0; i < summoned.Length; i++)
        {
            (string tag, string entity, string type, string profession, int level) = summoned[i];
            await server.SendConsoleAsync(
                Invariant($"summon minecraft:{entity} {Spot(i).X} {Spot(i).Y} {Spot(i).Z} ") +
                $"{{Tags:[\"{tag}\"],NoAI:1b,NoGravity:1b,Invulnerable:1b,PersistenceRequired:1b,{Data(type, profession, level)}}}",
                ct);
        }

        // v1 changes after the spawn, so its second value can only come from an update.
        Assert.True(await WaitUntilAsync(client, () => Find(0)?.Villager?.Level == 4, ct), $"No villager arrived.\n{Tail(server)}");
        Assert.Equal(new VillagerSnapshot(Identifier.Minecraft("taiga"), Identifier.Minecraft("librarian"), 4), await client.InvokeAsync(_ => Find(0)!.Villager, ct));
        await server.SendConsoleAsync($"data merge entity @e[tag=v1,limit=1] {{{Data("snow", "farmer", 3)}}}", ct);
        Assert.True(
            await WaitUntilAsync(client, () => Find(0)?.Villager?.Level == 3 && Enumerable.Range(0, summoned.Length).All(i => Find(i) is not null), ct),
            $"The villagers did not all arrive.\n{Tail(server)}");

        for (int i = 0; i < summoned.Length; i++)
        {
            const string marker = "has the following entity data: ";
            int before = server.LogText.Length;
            await server.SendConsoleAsync($"data get entity @e[tag={summoned[i].Tag},limit=1] VillagerData", ct);
            Assert.True(await WaitUntilAsync(client, () => server.LogText.IndexOf(marker, before, StringComparison.Ordinal) >= 0, ct), Tail(server));
            string answer = server.LogText[server.LogText.IndexOf(marker, before, StringComparison.Ordinal)..];
            var expected = new VillagerSnapshot(
                Identifier.Parse(TypeField().Match(answer).Groups[1].Value),
                Identifier.Parse(ProfessionField().Match(answer).Groups[1].Value),
                int.Parse(LevelField().Match(answer).Groups[1].Value, CultureInfo.InvariantCulture));

            int villager = i;
            (VillagerSnapshot? actual, int? index) = await client.InvokeAsync(
                c =>
                {
                    EntitySnapshot found = Find(villager)!;
                    return (found.Villager, c.State.Entities.Get(found.Id)!.Metadata.Entries
                        .Where(static e => e.Value.Kind == MetadataValueKind.VillagerData).Select(static e => (int?)e.Key).FirstOrDefault());
                },
                ct);
            output.WriteLine($"[{protocol}] {summoned[i].Entity} server={expected} client={actual?.ToString() ?? "unknown"} metadataIndex={index?.ToString(CultureInfo.InvariantCulture) ?? "not sent"}");

            // The one case where the client cannot know: a 1.21.9+ server that did not send a zombie villager's data.
            if (actual is null)
                Assert.True(index is null && protocol >= FirstRandomZombieVillagerProtocol && summoned[i].Entity == "zombie_villager");

            else
                Assert.Equal(expected, actual);

        }

        Vec3d Spot(int i) => new(Math.Floor(at.X) + 0.5 + (i * 2) - 4, Math.Floor(at.Y) + 3, Math.Floor(at.Z) + 0.5);

        EntitySnapshot? Find(int i) => client.State.Entities.All
            .Where(e => e.Type.Id == Identifier.Minecraft(summoned[i].Entity)
                && Math.Abs(e.Position.X - Spot(i).X) < 0.1 && Math.Abs(e.Position.Z - Spot(i).Z) < 0.1 && Math.Abs(e.Position.Y - Spot(i).Y) < 0.1)
            .Select(EntitySnapshot.Project).FirstOrDefault();

        static string Data(string type, string profession, int level) => string.Create(
            CultureInfo.InvariantCulture, $"VillagerData:{{type:\"minecraft:{type}\",profession:\"minecraft:{profession}\",level:{level}}}");
    }

    private static Task<LocalServer> StartAsync(string versionName, int protocol, int dimension, CancellationToken ct)
    {
        string source = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        int port = 24_000 + protocol + ((dimension + 1) * 1_000);
        return LocalServer.StartAsync(
            source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, port, port + 4_000,
            directory =>
            {
                File.AppendAllText(Path.Combine(directory, "server.properties"), "\nlevel-seed=umpk\n");
                if (dimension != 0 && protocol < FirstCommandDimensionProtocol)
                    WritePlayer(directory, dimension);

            });
    }

    // Old servers have no command that changes dimension, so the player is saved there before the first boot.
    private static void WritePlayer(string directory, int dimension)
    {
        var position = new NbtList(NbtTagType.Double) { new NbtDouble(dimension == 1 ? 100.5 : 8.5), new NbtDouble(80), new NbtDouble(0.5) };
        var player = new NbtCompound();
        player.Put("Pos", position);
        player.PutInt("Dimension", dimension);
        player.PutInt("playerGameType", 1);
        player.PutFloat("Health", 20);

        var nbt = new ArrayBufferWriter<byte>();
        NbtWriter.Write(nbt, player, NbtWireFormat.JavaNamedRoot);
        string folder = Path.Combine(directory, "world", "playerdata");
        Directory.CreateDirectory(folder);
        using var file = new GZipStream(File.Create(Path.Combine(folder, $"{OfflineId(Username)}.dat")), CompressionLevel.Fastest);
        file.Write(nbt.WrittenSpan);
    }

    // An offline-mode server derives the id from the name: an MD5 (version 3) UUID of "OfflinePlayer:" and the name.
    private static Guid OfflineId(string name)
    {
#pragma warning disable CA5351 // Vanilla's offline id is defined as an MD5 digest.
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
#pragma warning restore CA5351
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash, bigEndian: true);
    }

    private static async Task<UmpkClient> ConnectAsync(LocalServer server, int protocol, CancellationToken ct)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        Exception? last = null;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            UmpkClient client = new UmpkClientBuilder()
                .UseVersion(version!)
                .UseProfile(new GameProfile(OfflineId(Username), Username))
                .UseStaticRegistries(JavaGameData.Registries(protocol))
                .ConfigureFeatures(f => { f.Physics = false; f.Pathfinding = false; })
                .ConfigureOptions(o => o.AutoSendPosition = false)
                .Build();
            try
            {
                await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.ServerPort), ct);
                return client;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                last = ex;
                await client.DisposeAsync();
                await Task.Delay(1_500, ct);
            }
        }

        throw new InvalidOperationException($"Could not connect.\n{Tail(server)}", last);
    }

    // Done when the server has sent its first view and no chunk has arrived for three seconds.
    private static async Task WaitForTerrainAsync(UmpkClient client, CancellationToken ct)
    {
        int last = -1;
        DateTime quietSince = DateTime.UtcNow;
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(120);
        while (DateTime.UtcNow < deadline)
        {
            int loaded = client.State.HasWorld ? client.State.World.LoadedColumns.Count : 0;
            if (loaded != last)
                (last, quietSince) = (loaded, DateTime.UtcNow);

            if (loaded >= 80 && client.State.Self.HasSpawned && DateTime.UtcNow - quietSince > TimeSpan.FromSeconds(3))
                return;

            await Task.Delay(250, ct);
        }

        Assert.Fail($"Only {last} chunks arrived; status {client.Status}.");
    }

    // The condition reads session state, so it runs on the client's own loop.
    private static async Task<bool> WaitUntilAsync(UmpkClient client, Func<bool> condition, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + Patience;
        while (!await client.InvokeAsync(_ => condition(), ct))
        {
            if (DateTime.UtcNow > deadline)
                return false;

            await Task.Delay(100, ct);
        }

        return true;
    }

    private static string Tail(LocalServer server) => server.LogText[^Math.Min(2_000, server.LogText.Length)..];

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    [GeneratedRegex("type: \"([^\"]+)\"")]
    private static partial Regex TypeField();

    [GeneratedRegex("profession: \"([^\"]+)\"")]
    private static partial Regex ProfessionField();

    [GeneratedRegex("level: (\\d+)")]
    private static partial Regex LevelField();
}
