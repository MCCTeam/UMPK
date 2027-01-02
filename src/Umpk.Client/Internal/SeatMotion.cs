using Umpk.Game.Entities;
using Umpk.Geometry;

namespace Umpk.Client.Internal;

/// <summary>How far the pose of a vehicle moves its riders out of their usual seats: a horse that stands on its hind legs, a strider that bobs while it walks and a camel that sits. Runs once per tick of a ride, after the vehicle moved.</summary>
/// <remarks>The gait of a strider starts with the ride. The original client counts it from the moment the strider came into view, so the two can be apart by the height of one step.</remarks>
internal sealed class SeatMotion(int protocol)
{
    private const float RearingLift = 0.15F, RearingShift = 0.7F;
    private const float StrideHeight = 0.12F;
    private const int SittingDownTicks = 40, StandingUpTicks = 52;
    private const float SittingDrop = 1.43F, SittingRise = 0.2F;

    private float _rearing;
    private float _shownRearing;
    private float _gait;
    private float _stride;
    private Vec3d? _position;

    public void Reset()
    {
        _rearing = _shownRearing = _gait = _stride = 0F;
        _position = null;
    }

    /// <summary>Advances the animations of the vehicle.</summary>
    /// <param name="vehicle">The vehicle after its move.</param>
    /// <param name="rears">Whether it stands on its hind legs.</param>
    public void Tick(Entity vehicle, bool rears)
    {
        // The seat shows the value of the tick before.
        _shownRearing = _rearing;
        _rearing = rears
            ? MathF.Min(_rearing + ((1F - _rearing) * 0.4F + 0.05F), 1F)
            : MathF.Max(_rearing + ((0.8F * _rearing * _rearing * _rearing - _rearing) * 0.6F - 0.05F), 0F);

        Vec3d move = vehicle.Position.Subtract(_position ?? vehicle.Position);
        _position = vehicle.Position;
        _gait += (MathF.Min((float)Math.Sqrt(move.X * move.X + move.Z * move.Z) * 4F, 1F) - _gait) * 0.4F;
        _stride += _gait;
    }

    /// <summary>How far the rider is above its usual seat and towards the front of the vehicle, for a vehicle of the usual size.</summary>
    /// <param name="vehicle">The vehicle.</param>
    /// <param name="index">The place among the riders.</param>
    /// <param name="gameTime">The game time of this tick.</param>
    public (double Up, double Ahead) Shift(Entity vehicle, int index, long gameTime)
    {
        if (!vehicle.Type.Id.IsMinecraft)
            return default;

        return vehicle.Type.Id.Path switch
        {
            "horse" or "donkey" or "mule" or "skeleton_horse" or "zombie_horse" => (RearingLift * _shownRearing, -RearingShift * _shownRearing),
            "strider" when !RidingProfile.IsBaby(vehicle, protocol) => (StrideHeight * MathF.Cos(_stride * 1.5F) * 2F * MathF.Min(0.25F, _gait), 0.0),
            "camel" or "camel_husk" when RidingProfile.CamelPose(vehicle, protocol) is { } changedAt => (CamelLift(changedAt, gameTime, index == 0) * RidingProfile.CamelAge(vehicle, protocol), 0.0),
            _ => default,
        };
    }

    /// <summary>The height of a seat on a camel that sits or is on its way, compared with a camel that stands. The front and the back of the camel go down and up at different times.</summary>
    private static double CamelLift(long changedAt, long gameTime, bool front)
    {
        const float drop = SittingDrop - SittingRise;
        bool sits = changedAt < 0;
        long since = Math.Max(gameTime - Math.Abs(changedAt), 0);
        if (since >= (sits ? SittingDownTicks : StandingUpTicks))
            return sits ? -drop : 0.0;

        (int half, float bend) = sits ? (28, front ? 0.5F : 0.1F) : front ? (24, 0.6F) : (32, 0.35F);
        bool first = since < half;
        float share = first ? (float)since / half : (float)(since - half) / ((sits ? SittingDownTicks : StandingUpTicks) - half);

        // Both ways pass the same bend, which is a share of the way down.
        float bent = bend * drop;
        return sits
            ? first ? -share * bent : -float.Lerp(bent, drop, share)
            : first ? -float.Lerp(drop, drop - bent, share) : -(1F - share) * (drop - bent);
    }
}
