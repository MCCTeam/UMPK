using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class VanillaInteractionAcceptanceLiveTests
{
    /// <summary>Digs and interacts with ordinary mobs standing around, which is how a real world looks. Only a mob on the view ray may stop a view dig.</summary>
    [NightlyTheory]
    [InlineData("1.8.9", 47)]
    [InlineData("1.12.2", 340)]
    [InlineData("1.16.5", 754)]
    [InlineData("1.20.4", 765)]
    [InlineData("1.21.4", 769)]
    [InlineData("1.21.11", 774)]
    [InlineData("26.1.2", 775)]
    [InlineData("26.2", 776)]
    [InlineData("26.3", 777)]
    [InlineData("26.4", 778)]
    [InlineData("26.4.1", 779)]
    public async Task DiggingAndInteractingWorkAmongOrdinaryMobs(string release, int protocol)
    {
        Assert.True(JavaVersions.TryGetByName(release, out JavaVersion version));
        Assert.Equal(protocol, version.Version.Protocol);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = deadline.Token;
        await using var server = await VanillaInteractionAcceptanceHarness.StartAsync(release, protocol, ct);
        output.WriteLine($"Evidence: {server.DirectoryPath}");
        await using UmpkClient client = new UmpkClientBuilder().UseVersion(version).UseProfile(new GameProfile(Guid.NewGuid(), Username)).UseStaticRegistries(JavaGameData.Registries(protocol)).Build();
        var capture = new Capture(version);
        client.PacketFrameObserved += capture.Observe;
        bool passed = false;
        try
        {
            await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.Port), ct);
            Assert.True(await client.Spawned.WaitAsync(ct));
            await WaitAsync(client, c => c.State.IsLocalChunkLoaded, "initial terrain", ct);
            Vec3d spawn = await client.InvokeAsync(c => c.State.Self.Position, ct);
            int x = (int)Math.Floor(spawn.X), z = (int)Math.Floor(spawn.Z);
            var target = new BlockPos(x + 2, 100, z);
            await server.ConsoleAsync("difficulty easy", ct);
            await server.ConsoleAsync("time set 18000", ct);
            await server.ConsoleAsync(protocol < 774 ? "gamerule doMobSpawning false" : "gamerule minecraft:spawn_mobs false", ct);
            await server.ConsoleAsync($"fill {x - 4} 99 {z - 4} {x + 4} 99 {z + 4} minecraft:stone", ct);
            // Clear well above the platform, or natural sand and gravel fall into a mined cell.
            await server.ConsoleAsync($"fill {x - 4} 100 {z - 4} {x + 4} 140 {z + 4} minecraft:air", ct);
            await server.ConsoleAsync($"tp {Username} {x + 0.5:R} 100 {z + 0.5:R}", ct);
            await server.ConsoleAsync(protocol < 393 ? "kill @e[type=!Player]" : "kill @e[type=!minecraft:player]", ct);
            await server.ConsoleAsync($"gamemode survival {Username}", ct);
            await server.ConsoleAsync($"clear {Username}", ct);
            await server.ConsoleAsync($"give {Username} minecraft:diamond_pickaxe 1", ct);
            await client.Actions.Inventory.SelectHeldSlotAsync(0, ct);
            await WaitAsync(client, c => c.State.Self.GameMode == GameMode.Survival && c.State.Self.OnGround && Math.Abs(c.State.Self.Position.Y - 100) < .01
                && !c.State.Inventory.GetSlot(36).IsEmpty && c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("diamond_pickaxe"), "grounded survival miner", ct);
            capture.Start();

            await Summon("zombie", "Zombie", x + 1.5, z + 2.5);
            await Summon("creeper", "Creeper", x - 2.5, z - 2.5);
            await Summon("mooshroom", "MushroomCow", x + 0.5, z - 2.5);
            if (protocol >= 107)
            {
                await server.ConsoleAsync($"summon minecraft:spider {x + 3.5:R} 100 {z - 2.5:R} {{NoAI:1b,Passengers:[{{id:\"minecraft:skeleton\",NoAI:1b}}]}}", ct);
                await WaitAsync(client, c => c.State.Entities.All.Any(entity => entity.Type.Id == Identifier.Minecraft("skeleton") && entity.Vehicle is not null), "mounted skeleton", ct);
            }

            await SetTarget("stone");
            Assert.Equal(DigOutcome.Broken, await client.Actions.Interaction.DigBlockInViewVerifiedAsync(target, ct: ct));
            await AssertBlockAsync(server, protocol, target, "air", ct);

            await SetTarget("stone");
            await Summon("zombie", "Zombie", x + 1.5, z + 0.5, count: 2);
            int blockedStart = capture.Mark();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Actions.Interaction.DigBlockInViewAsync(target, ct: ct));
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            Assert.DoesNotContain(capture.Since(blockedStart), frame => frame.Packet is ServerboundPlayerActionPacket);
            await AssertBlockAsync(server, protocol, target, "stone", ct);

            await server.ConsoleAsync($"clear {Username}", ct);
            await server.ConsoleAsync($"give {Username} minecraft:bowl 1", ct);
            await WaitAsync(client, c => !c.State.Inventory.GetSlot(36).IsEmpty && c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("bowl"), "held bowl", ct);
            int cow = await client.InvokeAsync(c => c.State.Entities.All.Single(entity => entity.Type.Id == Identifier.Minecraft("mooshroom")).Id, ct);
            await client.Actions.Interaction.InteractEntityAsync(cow, ct: ct);
            await WaitAsync(client, c => c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("mushroom_stew"), "stew from a mooshroom behind the view", ct);

            await server.ConsoleAsync($"clear {Username}", ct);
            await server.ConsoleAsync($"give {Username} minecraft:stone 8", ct);
            await WaitAsync(client, c => !c.State.Inventory.GetSlot(36).IsEmpty && c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("stone"), "held stone", ct);
            // A vanilla client from 26.3 keeps this swing local, so there is nothing to see on the wire.
            Assert.Equal(protocol >= 777 ? 0 : 1, await Place(new BlockPos(x - 1, 100, z + 1), "stone"));
            Assert.Equal(0, await Place(new BlockPos(x + 1, 100, z + 2), "air"));

            await server.ConsoleAsync($"gamemode adventure {Username}", ct);
            await WaitAsync(client, c => c.State.Self.GameMode == GameMode.Adventure, "adventure mode", ct);
            Assert.Equal(DigOutcome.NotBroken, await client.Actions.Interaction.DigBlockVerifiedAsync(target, Direction.West, ct: ct).WaitAsync(TimeSpan.FromSeconds(10), ct));
            await AssertBlockAsync(server, protocol, target, "stone", ct);

            Assert.Equal(ClientStatus.Playing, client.Status);
            await client.DisconnectAsync(ct);
            passed = true;

            async Task Summon(string type, string legacyType, double atX, double atZ, int count = 1)
            {
                await server.ConsoleAsync($"summon {(protocol < 107 ? legacyType : "minecraft:" + type)} {atX:R} 100 {atZ:R} {{NoAI:1b}}", ct);
                await WaitAsync(client, c => c.State.Entities.All.Count(entity => entity.Type.Id == Identifier.Minecraft(type)) >= count, type + " spawn", ct);
            }

            async Task<int> Place(BlockPos cell, string result)
            {
                int start = capture.Mark();
                await client.Actions.Interaction.PlaceBlockAsync(cell.Below(), Direction.Up, new Vec3d(.5, 1, .5), ct: ct);
                await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
                await AssertBlockAsync(server, protocol, cell, result, ct);
                Assert.Contains(capture.Since(start), frame => frame.Packet is ServerboundUseItemOnPacket or ServerboundLegacyBlockPlacePacket);
                return capture.Since(start).Count(frame => frame.Packet is ServerboundSwingPacket);
            }

            async Task SetTarget(string block)
            {
                await server.ConsoleAsync($"setblock {target.X} {target.Y} {target.Z} minecraft:{block}", ct);
                await WaitAsync(client, c => c.State.World.GetBlock(target).Block.Id == Identifier.Minecraft(block), "dig target", ct);
                await client.Actions.Movement.LookAtAsync(target.Center, ct);
            }
        }
        finally
        {
            capture.Stop();
            await server.WriteAsync("populated-capture.json", capture.Frames);
            await server.WriteAsync("result.json", new { passed, release, protocol });
            if (client.Status != ClientStatus.Disconnected)
            {
                using var disconnectDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.DisconnectAsync(disconnectDeadline.Token);
            }
        }
    }
}
