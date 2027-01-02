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

    private const int SaddleSlot = 770, FasterZombieHorse = 774, AgeLock = 775;
    private const int OffHandSlot = 45;
    private const sbyte SaddledFlag = 0x04, StandingFlag = 0x20;

    private static readonly Identifier s_speed = Identifier.Minecraft("movement_speed"), s_jump = Identifier.Minecraft("jump_strength"),
        s_gravity = Identifier.Minecraft("gravity"), s_step = Identifier.Minecraft("step_height"), s_scale = Identifier.Minecraft("scale"),
        s_friction = Identifier.Minecraft("friction_modifier"), s_airDrag = Identifier.Minecraft("air_drag_modifier"), s_bounciness = Identifier.Minecraft("bounciness"),
        s_waterEfficiency = Identifier.Minecraft("water_movement_efficiency"), s_efficiency = Identifier.Minecraft("movement_efficiency"),
        s_jumpBoost = Identifier.Minecraft("jump_boost"), s_slowFalling = Identifier.Minecraft("slow_falling"), s_levitation = Identifier.Minecraft("levitation"), s_dolphinsGrace = Identifier.Minecraft("dolphins_grace");

    private readonly int _protocol = services.Version.Version.Protocol;
    private bool? _standing;
    private int? _boost;

    /// <summary>Whether this client moves the animal when the local player sits on it. The animal needs a saddle, and a pig also a player with the carrot on a stick.</summary>
    public bool CanSteer(Entity mount)
    {
        if (_protocol < FirstKnownSpeed || KindOf(mount) is not { } kind || !IsSaddled(mount, kind) || IsBaby(mount))
            return false;

        return kind != MountKind.Pig || HoldsCarrotOnAStick();
    }

    /// <summary>Starts the simulation of an animal.</summary>
    public MountPhysics Board(Entity mount, IPhysicsWorldView world, PhysicsProfile profile)
    {
        // Animals meet the same solid entities as the player, so its own view serves them.
        (float width, float height) = Size(mount);
        var body = new MountPhysics(world, profile, MountRules.ForProtocol(_protocol), KindOf(mount)!.Value, width, height);
        body.Reset(mount.Position, mount.Yaw);
        body.SetOnGround(mount.OnGround);
        _standing = null;
        _boost = ReadBoost(mount);
        return body;
    }

    /// <summary>Hands the attributes, the effects and the changed states of the animal to its simulation.</summary>
    public void Observe(Entity mount, MountPhysics body, bool ultraWarm)
    {
        AttributeMap attributes = mount.Attributes;
        (double speed, double jump) = Defaults(mount);
        body.SetAttributes(new MountAttributes(
            attributes.GetValueOrDefault(s_speed, speed),
            attributes.GetValueOrDefault(s_jump, jump),
            attributes.GetValueOrDefault(s_gravity, PhysicsConstants.DefaultGravity),
            attributes.GetValueOrDefault(s_step, 1.0),
            attributes.GetValueOrDefault(s_scale, 1.0)));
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
        bool standing = KindOf(mount) != MountKind.Pig && (Flags(mount) & StandingFlag) != 0;
        if (standing != _standing)
            body.SetStanding(standing);
        _standing = standing;

        int? boost = ReadBoost(mount);
        if (boost is { } ticks && boost != _boost)
            body.Boost(ticks);
        _boost = boost;
    }

    /// <summary>The speed and jump strength that the original game gives the type. Its server names an attribute only after something touched it, so most pigs and some horses arrive without one.</summary>
    private (double Speed, double Jump) Defaults(Entity mount) => mount.Type.Id.Path switch
    {
        "pig" => (0.25, 0.0),
        "donkey" or "mule" => (0.175F, 0.5),
        "skeleton_horse" => (0.2F, 0.7),
        "zombie_horse" when _protocol < FasterZombieHorse => (0.2F, 0.7),
        _ => (0.225F, 0.7),
    };

    private static (float Width, float Height) Size(Entity mount) => mount.Type.Id.Path switch
    {
        "pig" => (0.9F, 0.9F),
        "donkey" => (1.3964844F, 1.5F),
        _ => (1.3964844F, 1.6F),
    };

    private static MountKind? KindOf(Entity mount) => !mount.Type.Id.IsMinecraft ? null : mount.Type.Id.Path switch
    {
        "horse" or "donkey" or "mule" or "zombie_horse" => MountKind.Horse,
        "skeleton_horse" => MountKind.SkeletonHorse,
        "pig" => MountKind.Pig,
        _ => null,
    };

    // The animal's own metadata follows the baby flag and, from 26.1, the age lock.
    private int OwnIndex => RidingProfile.BabyIndex(_protocol) + (_protocol >= AgeLock ? 2 : 1);

    private bool IsBaby(Entity mount) => mount.Metadata.TryGet(RidingProfile.BabyIndex(_protocol), out MetadataValue value) && value.Kind == MetadataValueKind.Boolean && value.AsBoolean();

    private sbyte Flags(Entity mount) => mount.Metadata.TryGet(OwnIndex, out MetadataValue value) && value.Kind == MetadataValueKind.Byte ? value.AsByte() : (sbyte)0;

    private bool IsSaddled(Entity mount, MountKind kind)
    {
        if (_protocol >= SaddleSlot)
            return mount.TryGetEquipment(EquipmentSlot.Saddle, out IMetadataSlot? saddle) && saddle is { IsEmpty: false };

        return kind == MountKind.Pig
            ? mount.Metadata.TryGet(OwnIndex, out MetadataValue value) && value.Kind == MetadataValueKind.Boolean && value.AsBoolean()
            : (Flags(mount) & SaddledFlag) != 0;
    }

    private int? ReadBoost(Entity mount) => KindOf(mount) == MountKind.Pig
        && mount.Metadata.TryGet(OwnIndex + (_protocol >= SaddleSlot ? 0 : 1), out MetadataValue value) && value.Kind == MetadataValueKind.VarInt ? value.AsVarInt() : null;

    private bool HoldsCarrotOnAStick()
    {
        if (!services.State.Features.Inventory)
            return false;

        InventoryState inventory = services.State.Inventory;
        return IsStick(PlayerInventorySnapshot.ResolveHeldItem(inventory.PlayerSlots, services.State.Self.HeldSlot)) || inventory.PlayerSlots.Count > OffHandSlot && IsStick(inventory.PlayerSlots[OffHandSlot]);

        static bool IsStick(ItemStack stack) => !stack.IsEmpty && stack.Item.Id == Identifier.Minecraft("carrot_on_a_stick");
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
