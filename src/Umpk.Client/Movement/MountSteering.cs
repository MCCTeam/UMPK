using Umpk.Client.Internal;
using Umpk.Client.Snapshots;
using Umpk.Client.State;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Physics;

namespace Umpk.Client.Movement;

/// <summary>The saddled animals that the local player steers: which ones obey, and what the server says about them. Runs on the session loop.</summary>
internal sealed class MountSteering(ClientSessionServices services)
{
    /// <summary>The first protocol whose dataset names the attributes (1.16). Before, the speed that the server gave an animal is unknown.</summary>
    private const int FirstKnownSpeed = 735;

    private const int SignedCamelPose = 762, SaddleSlot = 770, FasterZombieHorse = 774;
    private const int OffHandSlot = 45;
    private const double CamelStep = 1.5;
    private const sbyte SaddledFlag = 0x04, TameFlag = 0x04;

    private static readonly Identifier s_speed = Identifier.Minecraft("movement_speed"), s_flyingSpeed = Identifier.Minecraft("flying_speed"), s_jump = Identifier.Minecraft("jump_strength"),
        s_gravity = Identifier.Minecraft("gravity"), s_step = Identifier.Minecraft("step_height"), s_scale = Identifier.Minecraft("scale"),
        s_friction = Identifier.Minecraft("friction_modifier"), s_airDrag = Identifier.Minecraft("air_drag_modifier"), s_bounciness = Identifier.Minecraft("bounciness"),
        s_waterEfficiency = Identifier.Minecraft("water_movement_efficiency"), s_efficiency = Identifier.Minecraft("movement_efficiency"),
        s_jumpBoost = Identifier.Minecraft("jump_boost"), s_slowFalling = Identifier.Minecraft("slow_falling"), s_levitation = Identifier.Minecraft("levitation"), s_dolphinsGrace = Identifier.Minecraft("dolphins_grace");

    private static readonly Identifier s_carrotStick = Identifier.Minecraft("carrot_on_a_stick"), s_fungusStick = Identifier.Minecraft("warped_fungus_on_a_stick");

    private readonly int _protocol = services.Version.Version.Protocol;
    private bool? _standing;
    private bool? _dashing;
    private int? _boost;

    /// <summary>Whether this client moves the animal when the local player sits on it. The animal needs its saddle or harness. A pig and a strider also need a player with their stick, a nautilus must be tame, and a happy ghast must not keep still for a player on its back.</summary>
    public bool CanSteer(Entity mount)
    {
        if (_protocol < FirstKnownSpeed || KindOf(mount) is not { } kind || !IsSaddled(mount, kind) || RidingProfile.IsBaby(mount, _protocol))
            return false;

        return kind switch
        {
            MountKind.Pig => Holds(s_carrotStick),
            MountKind.Strider => Holds(s_fungusStick),
            MountKind.Nautilus => (Flags(mount) & TameFlag) != 0,
            MountKind.HappyGhast => !RidingProfile.KeepsStill(mount, _protocol),
            _ => true,
        };
    }

    /// <summary>Starts the simulation of an animal.</summary>
    public MountPhysics Board(Entity mount, IPhysicsWorldView world, PhysicsProfile profile)
    {
        (float width, float height) = Size(mount);
        var body = new MountPhysics(new VehicleWorldView(world, mount, services.State, _protocol), profile, MountRules.ForProtocol(_protocol), KindOf(mount)!.Value, width, height);
        body.Reset(mount.Position, mount.Yaw);
        body.SetOnGround(mount.OnGround);
        _standing = null;
        _dashing = null;
        _boost = ReadBoost(mount);
        return body;
    }

    /// <summary>Hands the attributes, the effects and the changed states of the animal to its simulation.</summary>
    /// <param name="mount">The animal.</param>
    /// <param name="body">Its simulation.</param>
    /// <param name="ultraWarm">Whether lava flows as fast here as in the Nether.</param>
    /// <param name="gameTime">The game time of this tick, which tells how far a camel is on its way up or down.</param>
    public void Observe(Entity mount, MountPhysics body, bool ultraWarm, long gameTime)
    {
        AttributeMap attributes = mount.Attributes;
        MountKind? kind = KindOf(mount);
        (double speed, double jump) = Defaults(mount);
        double scale = attributes.GetValueOrDefault(s_scale, 1.0);
        body.SetAttributes(new MountAttributes(
            kind switch
            {
                MountKind.HappyGhast => attributes.GetValueOrDefault(s_flyingSpeed, speed),
                MountKind.Strider when attributes.TryGet(s_speed, out AttributeInstance walking) => walking.ValueExcluding(AttributeModifierIds.Suffocating),
                _ => attributes.GetValueOrDefault(s_speed, speed),
            },
            attributes.GetValueOrDefault(s_jump, jump),
            attributes.GetValueOrDefault(s_gravity, PhysicsConstants.DefaultGravity),
            attributes.GetValueOrDefault(s_step, kind == MountKind.Camel ? CamelStep : 1.0),
            kind == MountKind.HappyGhast ? Math.Min(scale, 1.0) : scale));
        body.SetConditions(PhysicsConditions.Default with
        {
            UltraWarmDimension = ultraWarm,
            HasJumpBoost = TryEffect(mount, s_jumpBoost, out int jumpBoost),
            JumpBoostAmplifier = jumpBoost,
            HasSlowFalling = TryEffect(mount, s_slowFalling, out _),
            HasLevitation = TryEffect(mount, s_levitation, out int levitation),
            LevitationAmplifier = levitation,
            HasDolphinsGrace = TryEffect(mount, s_dolphinsGrace, out _),
            WaterMovementEfficiency = (float)attributes.GetValueOrDefault(s_waterEfficiency, 0.0),
            MovementEfficiency = (float)attributes.GetValueOrDefault(s_efficiency, 0.0),
            FrictionModifier = attributes.TryGet(s_friction, out AttributeInstance friction) ? (float)friction.Value : null,
            AirDragModifier = attributes.TryGet(s_airDrag, out AttributeInstance airDrag) ? (float)airDrag.Value : null,
            Bounciness = attributes.GetValueOrDefault(s_bounciness, 0.0),
        });

        // The simulation raises and ends a stand itself, so only a change from the server counts.
        bool standing = kind is MountKind.Horse or MountKind.SkeletonHorse && RidingProfile.IsRearing(mount, _protocol);
        if (standing != _standing)
            body.SetStanding(standing);
        _standing = standing;

        if (kind is MountKind.Camel or MountKind.Nautilus)
        {
            bool dashing = Flag(mount, kind == MountKind.Camel ? OwnIndex + 1 : OwnIndex + 2);
            if (dashing != (_dashing ?? dashing))
                body.ObserveDash();
            _dashing = dashing;
        }

        if (kind == MountKind.Camel && RidingProfile.CamelPose(mount, _protocol) is { } changedAt)
            body.SetPose(changedAt, gameTime);

        int? boost = ReadBoost(mount);
        if (boost is { } ticks && boost != _boost)
            body.Boost(ticks);
        _boost = boost;
    }

    /// <summary>Keeps the pose that the simulation gave a camel. The server need not repeat it, and its copy may still sit.</summary>
    public void KeepPose(Entity mount, MountPhysics body)
    {
        if (KindOf(mount) == MountKind.Camel && RidingProfile.CamelPose(mount, _protocol) is { } changedAt && changedAt != body.PoseChangedAt)
            mount.Metadata.Set(RidingProfile.CamelPoseIndex(_protocol), MetadataValue.VarLong(body.PoseChangedAt));
    }

    /// <summary>The speed and jump strength that the original game gives the type. Its server names an attribute only after something touched it, so most pigs and some horses arrive without one.</summary>
    private (double Speed, double Jump) Defaults(Entity mount) => mount.Type.Id.Path switch
    {
        "pig" => (0.25, 0.0),
        "strider" => (0.175F, 0.0),
        "camel" or "camel_husk" => (0.09F, 0.42F),
        "nautilus" => (1.0, 0.0),
        "zombie_nautilus" => (1.1F, 0.0),
        "happy_ghast" => (0.05, 0.0),
        "donkey" or "mule" => (0.175F, 0.5),
        "skeleton_horse" => (0.2F, 0.7),
        "zombie_horse" when _protocol < FasterZombieHorse => (0.2F, 0.7),
        _ => (0.225F, 0.7),
    };

    private static (float Width, float Height) Size(Entity mount) => mount.Type.Id.Path switch
    {
        "pig" => (0.9F, 0.9F),
        "strider" => (0.9F, 1.7F),
        "camel" or "camel_husk" => (1.7F, 2.375F),
        "nautilus" or "zombie_nautilus" => (0.875F, 0.95F),
        "happy_ghast" => (4F, 4F),
        "donkey" => (1.3964844F, 1.5F),
        _ => (1.3964844F, 1.6F),
    };

    private MountKind? KindOf(Entity mount) => !mount.Type.Id.IsMinecraft ? null : mount.Type.Id.Path switch
    {
        "horse" or "donkey" or "mule" or "zombie_horse" => MountKind.Horse,
        "skeleton_horse" => MountKind.SkeletonHorse,
        "pig" => MountKind.Pig,
        "strider" => MountKind.Strider,
        "camel" or "camel_husk" when _protocol >= SignedCamelPose => MountKind.Camel,
        "nautilus" or "zombie_nautilus" => MountKind.Nautilus,
        "happy_ghast" => MountKind.HappyGhast,
        _ => null,
    };

    private int OwnIndex => RidingProfile.OwnIndex(_protocol);

    private static bool Flag(Entity mount, int index) => mount.Metadata.TryGet(index, out MetadataValue value) && value.Kind == MetadataValueKind.Boolean && value.AsBoolean();

    private sbyte Flags(Entity mount) => mount.Metadata.TryGet(OwnIndex, out MetadataValue value) && value.Kind == MetadataValueKind.Byte ? value.AsByte() : (sbyte)0;

    private bool IsSaddled(Entity mount, MountKind kind)
    {
        if (_protocol >= SaddleSlot)
            return mount.TryGetEquipment(kind == MountKind.HappyGhast ? EquipmentSlot.Body : EquipmentSlot.Saddle, out IMetadataSlot? worn) && worn is { IsEmpty: false };

        return kind switch
        {
            MountKind.Pig => Flag(mount, OwnIndex),
            MountKind.Strider => Flag(mount, OwnIndex + 2),
            _ => (Flags(mount) & SaddledFlag) != 0,
        };
    }

    private int? ReadBoost(Entity mount) => KindOf(mount) is { } kind && kind is MountKind.Pig or MountKind.Strider
        && mount.Metadata.TryGet(OwnIndex + (_protocol >= SaddleSlot || kind == MountKind.Strider ? 0 : 1), out MetadataValue value) && value.Kind == MetadataValueKind.VarInt ? value.AsVarInt() : null;

    private bool Holds(Identifier stick)
    {
        if (!services.State.Features.Inventory)
            return false;

        InventoryState inventory = services.State.Inventory;
        return IsStick(PlayerInventorySnapshot.ResolveHeldItem(inventory.PlayerSlots, services.State.Self.HeldSlot)) || inventory.PlayerSlots.Count > OffHandSlot && IsStick(inventory.PlayerSlots[OffHandSlot]);

        bool IsStick(ItemStack stack) => !stack.IsEmpty && stack.Item.Id == stick;
    }

    private bool TryEffect(Entity mount, Identifier effect, out int amplifier)
    {
        amplifier = 0;
        if (mount.Effects.Count == 0 || services.State.Registries is not { } registries || !registries.MobEffects.TryGetNetworkId(effect, out int id) || !mount.Effects.TryGetValue(id, out EffectInstance? active))
            return false;

        amplifier = active.Amplifier;
        return true;
    }
}
