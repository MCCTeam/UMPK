using Umpk.Game.Entities;
using Umpk.Geometry;

namespace Umpk.Client.Internal;

/// <summary>When the sneak key slows the steer input of a passenger.</summary>
internal enum SneakSlowdown
{
    /// <summary>A passenger is never slowed.</summary>
    Never,

    /// <summary>In the tick of the key press.</summary>
    AtOnce,

    /// <summary>One tick after the key press, because the slowdown follows the crouching state.</summary>
    NextTick,
}

/// <summary>What the original client of one version does while the local player rides.</summary>
/// <param name="Protocol">The protocol whose seats apply.</param>
/// <param name="Sneaking">When sneaking slows the input of the steer packet.</param>
/// <param name="PositionPacketDismounts">Whether every position packet takes the player off its vehicle (1.16 to 1.16.5). The 1.17 to 1.19.3 packet carries a flag for that.</param>
/// <param name="PositionPacketMovesPassenger">Whether a position packet moves a passenger. From 1.21.2 a passenger only confirms it.</param>
/// <param name="BoatTurnsNewRider">Whether a boat turns a player that gets on to its own yaw (1.18.2+).</param>
/// <param name="HorseTurnsNewRider">Whether a horse or a relative of it turns a player that gets on to its own view (1.21.9+).</param>
/// <param name="BoatLimitsYaw">Whether a boat keeps its riders within 105 degrees of its yaw (1.9+).</param>
/// <param name="SteersBoats">Whether the client moves the boat that its player steers (1.9+). Recordings of the original client prove the rules from 1.14.4 on.</param>
/// <param name="SeatsAfterReport">Whether the client reports the yaw from before the seat turned the player (until 26.2). Later clients report after all entities moved.</param>
/// <param name="ReportsSprint">Whether the client reports the sprint of a player that steers (1.19.3+).</param>
/// <param name="SprintsOnEveryVehicle">Whether the sprint key works on every vehicle (until 1.19.3) and not only on a camel.</param>
/// <param name="SprintNeedsWillingVehicle">Whether a sprint from before the ride ends at once on a vehicle that cannot sprint (1.21.4+). Before, it lasts until the forward key goes up.</param>
/// <param name="StepsOnTopOfVehicle">Whether the client itself puts a player that gets off on top of the vehicle (1.8).</param>
internal readonly record struct RidingProfile(
    int Protocol,
    SneakSlowdown Sneaking,
    bool PositionPacketDismounts,
    bool PositionPacketMovesPassenger,
    bool BoatTurnsNewRider,
    bool HorseTurnsNewRider,
    bool BoatLimitsYaw,
    bool SteersBoats,
    bool SeatsAfterReport,
    bool ReportsSprint,
    bool SprintsOnEveryVehicle,
    bool SprintNeedsWillingVehicle,
    bool StepsOnTopOfVehicle)
{
    // Through 1.20.1 the seat is a share of the vehicle's height minus the player's riding offset. From 1.20.2 the player's vehicle attachment point, .6 over its feet, meets the top of the vehicle.
    private const int AttachmentPoints = 764;
    private const int SignedCamelPose = 762, AgeLock = 775;
    private const double PlayerAttachment = 0.6;
    private const double LegacyRiderOffset = -0.35;
    private const double LegacySeatShare = 0.75;

    private const float BoatYawLimit = 105F;
    private const double BoatFrontSeat = 0.2, BoatBackSeat = -0.6;
    private const double CamelBackSeat = -0.7, CamelBackShare = -1.4;
    private const double LegacyBoatSideways = 0.4;
    private const sbyte SmallStand = 0x01, MarkerStand = 0x10;

    private static readonly Identifier s_scale = Identifier.Minecraft("scale");

    public static RidingProfile ForProtocol(int protocol) => new(
        protocol,
        protocol switch { < 573 => SneakSlowdown.AtOnce, < AttachmentPoints => SneakSlowdown.NextTick, _ => SneakSlowdown.Never },
        PositionPacketDismounts: protocol is >= 735 and < 755,
        PositionPacketMovesPassenger: protocol < 768,
        BoatTurnsNewRider: protocol >= 758,
        HorseTurnsNewRider: protocol >= 773,
        BoatLimitsYaw: protocol >= 107,
        SteersBoats: protocol >= 107,
        SeatsAfterReport: protocol < 777,
        ReportsSprint: protocol >= 761,
        SprintsOnEveryVehicle: protocol < 762,
        SprintNeedsWillingVehicle: protocol >= 769,
        StepsOnTopOfVehicle: protocol < 107);

    /// <summary>The metadata index of the baby flag of ageable mobs, zombies and zoglins. A piglin has it one later from 1.16.2.</summary>
    public static int BabyIndex(int protocol) => protocol switch
    {
        < 107 => 12,
        < 210 => 11,
        < 477 => 12,
        < 573 => 14,
        < 755 => 15,
        _ => 16,
    };

    /// <summary>The index of the first metadata value that an animal type adds: it follows the baby flag and, from 26.1, the age lock.</summary>
    public static int OwnIndex(int protocol) => BabyIndex(protocol) + (protocol >= AgeLock ? 2 : 1);

    /// <summary>The index of the game time at which a camel last sat down, as a negative number, or stood up.</summary>
    public static int CamelPoseIndex(int protocol) => OwnIndex(protocol) + 2;

    /// <summary>The game time at which a camel last sat down, as a negative number, or stood up, or null for the camel of 1.19.3, which says it in another way.</summary>
    public static long? CamelPose(Entity camel, int protocol) => protocol < SignedCamelPose ? null
        : camel.Metadata.TryGet(CamelPoseIndex(protocol), out MetadataValue value) && value.Kind == MetadataValueKind.VarLong ? value.AsVarLong() : 0L;

    /// <summary>The size of a camel's pose, which a young one has smaller.</summary>
    public static double CamelAge(Entity camel, int protocol) => !IsBaby(camel, protocol) ? 1.0 : protocol < AgeLock ? 0.45F : 0.6F;

    /// <summary>Whether the server says that a horse stands on its hind legs.</summary>
    public static bool IsRearing(Entity horse, int protocol)
    {
        if (!horse.Metadata.TryGet(protocol < 107 ? 16 : OwnIndex(protocol), out MetadataValue value))
            return false;

        int flags = value.Kind switch { MetadataValueKind.VarInt => value.AsVarInt(), MetadataValueKind.Byte => value.AsByte(), _ => 0 };
        return (flags & (protocol < 315 ? 0x40 : 0x20)) != 0;
    }

    /// <summary>Whether a happy ghast keeps still, which it does while a player stands on it.</summary>
    public static bool KeepsStill(Entity ghast, int protocol) => ghast.Metadata.TryGet(OwnIndex(protocol) + 1, out MetadataValue value) && value.Kind == MetadataValueKind.Boolean && value.AsBoolean();

    /// <summary>Whether an ageable mob is young.</summary>
    public static bool IsBaby(Entity mob, int protocol) => mob.Metadata.TryGet(BabyIndex(protocol), out MetadataValue value) && value.Kind == MetadataValueKind.Boolean && value.AsBoolean();

    /// <summary>Whether the client simulates this vehicle when the local player has its front seat.</summary>
    public bool CanSteer(Entity vehicle) => SteersBoats && IsBoat(vehicle);

    public static bool IsBoat(Entity vehicle) => vehicle.Type.Id.IsMinecraft
        && (vehicle.Type.Id.Path.EndsWith("boat", StringComparison.Ordinal) || vehicle.Type.Id.Path.EndsWith("raft", StringComparison.Ordinal));

    /// <summary>Whether the original game derives this vehicle from its horse.</summary>
    public static bool IsHorseLike(Entity vehicle) => vehicle.Type.Id.IsMinecraft
        && vehicle.Type.Id.Path is "horse" or "donkey" or "mule" or "skeleton_horse" or "zombie_horse" or "llama" or "trader_llama" or "camel" or "camel_husk";

    /// <summary>The distance from the vehicle's position to the feet of the player in one of its seats.</summary>
    /// <param name="vehicle">The vehicle, whose yaw turns the seat.</param>
    /// <param name="index">The player's place among the riders.</param>
    /// <param name="riders">The number of riders, which moves the first seat of a boat.</param>
    /// <param name="riderScale">The player's own scale attribute.</param>
    /// <param name="shift">How far the pose of the vehicle moves the seat.</param>
    public Vec3d SeatOffset(Entity vehicle, int index, int riders, double riderScale, (double Up, double Ahead) shift = default)
    {
        (double x, double y, double z) = AdultOrBabySeat(vehicle);
        string path = vehicle.Type.Id.IsMinecraft ? vehicle.Type.Id.Path : string.Empty;
        if (IsBoat(vehicle))
            (x, z) = Protocol < 107 ? (LegacyBoatSideways, 0) : riders > 1 ? (0, index == 0 ? BoatFrontSeat : BoatBackSeat) : (x, z);
        else if (path is "camel" or "camel_husk" && index > 0)
            z = Protocol < AttachmentPoints ? CamelBackSeat : z * CamelBackShare;
        else if (path == "happy_ghast" && index > 0)
            (x, z) = (index % 4) switch { 1 => (-z, 0.0), 2 => (0.0, -z), 3 => (z, 0.0), _ => (0.0, z) };

        y += shift.Up;
        z += shift.Ahead;
        if (Protocol >= AttachmentPoints)
        {
            double scale = vehicle.Attributes.GetValueOrDefault(s_scale, 1.0);
            if (path == "happy_ghast")
                scale = Math.Min(scale, 1.0);

            (x, y, z) = (x * scale, (y + PlayerAttachment) * scale - PlayerAttachment * riderScale, z * scale);
        }

        (double sin, double cos) = Math.SinCos(vehicle.Yaw * Math.PI / 180.0);
        return new Vec3d(x * cos - z * sin, y, x * sin + z * cos);
    }

    /// <summary>Keeps the player's yaw near the one of a boat, as the boat's own rider placement does.</summary>
    public float LimitYaw(Entity vehicle, float yaw)
    {
        if (!BoatLimitsYaw || !IsBoat(vehicle))
            return yaw;

        float turned = WrapDegrees(yaw - vehicle.Yaw);
        return yaw + Math.Clamp(turned, -BoatYawLimit, BoatYawLimit) - turned;
    }

    /// <summary>Where the 1.8 client puts a player that gets off: on top of the vehicle.</summary>
    public Vec3d OnTopOf(Entity vehicle) => vehicle.Position.Add(0, Height(vehicle), 0);

    private (double X, double Y, double Z) AdultOrBabySeat(Entity vehicle)
    {
        string path = vehicle.Type.Id.IsMinecraft ? vehicle.Type.Id.Path : string.Empty;
        switch (path)
        {
            case "slime" or "magma_cube":
                int size = SlimeSize(vehicle);
                double height = SlimeEdge * size;
                return (0, Protocol < AttachmentPoints ? LegacySeat(height) : height - 0.015625 * size - PlayerAttachment, 0);
            case "armor_stand":
                return (0, TopSeat(Height(vehicle)), 0);
            case "horse" when Protocol is >= 107 and < 315:
                // The variant says which horse it is: 1 a donkey and 4 a skeleton horse.
                double lower = vehicle.Metadata.TryGet(BabyIndex(Protocol) + 2, out MetadataValue variant) && variant.Kind == MetadataValueKind.VarInt
                    ? variant.AsVarInt() switch { 1 => 0.25, 4 => 0.1875, _ => 0 } : 0;
                return (0, LegacySeat(IsBaby(vehicle, path) ? 0.8 : 1.6) - lower, 0);
        }

        if (!RidingSeats.TryGet(path, Protocol, out RidingSeats.Seat seat))
            return (0, TopSeat(vehicle.Type.Value.Height), 0);

        return seat.BabyY is { } babyY && IsBaby(vehicle, path) ? (0, babyY, seat.BabyZ) : (0, seat.Y, seat.Z);
    }

    /// <summary>The edge of a slime or magma cube of size one.</summary>
    public double SlimeEdge => Protocol switch { < 477 => 0.51, < 766 => 0.5202, _ => 0.52 };

    /// <summary>The size of a slime or magma cube. Its place follows the baby flag and the age lock since slimes have an age (26.2).</summary>
    public int SlimeSize(Entity slime) => slime.Metadata.TryGet(Protocol switch { < 107 => 16, >= 776 => 18, _ => BabyIndex(Protocol) }, out MetadataValue raw)
        ? Math.Max(raw.Kind switch { MetadataValueKind.VarInt => raw.AsVarInt(), MetadataValueKind.Byte => raw.AsByte(), _ => 1 }, 1) : 1;

    /// <summary>Whether an entity is the young of a type that has young.</summary>
    public bool IsYoung(Entity entity) => entity.Type.Id.IsMinecraft && RidingSeats.TryGet(entity.Type.Id.Path, Protocol, out RidingSeats.Seat seat) && seat.BabyY is not null && IsBaby(entity, entity.Type.Id.Path);

    private double TopSeat(double height) => Protocol < AttachmentPoints ? LegacySeat(height) : height - PlayerAttachment;

    private static double LegacySeat(double height) => height * LegacySeatShare + LegacyRiderOffset;

    private double Height(Entity vehicle)
    {
        if (vehicle.Type.Id.IsMinecraft && vehicle.Type.Id.Path == "armor_stand")
        {
            int flags = vehicle.Metadata.TryGet(Protocol < 107 ? 10 : BabyIndex(Protocol) - 1, out MetadataValue value) && value.Kind == MetadataValueKind.Byte ? value.AsByte() : 0;
            return (flags & MarkerStand) != 0 ? 0 : (flags & SmallStand) != 0 ? 0.9875 : 1.975;
        }

        // A seat at the usual share of the height gives the height back. The vehicles with their own seat height follow.
        return vehicle.Type.Id.Path switch
        {
            "boat" => 0.6,
            "spider" => 0.9,
            "cave_spider" => 0.5,
            "chicken" => 0.7,
            string path when path.EndsWith("minecart", StringComparison.Ordinal) => 0.7,
            _ => (AdultOrBabySeat(vehicle).Y - LegacyRiderOffset) / LegacySeatShare,
        };
    }

    private bool IsBaby(Entity vehicle, string path)
    {
        int index = BabyIndex(Protocol) + (path == "piglin" && Protocol >= 751 ? 1 : 0);
        if (!vehicle.Metadata.TryGet(index, out MetadataValue value))
            return false;

        return value.Kind switch
        {
            MetadataValueKind.Boolean => value.AsBoolean(),

            // 1.8 counts an ageable mob's age below zero while it is young, and marks a young zombie with one.
            MetadataValueKind.Byte when Protocol < 107 => path is "zombie" or "zombified_piglin" ? value.AsByte() == 1 : value.AsByte() < 0,
            _ => false,
        };
    }

    private static float WrapDegrees(float degrees)
    {
        float wrapped = degrees % 360F;
        return wrapped >= 180F ? wrapped - 360F : wrapped < -180F ? wrapped + 360F : wrapped;
    }
}
