using System.Diagnostics;
using Umpk.Client;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class VanillaInteractionAcceptanceLiveTests
{
    // Fluids and portals change the cells of the other probes. Piston extensions exist only while a piston moves.
    private static readonly HashSet<string> s_unstableSupports = ["air", "cave_air", "void_air", "water", "flowing_water", "lava", "flowing_lava", "bubble_column", "fire", "soul_fire",
        "portal", "nether_portal", "end_portal", "end_gateway", "moving_piston", "piston_extension"];
    // These items place a block with another name.
    private static readonly HashSet<string> s_blockItemAliases = ["redstone", "string", "wheat_seeds", "beetroot_seeds", "melon_seeds", "pumpkin_seeds", "torchflower_seeds", "pitcher_pod", "carrot", "potato", "cocoa_beans",
        "sweet_berries", "glow_berries", "sign", "bed", "skull", "banner", "reeds", "repeater", "comparator", "cake", "brewing_stand", "cauldron", "flower_pot", "nether_wart", "wooden_door", "iron_door", "spruce_door", "birch_door", "jungle_door", "acacia_door", "dark_oak_door"];

    private static readonly string[] s_stackingItems = ["candle", "white_candle", "sea_pickle", "turtle_egg", "snow", "leaf_litter", "pink_petals", "wildflowers", "torch", "cobweb"];
    private static readonly string[] s_soilItems = ["oak_sapling", "sapling", "poppy", "red_flower", "tall_grass", "sunflower", "double_plant", "dead_bush", "deadbush", "wheat_seeds", "melon_seeds", "nether_wart", "brown_mushroom", "cactus", "sugar_cane", "reeds",
        "bamboo", "sweet_berries", "crimson_fungus", "crimson_roots", "warped_fungus", "nether_sprouts", "wither_rose", "azalea", "mangrove_propagule", "pitcher_pod", "torchflower_seeds", "chorus_flower", "short_dry_grass", "firefly_bush", "pink_petals", "leaf_litter", "cactus_flower"];
    private static readonly HashSet<string> s_soils = ["stone", "grass", "grass_block", "dirt", "coarse_dirt", "rooted_dirt", "podzol", "mycelium", "farmland", "dirt_path", "grass_path", "mud", "muddy_mangrove_roots", "moss_block", "pale_moss_block", "clay", "sand", "red_sand",
        "suspicious_sand", "gravel", "soul_sand", "soul_soil", "netherrack", "crimson_nylium", "warped_nylium", "end_stone", "chorus_plant", "terracotta", "hardened_clay", "stained_hardened_clay", "cactus", "bamboo", "obsidian", "oak_leaves", "snow_block"];

    private sealed record PlacementProbe(string Phase, string Item, string Support, Direction Face);
    private sealed record PlacementOutcome(PlacementProbe Probe, string Clicked, bool Sent, bool Swing, bool Placed, string Destination);

    /// <summary>The parts use separate servers and do not depend on each other.</summary>
    public static IEnumerable<object[]> PlacementMatrixRows() => Releases().SelectMany(row => new[] { "items", "supports-a", "supports-b", "supports-c", "supports-d", "soils" }.Select(part => (object[])[row[0], row[1], part]));

    /// <summary>Uses every block item on stone and uses support-dependent items on every block. The server decides whether each block was placed, and a swing must never appear without a placed block.</summary>
    [NightlyTheory]
    [MemberData(nameof(PlacementMatrixRows))]
    public async Task PlacementSwingsMatchTheBlocksThatTheServerPlaces(string release, int protocol, string part)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion version));
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        CancellationToken ct = deadline.Token;
        await using var server = await VanillaInteractionAcceptanceHarness.StartAsync(release, protocol, ct);
        output.WriteLine($"Evidence: {server.DirectoryPath}");
        RegistryAccess registries = JavaGameData.Registries(protocol);
        await using UmpkClient client = new UmpkClientBuilder().UseVersion(version).UseProfile(new GameProfile(Guid.NewGuid(), Username)).UseStaticRegistries(registries).Build();
        var gate = new Lock();
        List<object> frames = [];
        string disconnect = string.Empty;
        client.StatusChanged += (_, change) => disconnect = change.Disconnect is { } info ? $"({info.Reason}: {info.Fault})" : disconnect;
        client.PacketFrameObserved += observation =>
        {
            if (observation.Phase == ProtocolPhase.Play && observation.DecodedPacket is ServerboundUseItemOnPacket or ServerboundLegacyBlockPlacePacket or ServerboundSwingPacket or ClientboundBlockUpdatePacket)
                lock (gate)
                    frames.Add(observation.DecodedPacket);
        };
        await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.Port), ct);
        Assert.True(await client.Spawned.WaitAsync(ct));
        await WaitAsync(client, c => c.State.IsLocalChunkLoaded, "initial terrain", ct);
        Vec3d spawn = await client.InvokeAsync(c => c.State.Self.Position, ct);
        // All cells share one chunk section, so one server tick sends them together.
        int x = ((int)Math.Floor(spawn.X) & ~15) + 8, z = ((int)Math.Floor(spawn.Z) & ~15) + 8;
        var marker = new BlockPos(x, 105, z);
        string kill = protocol < 393 ? "kill @e[type=!Player]" : "kill @e[type=!minecraft:player]";
        await server.ConsoleAsync("difficulty peaceful", ct);
        foreach ((string legacy, string modern) in new[] { ("doMobSpawning", "spawn_mobs"), ("doTileDrops", "block_drops"), ("doEntityDrops", "entity_drops"), ("doMobLoot", "mob_drops") })
            await server.ConsoleAsync(protocol < 774 ? $"gamerule {legacy} false" : $"gamerule minecraft:{modern} false", ct);
        await server.ConsoleAsync($"fill {x - 7} 99 {z - 7} {x + 7} 99 {z + 7} minecraft:stone", ct);
        await server.ConsoleAsync($"fill {x - 7} 100 {z - 7} {x + 7} 140 {z + 7} minecraft:air", ct);
        await server.ConsoleAsync($"gamemode creative {Username}", ct);
        await server.ConsoleAsync($"tp {Username} {x + 0.5:R} 100 {z + 0.5:R} 0 0", ct);
        await server.ConsoleAsync(kill, ct);
        if (protocol >= 765)
            await server.ConsoleAsync("tick rate 60", ct);
        await WaitAsync(client, c => c.State.Self.GameMode == GameMode.Creative && c.State.Self.OnGround && Math.Abs(c.State.Self.Position.Y - 100) < 0.01
            && Math.Abs(c.State.Self.Position.X - (x + 0.5)) < 0.01 && c.State.World.GetBlock(marker.Offset(Direction.West)).IsAir, "creative platform", ct);
        await Task.Delay(TimeSpan.FromSeconds(1), ct);

        (int X, int Z)[] columns = [(-3, -3), (-3, 0), (-3, 3), (0, -3), (0, 3), (3, -3), (3, 0), (3, 3)];
        BlockPos[] upper = [.. columns.Select(c => new BlockPos(x + c.X, 103, z + c.Z))];
        BlockPos[] lower = [.. columns.Select(c => new BlockPos(x + c.X, 99, z + c.Z))];
        Direction[] horizontal = [Direction.South, Direction.East, Direction.North, Direction.West];
        string[] items = [.. registries.Items.Select(entry => entry.Id.Path).Where(path => path != "air" && (registries.Blocks.TryGet(Identifier.Minecraft(path), out _) || s_blockItemAliases.Contains(path)))];
        string[] supports = [.. registries.Blocks.Select(entry => entry.Id.Path).Where(path => !s_unstableSupports.Contains(path))];
        List<PlacementOutcome> outcomes = [];
        var clock = Stopwatch.StartNew();
        int batch = 0, unusable = 0;
        if (part == "items")
        {
            await RunAsync([.. items.Select(item => new PlacementProbe("item", item, "stone", Direction.Up))]);
            await RunAsync([.. items.Select((item, index) => new PlacementProbe("item", item, "stone", horizontal[index % 4]))]);
            await RunAsync([.. items.Select(item => new PlacementProbe("item", item, "stone", Direction.Down))]);
            // A second use of these items adds a piece to the clicked block or fails, but never makes a block above it.
            foreach (Direction face in new[] { Direction.Up, Direction.East })
                await RunAsync([.. s_stackingItems.Where(items.Contains).Select(item => new PlacementProbe("stack", item, item, face))]);
        }
        else
        {
            // A sneaking player with a held item does not activate the clicked block.
            await client.Actions.Movement.SetSneakingAsync(true, ct);
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            bool flat = protocol < 393;
            (string Item, Direction? Face)[] probes = part switch
            {
                "supports-a" => [("torch", Direction.Up), ("lever", Direction.Up), ("rail", Direction.Up), (protocol < 477 ? "sign" : "oak_sign", Direction.Up)],
                "supports-b" => [(flat ? "carpet" : "white_carpet", Direction.Up), ("stone_pressure_plate", Direction.Up), ("redstone", Direction.Up), ("ladder", null)],
                "supports-c" => [(flat ? "snow_layer" : "snow", Direction.Up), (flat ? "wooden_door" : "oak_door", Direction.Up), ("repeater", Direction.Up), ("tripwire_hook", null)],
                "supports-d" => [("cake", Direction.Up), ("lantern", Direction.Down), ("bell", Direction.Down), ("oak_hanging_sign", Direction.Down), ("candle", Direction.Up), ("stone_button", Direction.Down), (flat ? "sign" : protocol < 477 ? "sign" : "oak_sign", null)],
                _ => [.. s_soilItems.Select(item => (item, (Direction?)Direction.Up))],
            };
            string[] clickedBlocks = part == "soils" ? [.. supports.Where(path => s_soils.Contains(path) || path.EndsWith("_terracotta", StringComparison.Ordinal))] : supports;
            foreach ((string item, Direction? face) in probes.Where(probe => registries.Items.TryGet(Identifier.Minecraft(probe.Item), out _)))
                await RunAsync([.. clickedBlocks.Select((support, index) => new PlacementProbe(part, item, support, face ?? horizontal[index % 4]))]);
        }

        PlacementOutcome[] wrong = [.. outcomes.Where(row => row.Swing && !row.Placed)];
        PlacementOutcome[] missing = [.. outcomes.Where(row => !row.Swing && row.Placed)];
        await server.WriteAsync("placement-matrix.json", new
        {
            release,
            protocol,
            part,
            probes = outcomes.Count,
            unusable,
            placed = outcomes.Count(row => row.Placed),
            swings = outcomes.Count(row => row.Swing),
            seconds = clock.Elapsed.TotalSeconds,
            wrong,
            missing,
        });
        output.WriteLine($"{release} {part}: {outcomes.Count} probes, {unusable} unusable, {outcomes.Count(row => row.Placed)} placed, {missing.Length} without a swing, {wrong.Length} wrong swings, {clock.Elapsed.TotalSeconds:F0} s");
        // Servers from protocol 777 animate a placement themselves, so its clients send no swing.
        if (part == "items" && protocol < 777)
            Assert.True(missing.Length * 50 < outcomes.Count(row => row.Placed), "Too many placed items without a swing: " + string.Join(", ", missing.Take(40)));
        Assert.True(wrong.Length == 0, "Swing without a placed block: " + string.Join(", ", wrong.Take(40)));

        async Task RunAsync(PlacementProbe[] probes)
        {
            // Lower cells are part of the platform and accept only their upper face.
            bool up = probes[0].Face == Direction.Up;
            // Probes of one item share a hotbar slot, so both layers fit in one batch.
            bool oneItem = probes.All(probe => probe.Item == probes[0].Item);
            foreach (PlacementProbe[] group in probes.Chunk(up && oneItem ? 16 : 8))
            {
                BlockPos[] cells = up && oneItem ? [.. upper, .. lower] : up && batch % 2 == 1 ? lower : upper;
                string mark = batch++ % 2 == 0 ? "dirt" : "stone";
                List<string> commands = [$"fill {x - 5} 100 {z - 5} {x + 5} 106 {z + 5} minecraft:air", $"fill {x - 5} 99 {z - 5} {x + 5} 99 {z + 5} minecraft:stone"];
                for (int i = 0; i < group.Length; i++)
                {
                    if (up && cells[i].Y == upper[0].Y)
                        commands.Add($"setblock {cells[i].X} {cells[i].Y - 1} {cells[i].Z} minecraft:stone");
                    commands.Add($"setblock {cells[i].X} {cells[i].Y} {cells[i].Z} minecraft:{group[i].Support}");
                    if (!oneItem || i == 0)
                        await client.Actions.Inventory.CreativeSetSlotAsync(36 + i, new ItemStack(registries.Items[Identifier.Minecraft(group[i].Item)], 1), ct);
                }
                // A falling block of an earlier probe would obstruct the next one.
                commands.Add(kill);
                commands.Add($"setblock {marker.X} {marker.Y} {marker.Z} minecraft:{mark}");
                await server.QueueConsoleAsync(commands);
                await PollAsync(() => client.InvokeAsync(c => c.State.World.GetBlock(marker).Block.Id.Path == mark && !c.State.Entities.All.Any(entity => Math.Abs(entity.Position.X - x) < 9 && Math.Abs(entity.Position.Z - z) < 9 && entity.Position.Y > 90), ct), $"reset of batch {batch}");
                BlockState[] before = await client.InvokeAsync(c => cells.Select(cell => c.State.World.GetBlock(cell)).ToArray(), ct);
                lock (gate)
                    frames.Clear();
                List<Task> uses = [];
                for (int i = 0; i < group.Length; i++)
                {
                    await client.Actions.Inventory.SelectHeldSlotAsync(oneItem ? 0 : i, ct);
                    Vec3d cursor = group[i].Face switch
                    {
                        Direction.Up => new(0.5, 1, 0.5),
                        Direction.Down => new(0.5, 0, 0.5),
                        Direction.South => new(0.5, 0.5, 1),
                        Direction.North => new(0.5, 0.5, 0),
                        Direction.East => new(1, 0.5, 0.5),
                        _ => new(0, 0.5, 0.5),
                    };
                    uses.Add(client.Actions.Interaction.PlaceBlockAsync(cells[i], group[i].Face, cursor, ct: ct));
                }
                await Task.WhenAll(uses);
                // Every accepted use makes the server send the clicked cell and the adjacent cell again.
                await PollAsync(() => Task.FromResult(Snapshot().Where(IsUse).All(use => Updated(UsePosition(use), group))), $"results of batch {batch}: {string.Join(", ", group.Select(probe => $"{probe.Item} on {probe.Support}"))}");
                object[] observed = Snapshot();
                for (int i = 0; i < group.Length; i++)
                {
                    BlockPos destination = cells[i].Offset(group[i].Face);
                    int use = Array.FindIndex(observed, frame => IsUse(frame) && UsePosition(frame) == cells[i]);
                    int next = Array.FindIndex(observed, use + 1, IsUse);
                    bool swing = use >= 0 && observed.Skip(use + 1).Take((next < 0 ? observed.Length : next) - use - 1).Any(frame => frame is ServerboundSwingPacket);
                    BlockState clicked = Last(observed, cells[i], before[i]), placed = Last(observed, destination, default);
                    // A client cannot click air. A support that breaks below the new block also breaks that block, so the final cells do not show the placement.
                    if (before[i].IsAir || clicked.IsAir || clicked.Block.Id.Path == "water")
                    {
                        unusable++;
                        continue;
                    }
                    // A replaceable support becomes the placed block, and an equal block can gain a layer or a piece. Farmland and paths only turn to dirt below a block.
                    bool replaced = clicked.Block.Id != before[i].Block.Id ? clicked.Block.Id.Path != "dirt" : clicked.Block.Id.Path == group[i].Item && clicked.StateId != before[i].StateId;
                    outcomes.Add(new PlacementOutcome(group[i], before[i].ToString(), use >= 0, swing, replaced || placed.IsValid && !placed.IsAir, placed.IsValid ? placed.ToString() : "none"));
                }

                bool Updated(BlockPos clicked, PlacementProbe[] current)
                {
                    BlockPos destination = clicked.Offset(current[Array.IndexOf(cells, clicked)].Face);
                    object[] snapshot = Snapshot();
                    return snapshot.Any(frame => frame is ClientboundBlockUpdatePacket update && update.Position == clicked) && snapshot.Any(frame => frame is ClientboundBlockUpdatePacket update && update.Position == destination);
                }
            }
        }

        object[] Snapshot() { lock (gate) return [.. frames]; }

        BlockState Last(object[] observed, BlockPos cell, BlockState fallback)
            => observed.OfType<ClientboundBlockUpdatePacket>().LastOrDefault(update => update.Position == cell) is { } last ? new BlockState(client.State.World.BlockData, last.BlockStateId) : fallback;

        static bool IsUse(object frame) => frame is ServerboundUseItemOnPacket or ServerboundLegacyBlockPlacePacket;

        static BlockPos UsePosition(object frame) => frame is ServerboundUseItemOnPacket use ? use.Position : ((ServerboundLegacyBlockPlacePacket)frame).Position;

        async Task PollAsync(Func<Task<bool>> condition, string description)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(20));
            while (!await condition())
            {
                Assert.False(wait.IsCancellationRequested, $"Timed out waiting for {description}. Client {client.Status} {disconnect}, entities {client.State.Entities.All.Count()}, marker {client.State.World.GetBlock(marker)}, frames {string.Join(" ", Snapshot().Select(frame => frame is ClientboundBlockUpdatePacket update ? $"update{update.Position}" : IsUse(frame) ? $"use{UsePosition(frame)}" : "swing"))}");
                await Task.Delay(4, ct);
            }
        }
    }
}
