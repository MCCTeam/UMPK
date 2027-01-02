using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Internal;
using Umpk.Client.Navigation;
using Umpk.Client.State;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Geometry;
using Umpk.Hosting;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The movement attributes beyond the speed, and the weaving and blindness effects, reach the physics conditions from the server's own packets.</summary>
public sealed class MovementModifierPushTests
{
    private const int SelfEntityId = 1;
    private const int LastWithoutAttributes = 775;
    private const int FirstWithAttributes = 776;

    [Fact]
    public void BeforeAnyAttributePacket_TheDefaultsApply()
    {
        PhysicsConditions conditions = Build(FirstWithAttributes).Holder.EngineConditions!.Value;

        Assert.Equal(0.0, conditions.Bounciness);
        Assert.Equal(1F, conditions.AirDragModifier);
        Assert.Equal(1F, conditions.FrictionModifier);
        Assert.False(conditions.HasWeaving);
    }

    [Fact]
    public void AVersionWithoutTheAttributes_LeavesTheModifiersOut()
    {
        PhysicsConditions conditions = Build(LastWithoutAttributes).Holder.EngineConditions!.Value;

        Assert.Equal(0.0, conditions.Bounciness);
        Assert.Null(conditions.AirDragModifier);
        Assert.Null(conditions.FrictionModifier);
    }

    [Theory]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task TheServersAttributes_ReachTheEngine(int protocol)
    {
        (ApplierHarness harness, PhysicsEngineHolder holder) = Build(protocol);

        await harness.ApplyAsync(new ClientboundUpdateAttributesPacket(
            SelfEntityId, [Attribute("bounciness", 0.5), Attribute("air_drag_modifier", 2.0), Attribute("friction_modifier", 0.25)]));
        holder.PushConditions();

        PhysicsConditions conditions = holder.EngineConditions!.Value;
        Assert.Equal(0.5, conditions.Bounciness);
        Assert.Equal(2F, conditions.AirDragModifier);
        Assert.Equal(0.25F, conditions.FrictionModifier);

        AttributeSnapshot Attribute(string name, double value)
        {
            Assert.True(JavaGameData.Registries(protocol).Attributes.TryGetNetworkId(Identifier.Minecraft(name), out int id));
            return new AttributeSnapshot(null, id, value, []);
        }
    }

    /// <summary>1.20.5 made gravity, jump strength and step height attributes of every living entity. Before, 1.16 and later register a <c>horse.jump_strength</c> that is not the player's.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(578, false)]
    [InlineData(735, false)]
    [InlineData(765, false)]
    [InlineData(766, true)]
    [InlineData(767, true)]
    [InlineData(768, true)]
    [InlineData(779, true)]
    public async Task GravityJumpAndStep_ReachTheEngine(int protocol, bool carried)
    {
        (ApplierHarness harness, PhysicsEngineHolder holder) = Build(protocol);
        harness.State.Self.Attributes.SeedPlayerDefaults(JavaGameData.Registries(protocol), known: true);
        holder.PushConditions();
        PhysicsConditions conditions = holder.EngineConditions!.Value;

        Assert.Equal(carried ? 0.08 : null, conditions.Gravity);
        Assert.Equal(carried ? 0.42F : null, conditions.JumpStrength);
        Assert.Equal(carried ? 0.6F : null, conditions.StepHeight);
        if (!carried)
        {
            Assert.False(harness.State.Self.Attributes.Map.Contains(Identifier.Minecraft("jump_strength")));
            return;
        }

        string prefix = protocol < 768 ? "generic." : "";
        await harness.ApplyAsync(new ClientboundUpdateAttributesPacket(
            SelfEntityId, [Attribute("gravity", -0.05), Attribute("jump_strength", 0.9), Attribute("step_height", 1.1)]));
        holder.PushConditions();

        conditions = holder.EngineConditions!.Value;
        Assert.Equal(-0.05, conditions.Gravity);
        Assert.Equal(0.9F, conditions.JumpStrength);
        Assert.Equal(1.1F, conditions.StepHeight);

        AttributeSnapshot Attribute(string name, double value)
        {
            Assert.True(JavaGameData.Registries(protocol).Attributes.TryGetNetworkId(Identifier.Minecraft(prefix + name), out int id));
            return new AttributeSnapshot(null, id, value, []);
        }
    }

    /// <summary>Slowness VII takes the whole speed away, and vanilla then holds the player in place (<c>RangedAttribute.sanitizeValue</c> stops at 0).</summary>
    [Theory]
    [InlineData(47, "generic.movementSpeed")]
    [InlineData(754, "minecraft:generic.movement_speed")]
    public async Task ASpeedOfZero_StaysZero(int protocol, string name)
    {
        (ApplierHarness harness, PhysicsEngineHolder holder) = Build(protocol);

        await harness.ApplyAsync(new ClientboundUpdateAttributesPacket(
            SelfEntityId, [new AttributeSnapshot(name, 0, 0.1F, [new AttributeModifierEntry(Guid.Parse("7107DE5E-7CE8-4030-940E-514C1F160890"), null, -1.05, 2)])]));
        holder.PushConditions();

        Assert.Equal(0F, holder.EngineConditions!.Value.BaseMovementSpeedAttribute);
    }

    [Theory]
    [InlineData(47, 15)]
    [InlineData(340, 15)]
    [InlineData(763, 15)]
    [InlineData(779, 14)]
    public async Task Blindness_ReachesTheEngine(int protocol, int effectId)
    {
        (ApplierHarness harness, PhysicsEngineHolder holder) = Build(protocol);

        await harness.ApplyAsync(new ClientboundUpdateMobEffectPacket(SelfEntityId, effectId, 0, 600, 0));
        holder.PushConditions();

        Assert.True(holder.EngineConditions!.Value.HasBlindness);
    }

    [Theory]
    [InlineData(766)]
    [InlineData(779)]
    public async Task TheWeavingEffect_ReachesTheEngine(int protocol)
    {
        (ApplierHarness harness, PhysicsEngineHolder holder) = Build(protocol);
        Assert.True(JavaGameData.Registries(protocol).MobEffects.TryGetNetworkId(Identifier.Minecraft("weaving"), out int id));

        await harness.ApplyAsync(new ClientboundUpdateMobEffectPacket(SelfEntityId, id, 0, 600, 0));
        holder.PushConditions();

        Assert.True(holder.EngineConditions!.Value.HasWeaving);
    }

    private static (ApplierHarness Harness, PhysicsEngineHolder Holder) Build(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Physics = true, Terrain = true, Inventory = true, Entities = true });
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
        var world = new Umpk.Game.World.World(
            WorldFactory.CreateDimension(new CommonWorldSetup("minecraft:overworld", 0), registries: null, protocol),
            new RegistryBlockDataSource(JavaGameData.Registries(protocol).Blocks, isLegacy: false),
            WorldFactory.EmptyBiomes());
        harness.State.Registries = JavaGameData.Registries(protocol);
        harness.State.Self.EntityId = SelfEntityId;
        harness.State.InstallWorld(world);
        harness.State.Self.Position = new Vec3d(0.5, 60.0, 0.5);

        var holder = new PhysicsEngineHolder(services, JavaGameData.BlockShapes(protocol), NullLogger.Instance);
        holder.EnsureEngine();
        holder.PushConditions();
        return (harness, holder);
    }
}
