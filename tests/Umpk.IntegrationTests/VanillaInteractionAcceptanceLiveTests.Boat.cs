using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class VanillaInteractionAcceptanceLiveTests
{
    [NightlyFact]
    public Task DryUncontrolledBoat770UsesReceivedCurrentBodyForPlacementAndViewMining()
        => DryUncontrolledBoatLiveAsync("1.21.5", 770);

    [NightlyFact]
    public Task DryUncontrolledBoat771UsesReceivedCurrentBodyForPlacementAndViewMining()
        => DryUncontrolledBoatLiveAsync("1.21.6", 771);

    private async Task DryUncontrolledBoatLiveAsync(string release, int protocol)
    {
        Assert.True(protocol is 770 or 771);
        Assert.True(JavaVersions.TryGetByName(release, out JavaVersion version));
        Assert.Equal(protocol, version.Version.Protocol);
        Type profile = typeof(UmpkClient).Assembly.GetType("Umpk.Client.Internal.BoatMotionProfile", throwOnError: true)!;
        MethodInfo supports = profile.GetMethod("Supports", BindingFlags.Static | BindingFlags.Public, null, [typeof(int)], null)!;
        Assert.True((bool)supports.Invoke(null, [protocol])!, "The exact producer must have its reviewed connected boat owner before a native server is started.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = deadline.Token;
        const string flat = """{"layers":[{"height":164,"block":"minecraft:stone"}],"biome":"minecraft:the_void","features":false,"lakes":false,"structure_overrides":[]}""";
        await using var server = await VanillaInteractionAcceptanceHarness.StartAsync(release, protocol, ct, viewDistance: 2, flatWorldSettings: flat);
        output.WriteLine($"Boat evidence: {server.DirectoryPath}");
        var ticks = new MotionTickSource();
        await using UmpkClient client = MotionClient(version, Username, ticks);
        var capture = new Capture(version);
        client.PacketFrameObserved += capture.Observe;
        capture.Start();
        var observations = new List<object>();
        var publicActions = new List<object>();
        var markers = new List<string>();
        string tag = "umpk_boat_" + Guid.NewGuid().ToString("N");
        string selector = "@e[tag=" + tag + ",limit=1]";
        int? actorId = null;
        string currentType = string.Empty;
        bool passed = false;
        BlockPos support = new(1, 99, 1), destination = support.Above();
        Vec3d self = new(1.5, 100, 4.5), near = new(1.5, 100, 1.5), far = new(8.5, 100, 1.5), cursor = new(.5, 1, .5);
        try
        {
            await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.Port), ct);
            await DriveUntilAsync(client, ticks, c => c.State.Self.HasSpawned && c.State.IsLocalChunkLoaded, "boat native spawn and terrain", ct);
            Assert.True(client.State.Features.Physics && client.State.Features.Terrain && client.State.Features.Entities);
            foreach (string rule in new[] { "doMobSpawning", "doMobLoot", "doTileDrops", "doEntityDrops" })
            {
                await server.ConsoleAsync($"gamerule {rule} false", ct);
                Assert.Equal($"Gamerule {rule} is currently set to: false", await server.CommandAsync($"gamerule {rule}", ct));
            }
            await server.ConsoleAsync("difficulty peaceful", ct);
            await server.ConsoleAsync("fill -4 99 -4 12 99 8 minecraft:stone", ct);
            await server.ConsoleAsync("fill -4 100 -4 12 104 8 minecraft:air", ct);
            await server.ConsoleAsync("tp " + Username + " 1.5 100 4.5 180 30", ct);
            await DriveUntilAsync(client, ticks, c => c.State.Self.OnGround && Near(c.State.Self.Position, self), "boat grounded real self body", ct);
            await ResetCells();
            Assert.Equal(-64, await client.InvokeAsync(c => c.State.World.Dimension.MinY, ct));
            Assert.Equal("Test passed", await server.CommandAsync("execute if biome 1 100 1 minecraft:the_void", ct));
            Assert.Equal("Test passed", await server.CommandAsync("execute if block 1 -64 1 minecraft:stone", ct));
            Assert.Equal("Test passed", await server.CommandAsync("execute if block 1 99 1 minecraft:stone", ct));
            Assert.Equal("Test passed", await server.CommandAsync("execute if block 1 100 1 minecraft:air", ct));
            Assert.Contains(capture.Frames, frame => frame.Packet is ClientboundLevelChunkPacket { ChunkX: 0, ChunkZ: 0, FullChunk: true });
            await ClearNativeNonPlayerContextAsync(server, client, ct);
            string sourcePath = Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.IntegrationTests", "VanillaInteractionAcceptanceLiveTests.Boat.cs");
            await server.WriteAsync("boat-source.json", new { sourceSha256 = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(sourcePath, ct))), release, protocol, flat, minY = -64, floorY = 99, physics = true, existingSessionTickOwner = nameof(MotionTickSource), freshActorDefaultGravity = "NoGravity omitted in native save when false; absence is asserted", originalClient28 = "Retained different-origin evidence; no original client JVM is run by this test" });
            foreach (string type in new[] { "acacia_boat", "acacia_chest_boat", "bamboo_raft", "bamboo_chest_raft" })
            {
                await ResetCells();
                await PrepareInventory();
                await Spawn(type, far);
                await Place(type + "-far", "Success", "Packet", true);
                await RemoveActor();

                await ResetCells();
                await PrepareInventory();
                await Spawn(type, near);
                await Place(type + "-near", "Fail", "None", false);
                await RemoveActor();

                await ResetCells();
                await PrepareInventory();
                await Spawn(type, near);
                await RemoveActor();
                await Place(type + "-removed", "Success", "Packet", true);
            }
            await ResetCells();
            await PrepareInventory();
            await Spawn("acacia_boat", far);
            int movingId = actorId!.Value;
            int movementMark = capture.Mark();
            await server.ConsoleAsync($"tp {selector} 1.5 100 1.5", ct);
            await MotionWaitAsync(() => capture.Since(movementMark).Any(frame => IsPositionFrame(frame, movingId)), "actual native boat movement frame before controlled ticks", ct);
            await ServerPositionNearAsync(server, selector, near, .01, ct);
            Assert.Equal(far, await client.InvokeAsync(c => c.State.Entities.Get(movingId)!.Position, ct));
            string movementMarker = "boat-movement-" + Guid.NewGuid().ToString("N");
            markers.Add(movementMarker);
            await server.ConsoleAsync("tellraw " + Username + " {\"text\":\"" + movementMarker + "\"}", ct);
            await MotionWaitAsync(() => capture.Frames.Any(frame => SlabMarkerMatches(frame.Packet, movementMarker)), "native ordered boat movement marker", ct);
            CapturedFrame[] beforeTickPackets = capture.Since(movementMark).Where(frame => IsPositionFrame(frame, movingId) || frame.Packet is ClientboundMoveEntityRotPacket rot && rot.EntityId == movingId || frame.Packet is ClientboundSetEntityMotionPacket velocity && velocity.EntityId == movingId).ToArray();
            // Native server is already near; the client still has the genuine far current body until its existing tick owner advances.
            await Place("moving-pre-tick-current-far-native-near", "Success", "Packet", false, recordScene: false);
            var phases = new List<object>();
            // The placement above waits for real inventory packets, and the server's periodic position refresh can arrive meanwhile. Only an update during the three ticks could change what they measure.
            int controlledMark = capture.Mark();
            try
            {
                for (int phase = 0; phase < 3; phase++)
                {
                    await ticks.FireAsync(ct);
                    BoatLiveBody snapshot = await client.InvokeAsync(c => ReadBoatLiveBody(c, movingId, protocol), ct);
                    phases.Add(new { phase, capturedFrames = capture.Mark(), snapshot });
                    Assert.True(snapshot.Body.Known);
                }
            }
            finally
            {
                await server.WriteAsync("boat-controlled-ticks.json", new { controlledMark, phases });
            }
            Assert.True(Near(await client.InvokeAsync(c => c.State.Entities.Get(movingId)!.Position, ct), near));
            AssertNoRetarget(capture.Since(controlledMark), movingId, "boat controlled three-tick window");
            await Place("moving-post-three-ticks-near", "Fail", "None", false, recordScene: false);
            await server.ConsoleAsync($"gamemode creative {Username}", ct);
            await server.ConsoleAsync($"clear {Username}", ct);
            await MotionWaitAsync(client, c => c.State.Self.GameMode == GameMode.Creative && c.State.Self.InstantBuild && c.State.Inventory.GetSlot(36).IsEmpty, "native creative AIR-hand mining control", ct);
            await client.Actions.Movement.LookAtAsync(new Vec3d(1.5, 100, 1.5), ct);
            int blockedMineMark = capture.Mark();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Actions.Interaction.DigBlockInViewAsync(support, ct: ct));
            await MotionTailAsync(capture, server, null, ct);
            Assert.DoesNotContain(capture.Since(blockedMineMark), frame => IsMiningOrAnimation(frame) || frame.Packet is ServerboundInteractPacket);
            publicActions.Add(new { Name = "near-boat-blocked-initial-view-mining", expected = "caller cancellation before action", actionPackets = 0 });
            await AssertBlockAsync(server, protocol, support, "stone", ct);
            await RemoveActor();
            int clearMineMark = capture.Mark();
            using var miningLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task mining = client.Actions.Interaction.DigBlockInViewAsync(support, ct: miningLifetime.Token);
            try
            {
                await ticks.FireAsync(ct);
                await mining.WaitAsync(ct);
            }
            finally
            {
                if (!mining.IsCompleted)
                    miningLifetime.Cancel();
                try
                {
                    await mining;
                }
                catch (OperationCanceledException) when (miningLifetime.IsCancellationRequested)
                {
                    // Explicitly observe the owned mining task after deadline or failure cleanup.
                }
            }
            await MotionWaitAsync(client, c => c.State.World.GetBlock(support).IsAir, "native creative view-mining block update", ct);
            await MotionTailAsync(capture, server, clearMineMark, ct);
            CapturedFrame[] miningActions = capture.Since(clearMineMark).Where(IsMiningOrAnimation).ToArray();
            Assert.Equal(2, miningActions.Length);
            ServerboundPlayerActionPacket start = Assert.IsType<ServerboundPlayerActionPacket>(miningActions[0].Packet);
            Assert.Equal(0, start.Action);
            Assert.Equal(support, start.Position);
            Assert.Equal((byte)Direction.Up, start.Direction);
            Assert.Single(capture.Since(clearMineMark), frame => frame.Packet is ClientboundBlockChangedAckPacket ack && ack.Sequence == start.Sequence);
            Assert.Equal(0, Assert.IsType<ServerboundSwingPacket>(miningActions[1].Packet).Hand);
            await AssertBlockAsync(server, protocol, support, "air", ct);
            publicActions.Add(new { Name = "removed-boat-allows-creative-initial-view-mining", nativeBlock = "air", actionPackets = 2, actions = miningActions.Select(frame => new { frame.WireId, frame.Milliseconds, packet = frame.Packet!.GetType().Name, payload = Convert.ToHexStringLower(frame.Payload) }) });
            observations.Add(new { Name = "moving-current-box-and-initial-view-mining", Type = "acacia_boat", phases, nativeNear = near, blockedMiningCanceledBeforePackets = true, unblockedCreativeMining = "one START then one packet SWING; native blockAIR", nativeMotionReplayStatus = "REQUIRED external original-method comparison of every captured position frame; this C# result alone is not original-client execution" });
            await server.WriteAsync("boat-moving-replay-request.json", new { release, protocol, initialPosition = far, targetNativePosition = near, ticks = 3, positionFrames = beforeTickPackets.Select(frame => new { frame.WireId, payload = Convert.ToHexStringLower(frame.Payload), frame.Milliseconds }), phases, noPositionFramesNormalized = true, retainedNative28IsSeparateOrigin = true, status = "NOT EXECUTED external native-method replay" });

            await ResetCells();
            await PrepareInventory();
            await Spawn("bamboo_raft", far);
            int contextId = actorId!.Value;
            await server.ConsoleAsync("setblock 11 100 1 minecraft:glass", ct);
            await MotionWaitAsync(client, c => c.State.World.GetBlock(new BlockPos(11, 100, 1)).Block.Id == Identifier.Minecraft("glass"), "genuine non-neutral received terrain", ct);
            await ticks.FireAsync(ct);
            Assert.False((await client.InvokeAsync(c => ReadSlabBody(c, contextId, protocol), ct)).Known);
            await Place("glass-context-loss-unknown-forwarding", "Unknown", "None", true, recordScene: false);
            observations.Add(new { Name = "non-neutral-terrain-context-loss", Type = "bamboo_raft", trigger = "native GLASS block, no fabricated entity metadata", expected = "explicit Unknown, USE only; independent native placementSuccess/31", nativeResultIsNotVanillaClientPredictionParity = true });
            await RemoveActor();

            await ResetCells();
            await PrepareInventory();
            await Spawn("acacia_chest_boat", near);
            int unloadId = actorId!.Value;
            Entity original = await client.InvokeAsync(c => c.State.Entities.Get(unloadId)!, ct);
            int unloadMark = capture.Mark();
            // Keep only the native origin chunk alive while this observer genuinely leaves its view; no actor flag or motion is changed.
            await server.ConsoleAsync("forceload add 0 0", ct);
            await server.ConsoleAsync("tp " + Username + " 257.5 100 4.5", ct);
            await DriveUntilAsync(client, ticks, c => c.State.IsLocalChunkLoaded && c.State.Self.OnGround && Near(c.State.Self.Position, new Vec3d(257.5, 100, 4.5)) && c.State.Entities.Get(unloadId) is null, "native terrain/context departure", ct);
            Assert.Contains(capture.Since(unloadMark), frame => frame.Packet is ClientboundForgetLevelChunkPacket forget && forget.Chunk == new ChunkPos(0, 0));
            Assert.Contains(capture.Since(unloadMark), frame => frame.Packet is ClientboundRemoveEntitiesPacket remove && remove.EntityIds.Contains(unloadId));
            await ServerPositionNearAsync(server, selector, near, .01, ct);
            await server.ConsoleAsync("tp " + Username + " 1.5 100 4.5", ct);
            await DriveUntilAsync(client, ticks, c => c.State.IsLocalChunkLoaded && c.State.Self.OnGround && Near(c.State.Self.Position, self) && c.State.Entities.Get(unloadId) is { } actor && !ReferenceEquals(actor, original) && ReadSlabBody(c, unloadId, protocol).Known, "fresh actual boat retracking after native chunk reload", ct);
            await Place("unload-and-native-retrack-near", "Fail", "None", false, recordScene: false);
            observations.Add(new { Name = "terrain-unload-and-native-retrack", Type = "acacia_chest_boat", actualForgetAndRemoval = true, freshReceivedEntityObject = true, sameNativeActorRemainedAt = near, noActionInUnloadedOrOutOfReachWorld = true });
            await RemoveActor();
            await server.ConsoleAsync("forceload remove 0 0", ct);
            Assert.Equal(15, observations.Count);
            Assert.Equal(18, publicActions.Count);
            Assert.Equal(16, capture.Frames.Count(frame => frame.Flow == PacketFlow.Serverbound && frame.Packet is ServerboundUseItemOnPacket));
            Assert.Equal(10, capture.Frames.Count(frame => frame.Flow == PacketFlow.Serverbound && frame.Packet is ServerboundSwingPacket));
            Assert.Equal(0, Assert.IsType<ServerboundPlayerActionPacket>(Assert.Single(capture.Frames, frame => frame.Flow == PacketFlow.Serverbound && frame.Packet is ServerboundPlayerActionPacket).Packet).Action);
            Assert.DoesNotContain(capture.Frames, frame => frame.Flow == PacketFlow.Serverbound && frame.Packet is ServerboundInteractPacket);
            await ClearNativeNonPlayerContextAsync(server, client, ct);
            RegistryAccess registries = client.State.Registries!;
            await client.DisconnectAsync(ct);
            await MotionWaitAsync(() => server.ServerLog.Contains(Username + " lost connection", StringComparison.Ordinal), "native boat observer peer EOF", ct);
            int actionsReplay = capture.AssertRoundTrips(registries);
            int motionReplay = AssertMotionRoundTrips(version, capture.Frames, registries);
            int supplementReplay = ReplaySlabSupplement(capture.Frames, markers, version, registries);
            int inventoryReplay = ReplayAdventureFrames(capture.Frames, [], version, registries);
            int extraReplay = AssertBoatExtraRoundTrips(version, capture.Frames, registries);
            Assert.False(capture.Overflowed);
            await server.WriteAsync("boat-acceptance.json", new { release, protocol, observations, publicActions, sceneCount = 15, publicActionObservationCount = 18, actionsReplay, motionReplay, supplementReplay, inventoryReplay, extraReplay, physics = true, existingSessionTickOwner = true, noSyntheticSelfOrEntityState = true, defaultUncontrolledDryOnly = true, peerObservedDisconnect = true, capture.PayloadBytes, recordingCap = 20 * 1024 * 1024, originalGraphicalClientExecuted = false, nativeMethodReplay = "separate pending comparison, not inferred from this result" });
            passed = true;

            async Task ResetCells()
            {
                await ClearNativeNonPlayerContextAsync(server, client, ct);
                actorId = null;
                await server.ConsoleAsync("fill -4 99 -4 12 99 8 minecraft:stone", ct);
                await server.ConsoleAsync("fill -4 100 -4 12 104 8 minecraft:air", ct);
                await MotionWaitAsync(client, c => c.State.World.GetBlock(support).Block.Id == Identifier.Minecraft("stone") && c.State.World.GetBlock(destination).IsAir, "native prepared dry cells", ct);
            }

            async Task PrepareInventory()
            {
                await server.ConsoleAsync($"gamemode survival {Username}", ct);
                await server.ConsoleAsync($"clear {Username}", ct);
                await client.Actions.Inventory.SelectHeldSlotAsync(0, ct);
                int giveMark = capture.Mark();
                await server.ConsoleAsync($"give {Username} minecraft:stone 32", ct);
                await MotionWaitAsync(client, c => c.State.Self.GameMode == GameMode.Survival && !c.State.Self.InstantBuild && c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("stone") && c.State.Inventory.GetSlot(36).Count == 32 && c.State.Inventory.GetSlot(36).Components.HasNoPatch && c.State.Inventory.GetSlot(45).IsEmpty, "native default Survival stone32", ct);
                await AwaitNativeGiveVisualItemAsync(client, server, capture, giveMark, ct);
                await DriveUntilAsync(client, ticks, c => c.State.Self.OnGround && Near(c.State.Self.Position, self), "real standing local body for positive placements", ct);
                Assert.False((await client.InvokeAsync(ReadSlabPhysics, ct)).Intersects(Aabb.BlockAt(1, 100, 1)));
                Assert.Equal($"Found 32 matching item(s) on player {Username}", await server.CommandAsync($"clear {Username} minecraft:stone 0", ct));
                Assert.Contains(capture.Frames, frame => frame.Packet is ClientboundPlayerAbilitiesPacket);
            }

            async Task Spawn(string type, Vec3d position)
            {
                currentType = type;
                int mark = capture.Mark();
                await server.ConsoleAsync(FormattableString.Invariant($"summon minecraft:{type} {position.X:R} {position.Y:R} {position.Z:R} {{Tags:[\"{tag}\"]}}"), ct);
                await MotionWaitAsync(client, c => c.State.Entities.All.Count() == 1 && c.State.Entities.All.Single().Type.Id == Identifier.Minecraft(type), "native unique default boat spawn", ct);
                actorId = await client.InvokeAsync(c => c.State.Entities.All.Single().Id, ct);
                Assert.Contains(capture.Since(mark), frame => frame.Packet is ClientboundAddEntityPacket add && add.EntityId == actorId);
                await NativeActorPreconditions();
                await DriveUntilAsync(client, ticks, c => Near(c.State.Entities.Get(actorId.Value)!.Position, position) && ReadSlabBody(c, actorId.Value, protocol).Known, "owned dry boat current body", ct);
                await ServerPositionNearAsync(server, selector, position, .01, ct);
                SlabBody body = await client.InvokeAsync(c => ReadSlabBody(c, actorId.Value, protocol), ct);
                Assert.True(body.Member && body.Known && body.BlocksBuilding);
                Assert.Equal(new Aabb(position.X - (double)(1.375f / 2), position.Y, position.Z - (double)(1.375f / 2), position.X + (double)(1.375f / 2), position.Y + (double).5625f, position.Z + (double)(1.375f / 2)), body.Box);
                await server.WriteAsync("boat-native-" + observations.Count + "-" + type + ".json", new { actorId, type, position, body, nativePosition = await ServerPositionAsync(server, selector, ct), nativeMotion = await BoatNativeMotionAsync(server, selector, ct), nativeNbt = await server.CommandAsync($"data get entity {selector}", ct) });
            }

            async Task NativeActorPreconditions()
            {
                Assert.Equal("Test passed, count: 1", await server.CommandAsync($"execute if entity @e[type=minecraft:{currentType},tag={tag}]", ct));
                // Both native versions save NoGravity only when true; absence proves the unmodified default false value with the pinned source binding.
                foreach (string path in new[] { "NoGravity", "Passengers[0]", "leash", "Leash", "Items[0]" })
                    Assert.Equal("Test passed", await server.CommandAsync($"execute unless data entity {selector} {path}", ct));
                Assert.Null(await client.InvokeAsync(c => c.State.Entities.Get(actorId!.Value)!.Vehicle, ct));
                Assert.Empty(await client.InvokeAsync(c => c.State.Entities.Get(actorId!.Value)!.Passengers.ToArray(), ct));
            }

            async Task RemoveActor()
            {
                if (actorId is not int id)
                    return;
                int mark = capture.Mark();
                await server.ConsoleAsync($"kill @e[tag={tag}]", ct);
                await MotionWaitAsync(() => capture.Since(mark).Any(frame => frame.Packet is ClientboundRemoveEntitiesPacket remove && remove.EntityIds.Contains(id)), "actual tagged boat removal frame", ct);
                await MotionWaitAsync(client, c => c.State.Entities.Get(id) is null, "actual boat removal applied", ct);
                actorId = null;
                await ClearNativeNonPlayerContextAsync(server, client, ct);
            }

            async Task Place(string name, string result, string swing, bool nativeSuccess, bool recordScene = true)
            {
                Vec3d? nativeActorBefore = actorId is null ? null : await ServerPositionAsync(server, selector, ct);
                if (actorId is not null)
                    await NativeActorPreconditions();
                await client.Actions.Movement.LookAtAsync(new Vec3d(1.5, 100, 1.5), ct);
                var before = await client.InvokeAsync(c => ReadSlabPrediction(c, support, Direction.Up, cursor), ct);
                Assert.Equal(new SlabPrediction(true, result, swing), before);
                int mark = capture.Mark();
                await client.Actions.Interaction.PlaceBlockAsync(support, Direction.Up, cursor, ct: ct);
                await MotionTailAsync(capture, server, mark, ct);
                CapturedFrame[] segment = capture.Since(mark), actions = segment.Where(IsUseOrAnimation).ToArray();
                Assert.Equal(swing == "Packet" ? 2 : 1, actions.Length);
                ServerboundUseItemOnPacket use = Assert.IsType<ServerboundUseItemOnPacket>(actions[0].Packet);
                Assert.Equal((support, (int)Direction.Up, 0), (use.Position, use.Face, use.Hand));
                Assert.Equal((.5f, 1f, .5f), (use.CursorX, use.CursorY, use.CursorZ));
                Assert.False(use.Inside || use.WorldBorderHit);
                if (swing == "Packet")
                    Assert.Equal(0, Assert.IsType<ServerboundSwingPacket>(actions[1].Packet).Hand);
                Assert.Single(segment, frame => frame.Packet is ClientboundBlockChangedAckPacket ack && ack.Sequence == use.Sequence);
                string state = nativeSuccess ? "stone" : "air";
                int count = nativeSuccess ? 31 : 32;
                await AssertBlockAsync(server, protocol, destination, state, ct);
                Assert.Equal($"Found {count} matching item(s) on player {Username}", await server.CommandAsync($"clear {Username} minecraft:stone 0", ct));
                bool localSuccessRejectedByNative = result == "Success" && !nativeSuccess;
                if (localSuccessRejectedByNative)
                    Assert.Equal("moving-pre-tick-current-far-native-near", name);
                int expectedLocalCount = localSuccessRejectedByNative ? 31 : count;
                await MotionWaitAsync(client, c => c.State.Inventory.GetSlot(36).Count == expectedLocalCount && c.State.World.GetBlock(destination).Block.Id == Identifier.Minecraft(state), "received authoritative block and source-bound local stack", ct);
                Assert.Equal(expectedLocalCount, client.State.Inventory.GetSlot(36).Count);
                Vec3d? nativeActorAfter = actorId is null ? null : await ServerPositionAsync(server, selector, ct);
                if (nativeActorBefore is Vec3d nativeBefore && nativeActorAfter is Vec3d nativeAfter)
                    Assert.True(Near(nativeAfter, nativeBefore), "The native dry uncontrolled subject must remain at the independently recorded position during this placement.");
                var actionEvidence = new { Name = name, Type = currentType, nativeActorBefore, nativeActorAfter, prediction = before, expectedNativeBlock = state, nativeCount = count, expectedLocalCount, localSuccessRejectedByNative, expectedUseSwing = swing, actions = actions.Select(frame => new { frame.WireId, frame.Milliseconds, packet = frame.Packet!.GetType().Name, payload = Convert.ToHexStringLower(frame.Payload) }) };
                publicActions.Add(actionEvidence);
                if (recordScene)
                    observations.Add(actionEvidence);
                await server.WriteAsync("boat-progress.json", new { observations, publicActions });
                await server.WriteAsync("boat-capture.json", capture.Frames);
                if (localSuccessRejectedByNative)
                {
                    var hydration = new List<object>();
                    foreach (int authoritativeCount in new[] { 31, 32 })
                    {
                        int hydrationMark = capture.Mark();
                        string command = $"item replace entity {Username} hotbar.0 with minecraft:stone {authoritativeCount}";
                        await server.ConsoleAsync(command, ct);
                        await MotionWaitAsync(() => capture.Since(hydrationMark).Any(frame => frame.Packet is ClientboundContainerSetSlotPacket { ContainerId: 0, Slot: 36 } slot
                            && slot.Item.Item.Id == Identifier.Minecraft("stone") && slot.Item.Count == authoritativeCount && slot.Item.Components.HasNoPatch), "fresh authoritative hotbar slot hydration packet", ct);
                        await MotionWaitAsync(client, c => c.State.Inventory.GetSlot(36).Item.Id == Identifier.Minecraft("stone") && c.State.Inventory.GetSlot(36).Count == authoritativeCount
                            && c.State.Inventory.GetSlot(36).Components.HasNoPatch, "received authoritative hydrated hotbar owner", ct);
                        Assert.Equal($"Found {authoritativeCount} matching item(s) on player {Username}", await server.CommandAsync($"clear {Username} minecraft:stone 0", ct));
                        CapturedFrame[] freshSlots = capture.Since(hydrationMark).Where(frame => frame.Packet is ClientboundContainerSetSlotPacket { ContainerId: 0, Slot: 36 }).ToArray();
                        Assert.NotEmpty(freshSlots);
                        hydration.Add(new { command, authoritativeCount, localCount = client.State.Inventory.GetSlot(36).Count, packets = freshSlots.Select(frame => new { frame.WireId, frame.Milliseconds, payload = Convert.ToHexStringLower(frame.Payload) }) });
                    }
                    await server.WriteAsync("boat-rejected-placement-hydration.json", new { nativeCountBeforeHydration = count, localCountBeforeHydration = expectedLocalCount, worldBeforeHydration = state, hydration, source = "ACK restores block state only; original native menu sends changed stacks. Real31 then32 commands and fresh slot36 frames hydrate the existing inventory owner." });
                }
            }
        }
        finally
        {
            capture.Stop();
            await server.WriteAsync("boat-capture.json", capture.Frames);
            await server.WriteAsync("boat-progress.json", new { observations, publicActions });
            await server.WriteAsync("boat-result.json", new { passed, release, protocol, completedScenes = observations.Count, completedPublicActions = publicActions.Count, capture.PayloadBytes, capture.Overflowed });
            if (client.Status != ClientStatus.Disconnected)
            {
                using var disconnect = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.DisconnectAsync(disconnect.Token);
            }
        }
    }

    private sealed record BoatLiveBody(Vec3d Position, Vec3d Velocity, SlabBody Body);

    private static BoatLiveBody ReadBoatLiveBody(UmpkClient client, int id, int protocol)
    {
        Entity actor = client.State.Entities.Get(id)!;
        return new(actor.Position, actor.Velocity, ReadSlabBody(client, id, protocol));
    }

    private static async Task<Vec3d> BoatNativeMotionAsync(VanillaInteractionAcceptanceHarness server, string selector, CancellationToken ct)
    {
        string response = await server.CommandAsync($"data get entity {selector} Motion", ct);
        MatchCollection values = Regex.Matches(response[(response.IndexOf(':') + 1)..], @"[-+]?(?:\d+\.\d+|\d+)(?:[eE][-+]?\d+)?d");
        Assert.Equal(3, values.Count);
        double Read(int i) => double.Parse(values[i].Value.TrimEnd('d'), CultureInfo.InvariantCulture);
        return new(Read(0), Read(1), Read(2));
    }

    private static int AssertBoatExtraRoundTrips(JavaVersion version, CapturedFrame[] frames, RegistryAccess registries)
    {
        var context = new PacketCodecContext(registries, IConnectionCodecState.Empty);
        int count = 0;
        foreach (CapturedFrame frame in frames)
        {
            if (frame.Packet is not (ClientboundSetEntityMotionPacket or ClientboundForgetLevelChunkPacket or ClientboundBlockChangedAckPacket))
                continue;
            Assert.True(version.Protocol.GetRegistry(ProtocolPhase.Play, frame.Flow).TryGetInbound(frame.WireId, out BoundPacketCodec codec));
            object decoded = codec.Decode(frame.Payload, context);
            Assert.Equal(frame.Packet, decoded);
            var bytes = new ArrayBufferWriter<byte>();
            var writer = new PacketWriter(bytes);
            codec.Encode(ref writer, decoded, context);
            Assert.Equal(frame.Payload, bytes.WrittenSpan.ToArray());
            count++;
        }
        Assert.True(count > 0);
        return count;
    }
}
