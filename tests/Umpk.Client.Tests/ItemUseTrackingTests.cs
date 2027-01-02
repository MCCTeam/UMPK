using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Internal;
using Umpk.Client.Navigation;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Hosting;
using Umpk.Pathfinding;
using Umpk.Pathfinding.Execution;
using Umpk.Pathfinding.Goals;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The item that the local player uses, followed from the server's packets to the conditions of the physics engine.</summary>
public sealed class ItemUseTrackingTests
{
    private const int SelfEntityId = 1;
    private const int FloorY = 63;
    private const byte Using = 1;
    private const byte UsingOffhand = 3;

    /// <summary>The flags of a living entity are the first field that <c>EntityLivingBase</c>/<c>LivingEntity</c> defines, so their number grows with the fields of <c>Entity</c>.</summary>
    [Theory]
    [InlineData(110, 5)]
    [InlineData(340, 6)]
    [InlineData(404, 6)]
    [InlineData(498, 7)]
    [InlineData(763, 8)]
    [InlineData(774, 8)]
    [InlineData(777, 8)]
    [InlineData(778, 8)]
    [InlineData(779, 8)]
    public async Task TheLivingFlags_StartAndEndTheUse(int protocol, int index)
    {
        Session session = Build(protocol);
        await session.Hold(36, "bread");
        Assert.Null(session.Factor());

        await session.Flags(index, Using);
        Assert.Equal(0.2F, session.Factor());

        await session.Flags(index, 0);
        Assert.Null(session.Factor());
    }

    [Theory]
    [InlineData(340, 6)]
    [InlineData(779, 8)]
    public async Task TheOffhandFlag_FollowsTheOffhand(int protocol, int index)
    {
        Session session = Build(protocol);
        await session.Hold(45, "shield");

        await session.Flags(index, Using);
        Assert.Null(session.Factor());

        await session.Flags(index, UsingOffhand);
        Assert.Equal(0.2F, session.Factor());

        // Another hotbar slot leaves the offhand alone.
        session.Harness.State.Self.HeldSlot = 3;
        Assert.Equal(0.2F, session.Factor());
    }

    /// <summary>1.8 has one byte for the fire, the sneak, the sprint and the use. The client starts a use itself and the server's echo of a sneak says nothing about it, so only a change of the use bit counts.</summary>
    [Fact]
    public async Task OnOneEight_OnlyAChangeOfTheUseBitCounts()
    {
        Session session = Build(47);
        await session.Hold(36, "bread");
        session.Harness.State.Self.ItemUse.Start(session.Harness.State, 47, Umpk.Client.Actions.Hand.Main);

        await session.Flags(0, 0x02);
        Assert.Equal(0.2F, session.Factor());

        await session.Flags(0, 0x12);
        Assert.Equal(0.2F, session.Factor());

        await session.Flags(0, 0x02);
        Assert.Null(session.Factor());
    }

    [Theory]
    [InlineData(47, 0, 0x10)]
    [InlineData(340, 6, Using)]
    [InlineData(779, 8, Using)]
    public async Task TheFinishEvent_EndsTheUse_AndIsStillPublished(int protocol, int index, byte flags)
    {
        Session session = Build(protocol);
        await session.Hold(36, "bread");
        await session.Flags(index, flags);
        Assert.Equal(0.2F, session.Factor());
        var seen = new List<Umpk.Client.Events.EntityStatusChanged>();
        using IDisposable subscription = session.Harness.Events.Subscribe<Umpk.Client.Events.EntityStatusChanged>(changed =>
        {
            lock (seen)
                seen.Add(changed);
        });

        await session.Harness.ApplyAsync(new ClientboundEntityEventPacket(SelfEntityId + 1, 9));
        Assert.Equal(0.2F, session.Factor());

        await session.Harness.ApplyAsync(new ClientboundEntityEventPacket(SelfEntityId, 9));
        Assert.Null(session.Factor());
        Assert.True(SpinWait.SpinUntil(() => { lock (seen) return seen.Exists(changed => changed.EntityId == SelfEntityId); }, TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(340, 6)]
    [InlineData(779, 8)]
    public async Task AnotherItemInTheHand_EndsTheUse(int protocol, int index)
    {
        Session session = Build(protocol);
        await session.Hold(36, "bread", count: 3);
        await session.Hold(37, "stone");
        await session.Flags(index, Using);
        Assert.Equal(0.2F, session.Factor());

        await session.Hold(36, "bread", count: 2);
        Assert.Equal(0.2F, session.Factor());

        session.Harness.State.Self.HeldSlot = 1;
        Assert.Null(session.Factor());
    }

    [Theory]
    [InlineData(340, 6)]
    [InlineData(779, 8)]
    public async Task ADeathAndANewPlayer_EndTheUse(int protocol, int index)
    {
        Session session = Build(protocol);
        await session.Hold(36, "bread");
        await session.Flags(index, Using);
        session.Harness.State.Self.Health = 0F;
        Assert.Null(session.Factor());

        session.Harness.State.Self.Health = 20F;
        await session.Flags(index, Using);
        Assert.Equal(0.2F, session.Factor());
        session.Harness.State.AdvancePlayerLifetime();
        Assert.Null(session.Factor());
    }

    /// <summary>Without inventory tracking the flags still tell of the use, and another selected slot ends it.</summary>
    [Fact]
    public async Task WithoutAnInventory_TheFlagsStillCount()
    {
        Session session = Build(779, inventory: false);
        await session.Flags(8, Using);
        Assert.Equal(0.2F, session.Factor());

        session.Harness.State.Self.HeldSlot = 4;
        Assert.Null(session.Factor());
    }

    /// <summary>1.21.11 reads the slowdown from the <c>use_effects</c> component. Of the vanilla items only the spears carry one of their own: <c>UseEffects(true, false, 1.0F)</c>.</summary>
    [Theory]
    [InlineData(773, "bread", true, 0.2F, false)]
    [InlineData(774, "bread", true, 0.75F, true)]
    [InlineData(779, "bread", true, 0.75F, true)]
    [InlineData(774, "bread", false, 0.2F, false)]
    [InlineData(774, "iron_spear", false, 1F, true)]
    [InlineData(779, "iron_spear", false, 1F, true)]
    public async Task TheUseEffects_SetTheSlowdownAndTheSprint(int protocol, string item, bool component, float factor, bool sprint)
    {
        Session session = Build(protocol);
        await session.Hold(36, item, component: component ? new UseEffectsComponent(CanSprint: true, InteractVibrations: false, SpeedMultiplier: 0.75F) : null);

        await session.Flags(8, Using);

        Assert.Equal(factor, session.Factor());
        Assert.Equal(sprint, session.Holder.EngineConditions!.Value.ItemUseAllowsSprint);
    }

    /// <summary>An item in use makes the player a fifth as fast, and a route that is walked meanwhile still arrives. Its steps and blocks are within reach at that speed.</summary>
    [Theory]
    [InlineData(340, 6)]
    [InlineData(779, 8)]
    public async Task ARouteArrives_WhileAnItemSlowsThePlayer(int protocol, int index)
    {
        Session session = Build(protocol);
        session.Block(4, FloorY + 1, 0);
        await session.Hold(36, "bread");
        PathExecutor executor = session.Plan(new BlockPos(7, FloorY + 1, 0));
        await session.Flags(index, Using);

        (PathExecutorState state, int ticks) = session.Walk(executor, 1000, _ => { });

        Assert.Equal(PathExecutorState.Complete, state);
        Assert.True(ticks > 120, $"the use did not slow the route: {ticks} ticks");
    }

    /// <summary>A jump over a gap needs the full speed, so the player waits at the edge until the use ends.</summary>
    [Theory]
    [InlineData(340, 6)]
    [InlineData(779, 8)]
    public async Task ARouteWaitsBeforeAGap_UntilTheUseEnds(int protocol, int index)
    {
        Session session = Build(protocol);
        for (int x = 5; x <= 7; x++)
            for (int z = -8; z <= 8; z++)
                session.Block(x, FloorY, z, "air");
        await session.Hold(36, "bread");
        PathExecutor executor = session.Plan(new BlockPos(9, FloorY + 1, 0));
        Assert.Contains(executor.Segments, segment => segment.MoveType == Umpk.Pathfinding.Core.MoveType.Parkour);
        int waited = 0;

        (PathExecutorState state, _) = session.Walk(executor, 1000, tick =>
        {
            Vec3d at = session.Harness.State.Self.Position;
            Assert.True(at.Y > FloorY + 0.9, $"fell at {at}");
            if (tick == 15)
                session.Flags(index, Using).GetAwaiter().GetResult();
            if (session.Harness.State.Self.ItemUse.Hand is not null && ++waited == 60)
                session.Flags(index, 0).GetAwaiter().GetResult();
        });

        Assert.Equal(PathExecutorState.Complete, state);
        Assert.Equal(60, waited);
    }

    private static Session Build(int protocol, bool inventory = true)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Physics = true, Terrain = true, Inventory = inventory, Entities = true });
        var services = new ClientSessionServices
        {
            Version = version!,
            Options = new ClientOptions(),
            Policies = new ClientPolicies(),
            State = harness.State,
            Wire = new WireIndex(version!),
            Logger = NullLogger.Instance,
            Scheduler = new ChannelSessionScheduler(),
        };
        harness.State.Registries = JavaGameData.Registries(protocol);
        var world = new Umpk.Game.World.World(
            WorldFactory.CreateDimension(new CommonWorldSetup("minecraft:overworld", 0), registries: null, protocol),
            new RegistryBlockDataSource(JavaGameData.Registries(protocol).Blocks, isLegacy: protocol < 393),
            WorldFactory.EmptyBiomes());
        harness.State.InstallWorld(world);
        harness.State.Self.EntityId = SelfEntityId;
        harness.State.Self.Position = new Vec3d(0.5, FloorY + 1, 0.5);
        var holder = new PhysicsEngineHolder(services, JavaGameData.BlockShapes(protocol), NullLogger.Instance);
        var session = new Session(harness, holder);
        for (int x = -8; x <= 14; x++)
            for (int z = -8; z <= 8; z++)
                session.Block(x, FloorY, z);
        foreach (var column in world.LoadedColumns)
            harness.State.EntityMembership.LoadColumn(column.Position);
        holder.EnsureEngine();
        holder.PushConditions();
        holder.TickIdle();
        return session;
    }

    private sealed record Session(ApplierHarness Harness, PhysicsEngineHolder Holder)
    {
        /// <summary>The slowdown that the engine moves with after the tick's look at the item in use.</summary>
        public float? Factor()
        {
            Holder.TickItemUse();
            return Holder.EngineConditions!.Value.ItemUseSpeedFactor;
        }

        public void Block(int x, int y, int z, string name = "stone")
        {
            Assert.True(Harness.State.Registries!.Blocks.TryGetValue(Identifier.Minecraft(name), out BlockDefinition? block));
            Harness.State.World.SetBlockStateId(new BlockPos(x, y, z), block.DefaultStateId);
        }

        public async Task Hold(short slot, string name, int count = 1, UseEffectsComponent? component = null)
        {
            var stack = new ItemStack(Harness.State.Registries!.Items[Identifier.Minecraft(name)], count);
            if (component is not null)
                stack = stack.With(DataComponents.UseEffects, component);
            await Harness.ApplyAsync(new ClientboundContainerSetSlotPacket(0, 0, slot, stack));
        }

        public async Task Flags(int index, byte flags)
            => await Harness.ApplyAsync(new ClientboundSetEntityDataPacket(SelfEntityId, new EntityMetadataList([new EntityDataEntry(index, MetadataValue.Byte(unchecked((sbyte)flags)))], [])));

        public PathExecutor Plan(BlockPos goal)
        {
            PlannedRoute? route = Holder.BuildExecutor(Holder.CapturePlan(new GoalBlock(goal))!.Value, PathfinderOptions.Default, CancellationToken.None);
            Assert.NotNull(route);
            Holder.BeginNavigation();
            return route.Value.Executor;
        }

        public (PathExecutorState State, int Ticks) Walk(PathExecutor executor, int limit, Action<int> before)
        {
            for (int tick = 0; tick < limit; tick++)
            {
                before(tick);
                Holder.TickItemUse();
                NavigationTickOutcome outcome = Holder.TickNavigation(executor);
                if (outcome.State != PathExecutorState.InProgress)
                    return (outcome.State, tick);
            }

            return (PathExecutorState.InProgress, limit);
        }
    }
}
