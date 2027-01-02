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
        // The animal course lies over the boat courses.
        private const int Pasture = 180;

        /// <summary>Drives a saddled animal over flat ground, up a step of one block, through water one block deep and against a wall. A horse also jumps, and a pig gets a boost.</summary>
        internal async Task DriveAnimalAsync(string type)
        {
            await SendAsync($"fill -8 {Pasture - 2} -15 8 {Pasture + 5} 14 minecraft:glass");
            await SendAsync($"fill -7 {Pasture} -14 7 {Pasture + 5} 13 minecraft:air");
            await SendAsync($"fill -7 {Pasture} 0 7 {Pasture} 2 minecraft:glass");
            await SendAsync($"fill -7 {Pasture - 1} 5 7 {Pasture - 1} 8 minecraft:water");
            bool pig = type == "pig";
            if (pig)
            {
                await SendAsync($"clear {Name}");
                await SendAsync($"give {Name} minecraft:carrot_on_a_stick");
            }

            string saddle = Protocol >= 766 ? "{id:\"minecraft:saddle\",count:1}" : "{id:\"minecraft:saddle\",Count:1b}";
            string data = (pig ? "" : "Tame:1b,") + (Protocol >= 770 ? $"equipment:{{saddle:{saddle}}}" : pig ? "Saddle:1b" : $"SaddleItem:{saddle}");
            await SendAsync($"tp {Name} 0.5 {Pasture} -13.5 0 0");
            await Task.Delay(700, Token);
            Entity animal = await MountAsync(type, new Vec3d(0.5, Pasture, -12.5), data);
            await Task.Delay(700, Token);
            int before = Corrections();
            double highest = 0;

            await LeadToAsync(animal, new Vec3d(-4.5, Pasture, -5.5));
            if (pig)
                await Client.Actions.Interaction.UseItemAsync(ct: Token);
            else
            {
                await SteerAsync(new MovementInput { Forward = true, Jump = true });
                await Task.Delay(450, Token);
                await SteerAsync(new MovementInput { Forward = true });
                await UntilAsync(
                    () =>
                    {
                        highest = Math.Max(highest, animal.Position.Y - Pasture);
                        return highest > 0.8 && animal.OnGround;
                    },
                    "the animal jumped and landed");
                Note($"{type} jumped {highest:F2} blocks");
            }

            await LeadToAsync(animal, new Vec3d(3.5, Pasture, 3.8));
            await LeadToAsync(animal, new Vec3d(1.5, Pasture, 11.0));
            await Client.Actions.Movement.SetRotationAsync(0, 0, Token);
            await Task.Delay(1500, Token);

            // The animal stays pressed against the wall, where its place no longer changes.
            Vec3d place = await Client.InvokeAsync(_ => animal.Position, Token);
            Note($"{type} stands at {place}, on ground {animal.OnGround}; {Corrections() - before} corrections");
            Assert.Equal(before, Corrections());
            Vec3d server = await ServerPositionAsync(_summoned!);
            Assert.True((server - place).Length() < 1E-4, $"server {server}, client {place}");
            await AssertServerPositionAsync(0.01);
            await SteerAsync(MovementInput.None);
            await Client.Actions.Movement.DismountAsync(Token);
            Assert.Null(Self.Vehicle);
            if (pig)
                await SendAsync($"clear {Name}");
            await CleanAsync();
        }

        /// <summary>Turns the player toward the target on every look, which an animal follows, and holds the forward key until the animal is there.</summary>
        private async Task LeadToAsync(Entity animal, Vec3d target)
        {
            await SteerAsync(new MovementInput { Forward = true });
            await UntilAsync(
                async () =>
                {
                    Vec3d way = target - await Client.InvokeAsync(_ => animal.Position, Token);
                    await Client.Actions.Movement.SetRotationAsync((float)(Math.Atan2(-way.X, way.Z) * 180 / Math.PI), 0, Token);
                    return Math.Sqrt(way.X * way.X + way.Z * way.Z) < 1;
                },
                $"the animal reached {target}");
            Note($"{animal.Type.Id.Path} reached {animal.Position}, speed {animal.Velocity.Multiply(1, 0, 1).Length():F3}");
        }
    }
}
