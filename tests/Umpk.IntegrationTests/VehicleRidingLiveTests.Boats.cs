using Umpk.Client.Events;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.IntegrationTests;

public sealed partial class VehicleRidingLiveTests
{
    private sealed partial class Session
    {
        // The boat courses lie over the platform, between walls of glass.
        private const int Course = 170;

        /// <summary>Drives a boat to two targets on water, holds it against a wall and lets it come to rest.</summary>
        internal async Task DriveOverWaterAsync()
        {
            await SendAsync($"fill -8 {Course - 3} -15 2 {Course + 1} 14 minecraft:glass");
            await SendAsync($"fill -7 {Course - 2} -14 1 {Course - 1} 13 minecraft:water");
            await SendAsync($"fill -7 {Course} -14 1 {Course + 1} 13 minecraft:air");
            Entity boat = await BoardAsync(Protocol switch { >= 768 => "bamboo_raft", _ => "boat" }, new Vec3d(0.5, Course, -12.5));
            int before = Corrections();
            await DriveToAsync(boat, new Vec3d(-4.5, Course, 2.5));
            await DriveToAsync(boat, new Vec3d(0.5, Course, 8.5));
            await SteerAsync(new MovementInput { Forward = true });
            await Task.Delay(2500, Token);
            await SteerAsync(new MovementInput { Back = true, Left = true });
            await Task.Delay(1500, Token);
            await FinishDriveAsync(boat, before);
        }

        /// <summary>Drives a boat over ice, down a step of one block and into a wall.</summary>
        internal async Task DriveOverIceAsync()
        {
            await SendAsync($"fill 4 {Course - 3} -15 12 {Course + 1} 14 minecraft:glass");
            await SendAsync($"fill 5 {Course - 1} -14 11 {Course + 1} 13 minecraft:air");
            await SendAsync($"fill 5 {Course - 1} -14 11 {Course - 1} 4 minecraft:packed_ice");
            Entity boat = await BoardAsync(Protocol switch { >= 768 => "oak_chest_boat", >= 759 => "chest_boat", _ => "boat" }, new Vec3d(8.5, Course, -12.5));
            int before = Corrections();
            await SteerAsync(new MovementInput { Forward = true });
            await UntilAsync(() => boat.Position.Z > 10 && boat.Position.Y < Course - 0.5, "the boat crossed the ice and took the step");
            await Task.Delay(1000, Token);
            await SteerAsync(new MovementInput { Back = true, Right = true });
            await Task.Delay(1000, Token);
            await FinishDriveAsync(boat, before);
        }

        private async Task<Entity> BoardAsync(string type, Vec3d place)
        {
            await SendAsync(FormattableString.Invariant($"tp {Name} {place.X} {place.Y + 1} {place.Z - 1} 0 0"));
            await Task.Delay(700, Token);
            Entity boat = await MountAsync(type, place, "");
            await Task.Delay(700, Token);
            return boat;
        }

        private async Task DriveToAsync(Entity boat, Vec3d target)
        {
            double nearest = double.MaxValue;
            await UntilAsync(
                async () =>
                {
                    Vec3d way = target - await Client.InvokeAsync(_ => boat.Position, Token);
                    double distance = Math.Sqrt(way.X * way.X + way.Z * way.Z);
                    nearest = Math.Min(nearest, distance);
                    double turn = Math.IEEERemainder(Math.Atan2(-way.X, way.Z) * 180 / Math.PI - boat.Yaw, 360);
                    await Client.Actions.Movement.SteerVehicleAsync(
                        new MovementInput { Forward = Math.Abs(turn) < 45, Left = turn < -8, Right = turn > 8 }, Token);
                    return distance < 1.2;
                },
                $"the boat reached {target}");
            Note($"{boat.Type.Id.Path} reached {boat.Position}, speed {boat.Velocity.Length():F3}");
        }

        private async Task FinishDriveAsync(Entity boat, int before)
        {
            await SteerAsync(MovementInput.None);
            await RestAsync(boat);
            await Task.Delay(500, Token);
            Vec3d place = await Client.InvokeAsync(_ => boat.Position, Token);
            Note($"{boat.Type.Id.Path} rests at {place}, yaw {boat.Yaw}, on ground {boat.OnGround}; {Corrections() - before} corrections");
            Assert.Equal(before, Corrections());
            if (Modern)
            {
                Vec3d server = await ServerPositionAsync(_summoned!);
                Assert.True((server - place).Length() < 1E-4, $"server {server}, client {place}");
            }

            await AssertServerPositionAsync(0.01);
            await Client.Actions.Movement.DismountAsync(Token);
            Assert.Null(Self.Vehicle);
            await CleanAsync();
        }

        private Task SteerAsync(MovementInput keys) => Client.Actions.Movement.SteerVehicleAsync(keys, Token);

        /// <summary>The corrections that arrived and the complaints of the server about the vehicle.</summary>
        private int Corrections() => _vehicleCorrections
            + _server.LogText.Split('\n').Count(static line => line.Contains("moved wrongly", StringComparison.Ordinal) || line.Contains("moved too quickly", StringComparison.Ordinal));
    }
}
