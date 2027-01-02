using System.Buffers;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Hosting;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit.Server;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Session behavior that 26.4 changed: impulses, biomes per block, connection properties, the lifetime of the command tree, head yaw with a position sync, and the tooltip flag in the mining item identity.</summary>
public sealed class Java26_4RuntimeTests
{
    private const int SelfId = 1;
    private const int OtherId = 321;

    // The impulse (0.5, 0.25, -1.5), as the vanilla 26.4 codec writes it behind the entity id.
    private static readonly byte[] Impulse = Convert.FromHexString("fa7f20011ffe");

    [Theory]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ImpulseAddsToTheVelocityOfThePlayer(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        harness.State.Self.EntityId = SelfId;
        harness.State.Self.Velocity = new Vec3d(1, 2, 3);

        await harness.ApplyAsync(Decode<ClientboundAddEntityMotionPacket>(protocol, "add_entity_motion", new ClientboundAddEntityMotionPacket(SelfId, Impulse)));

        AssertClose(new Vec3d(1.5, 2.25, 1.5), harness.State.Self.Velocity);
        Assert.Equal(1, harness.VelocityPushCount);
    }

    [Fact]
    public async Task ImpulseAddsToTheVelocityOfAnotherEntity()
    {
        ApplierHarness harness = Harness(778);
        harness.State.Self.EntityId = SelfId;
        Entity entity = await SpawnAsync(harness);
        entity.Velocity = new Vec3d(0.25, 0, 0);

        await harness.ApplyAsync(new ClientboundAddEntityMotionPacket(OtherId, Impulse));

        AssertClose(new Vec3d(0.75, 0.25, -1.5), entity.Velocity);
        Assert.Equal(Vec3d.Zero, harness.State.Self.Velocity);
        Assert.Equal(0, harness.VelocityPushCount);
    }

    [Theory]
    [InlineData(778)]
    [InlineData(779)]
    public async Task BiomeUpdateReplacesEveryBlock(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        World world = await LoadedWorldAsync(harness);
        int floor = world.Dimension.MinY;

        await harness.ApplyAsync(new ClientboundChunksBiomesPacket([new ChunkBiomeEntry(new ChunkPos(0, 0), BiomeUpdate(world.Dimension.SectionCount))]));

        // Two blocks of one 4x4x4 cell differ in section 0, and every block differs in section 1.
        Assert.Equal(1, BiomeId(world, 0, floor, 0));
        Assert.Equal(2, BiomeId(world, 1, floor, 0));
        Assert.Equal(2, BiomeId(world, 15, floor + 15, 15));
        for (int cell = 0; cell < 4096; cell++)
            Assert.Equal(cell % 512, BiomeId(world, cell & 15, floor + 16 + (cell >> 8), (cell >> 4) & 15));

        Assert.Equal(5, BiomeId(world, 7, floor + 32, 9));
        Assert.Equal(5, BiomeId(world, 15, world.GetColumn(new ChunkPos(0, 0))!.MaxY - 1, 15));
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("palette")]
    public async Task MalformedBiomeUpdateChangesNothing(string fault)
    {
        ApplierHarness harness = Harness(778);
        World world = await LoadedWorldAsync(harness);
        world.LoadColumn(new ChunkPos(1, 0)).SetSection(0, ChunkSection.Filled(0, biomeId: 3));
        byte[] good = BiomeUpdate(world.Dimension.SectionCount);

        // The second fault keeps every length and leaves a one-entry palette with cells that point at entry 1.
        byte[] bad = fault == "truncated" ? good[..^1] : [1, 1, 1, .. good[4..]];

        await Assert.ThrowsAsync<ProtocolViolationException>(async () => await harness.ApplyAsync(new ClientboundChunksBiomesPacket(
            [new ChunkBiomeEntry(new ChunkPos(0, 0), good), new ChunkBiomeEntry(new ChunkPos(1, 0), bad)])));

        Assert.Equal(3, BiomeId(world, 0, world.Dimension.MinY, 0));
        Assert.Equal(3, BiomeId(world, 16, world.Dimension.MinY, 0));
    }

    [Fact]
    public async Task PositionSyncSetsTheHeadYaw()
    {
        ApplierHarness harness = Harness(778);
        Entity entity = await SpawnAsync(harness);

        await harness.ApplyAsync(new ClientboundEntityPositionSyncPacket(OtherId, new PositionMoveRotation(new Vec3d(2, 70, 2), Vec3d.Zero, 90, 10), OnGround: true)
        {
            Path = new EntityPositionPath.Linear(new Vec3d(2, 70, 2)) { HeadYRot = 45 },
        });

        Assert.Equal(45f, entity.HeadYaw);
    }

    [Theory]
    [InlineData(777, false)]
    [InlineData(778, true)]
    [InlineData(779, true)]
    public async Task CommandTreeOutlivesAReturnToConfigurationFrom26Point4(int protocol, bool kept)
    {
        ApplierHarness harness = Harness(protocol);
        var tree = new CommandTreeData(
            [
                new CommandNodeData(CommandNodeKind.Root, 0, [1], 0, null, null),
                new CommandNodeData(CommandNodeKind.Literal, 5, [], 0, "kept", null),
            ],
            0);
        await harness.ApplyAsync(protocol >= 778 ? new ClientboundConfigCommandsPacket(tree) : new ClientboundCommandsPacket(tree));
        Assert.NotNull(harness.State.ServerCommands.Tree);

        await harness.ApplyAsync(new ClientboundStartConfigurationPacket());

        Assert.Equal(kept, harness.State.ServerCommands.Tree is not null);
    }

    [Theory]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ConfigurationCommandsReachPlayFromBothEntries(int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CancellationToken ct = cts.Token;
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        ProtocolDescriptor descriptor = version!.Protocol;
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version);

        Task connect = client.ConnectAsync(new ServerEndpoint("test", 25565), ct);
        await server.NextFrameAsync(ct); // handshake
        server.ServerConnection.SetPhase(ProtocolPhase.Login);
        await server.NextFrameAsync(ct); // hello
        await ScriptedServer.SendAsync(server, descriptor, ProtocolPhase.Login, new ClientboundLoginFinishedPacket(Guid.NewGuid(), "Tester", [], null), ct);
        await server.NextFrameAsync(ct); // login_acknowledged
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
        await ScriptedServer.SendAsync(server, descriptor, ProtocolPhase.Configuration, new ClientboundConfigCommandsPacket(OneCommand("first")), ct);
        await FinishConfigurationAsync(server, descriptor, ct);
        await ScriptedServer.SendPlayReadinessFrameAsync(server, descriptor, ct);
        await connect.WaitAsync(ct);

        Assert.Equal("first", CommandName(client));

        var playing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = client.Events.Subscribe<PhaseChanged>(change =>
        {
            if (change.Phase == ProtocolPhase.Play)
                playing.TrySetResult();
        });
        await ScriptedServer.SendAsync(server, descriptor, ProtocolPhase.Play, new ClientboundStartConfigurationPacket(), ct);
        await server.NextFrameAsync(ct); // configuration_acknowledged
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
        await ScriptedServer.SendAsync(server, descriptor, ProtocolPhase.Configuration, new ClientboundConfigCommandsPacket(OneCommand("second")), ct);
        await FinishConfigurationAsync(server, descriptor, ct);
        await playing.Task.WaitAsync(ct);

        Assert.Equal("second", CommandName(client));
    }

    private static CommandTreeData OneCommand(string name) => new(
        [
            new CommandNodeData(CommandNodeKind.Root, 0, [1], 0, null, null),
            new CommandNodeData(CommandNodeKind.Literal, 5, [], 0, name, null),
        ],
        0);

    private static string? CommandName(UmpkClient client) => client.State.ServerCommands.Tree?.Root.Children.Single().Name;

    private static async Task FinishConfigurationAsync(FakeJavaServer server, ProtocolDescriptor descriptor, CancellationToken ct)
    {
        await ScriptedServer.SendAsync(server, descriptor, ProtocolPhase.Configuration, new ClientboundFinishConfigurationPacket(), ct);
        int finish = ScriptedServer.ServerboundId(descriptor, ProtocolPhase.Configuration, ConfigurationPackets.Serverbound.FinishConfiguration);
        while ((await server.NextFrameAsync(ct)).WireId != finish)
        {
            // The announcements of the first entry come before the acknowledgement.
        }

        server.ServerConnection.SetPhase(ProtocolPhase.Play);
    }

    [Theory]
    [InlineData(ProtocolPhase.Play)]
    [InlineData(ProtocolPhase.Configuration)]
    public async Task TransferEventCarriesTheProperties(ProtocolPhase phase)
    {
        ApplierHarness harness = Harness(778);
        ServerTransferRequested? seen = null;
        using IDisposable subscription = harness.Events.Subscribe<ServerTransferRequested>(request => seen = request);
        var properties = new Dictionary<string, string> { ["token"] = "abc" };

        await harness.ApplyAsync(phase == ProtocolPhase.Play
            ? new ClientboundTransferPacket("next", 25570) { Properties = properties }
            : new ClientboundConfigTransferPacket("next", 25570) { Properties = properties });

        Assert.Equal("abc", seen!.Properties["token"]);
    }

    [Theory]
    [InlineData(778)]
    [InlineData(779)]
    public void SplitLinesIsPartOfTheMiningItemIdentity(int protocol)
    {
        ItemStack split = Tool(protocol, new TooltipDisplayComponent(false, []));
        ItemStack joined = Tool(protocol, new TooltipDisplayComponent(false, []) { SplitLines = false });

        Assert.False(VanillaMiningItemIdentity.Matches(split, joined, protocol));
        Assert.True(VanillaMiningItemIdentity.Matches(joined, Tool(protocol, new TooltipDisplayComponent(false, []) { SplitLines = false }), protocol));
    }

    private static ItemStack Tool(int protocol, TooltipDisplayComponent display)
    {
        return new ItemStack(JavaGameData.Registries(protocol).Items[Identifier.Minecraft("diamond_pickaxe")], 1).With(DataComponents.TooltipDisplay, display);
    }

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return new ApplierHarness(version!, new ClientFeatures { Physics = true, Entities = true });
    }

    private static async Task<World> LoadedWorldAsync(ApplierHarness harness)
    {
        var spawn = new CommonPlayerSpawnInfo(
            DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1,
            IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);
        await harness.ApplyAsync(new ClientboundLoginPacket(
            PlayerId: SelfId, Hardcore: false, Dimensions: [], MaxPlayers: 20,
            ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
            DoLimitedCrafting: false, SpawnInfo: spawn, OnlineMode: false, EnforcesSecureChat: false, Legacy: null));
        World world = harness.State.World;
        ChunkColumn column = world.LoadColumn(new ChunkPos(0, 0));
        for (int i = 0; i < column.SectionCount; i++)
            column.SetSection(i, ChunkSection.Filled(0, biomeId: 3));

        return world;
    }

    private static int BiomeId(World world, int x, int y, int z)
    {
        Assert.True(world.GetColumn(new BlockPos(x, y, z))!.TryGetBiomeId(x, y, z, out int id));
        return id;
    }

    // One biome per block. Section 0 alternates two palette entries, section 1 packs raw ids at 9 bits, and the rest hold one value.
    private static byte[] BiomeUpdate(int sections)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var w = new PacketWriter(buffer);
        w.WriteByte(1);
        w.WriteVarInt(2);
        w.WriteVarInt(1);
        w.WriteVarInt(2);
        for (int i = 0; i < 4096 / 64; i++)
            w.WriteLong(unchecked((long)0xAAAAAAAAAAAAAAAA));

        long[] packed = new long[(4096 + 6) / 7];
        for (int i = 0; i < 4096; i++)
            packed[i / 7] |= (long)(i % 512) << (i % 7 * 9);

        w.WriteByte(9);
        foreach (long word in packed)
            w.WriteLong(word);

        for (int i = 2; i < sections; i++)
        {
            w.WriteByte(0);
            w.WriteVarInt(5);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static async Task<Entity> SpawnAsync(ApplierHarness harness)
    {
        await harness.ApplyAsync(new ClientboundAddEntityPacket(
            OtherId, Guid.NewGuid(), TypeId: 0, X: 1, Y: 70, Z: 1, XRot: 0, YRot: 0, YHeadRot: 0, Data: 0,
            VelocityX: 0, VelocityY: 0, VelocityZ: 0, ModernVelocityRaw: null));
        Assert.True(harness.State.Entities.TryGet(OtherId, out Entity? entity));
        return entity!;
    }

    private static T Decode<T>(int protocol, string name, T packet)
        where T : notnull => (T)BoundDescriptorCodec.RoundTrip(protocol, name, packet);

    private static void AssertClose(Vec3d expected, Vec3d actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
        Assert.Equal(expected.Z, actual.Z, 3);
    }
}
