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

        /// <summary>Drives a saddled animal over flat ground, up a step of one block, through water one block deep and against a wall. A horse also jumps, a camel sprints and dashes, and a pig gets a boost. A strider has lava in place of the ground and the water.</summary>
        internal async Task DriveAnimalAsync(string type, bool sits = false)
        {
            await SendAsync($"fill -8 {Pasture - 2} -15 8 {Pasture + 5} 14 minecraft:glass");
            await SendAsync($"fill -7 {Pasture} -14 7 {Pasture + 5} 13 minecraft:air");
            await SendAsync($"fill -7 {Pasture} 0 7 {Pasture} 2 minecraft:glass");
            await SendAsync($"fill -7 {Pasture - 1} 5 7 {Pasture - 1} 8 minecraft:water");
            if (type == "strider")
            {
                await SendAsync($"fill -7 {Pasture - 1} -12 7 {Pasture - 1} -4 minecraft:lava");
                await SendAsync($"fill -7 {Pasture - 1} 5 7 {Pasture - 1} 8 minecraft:lava");
            }

            string? stick = type switch { "pig" => "carrot_on_a_stick", "strider" => "warped_fungus_on_a_stick", _ => null };
            bool camel = type is "camel" or "camel_husk";
            string saddle = Protocol >= 766 ? "{id:\"minecraft:saddle\",count:1}" : "{id:\"minecraft:saddle\",Count:1b}";
            string data = (stick is null ? "Tame:1b," : "") + (sits ? "LastPoseTick:-1L," : "") + (Protocol >= 770 ? $"equipment:{{saddle:{saddle}}}" : stick is null ? $"SaddleItem:{saddle}" : "Saddle:1b");
            await SendAsync($"tp {Name} 0.5 {Pasture} -13.5 0 0");
            await Task.Delay(700, Token);
            Entity animal = await MountAsync(type, new Vec3d(0.5, Pasture, -12.5), data, stick);
            await Task.Delay(700, Token);
            int before = Corrections();
            double highest = 0;

            await LeadToAsync(animal, new Vec3d(-4.5, Pasture, -5.5), sprint: camel);
            if (stick is not null)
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
                        return highest > (camel ? 0.3 : 0.8) && animal.OnGround;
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
            if (sits && Protocol >= 768)
                Note($"the server has the rider at {await ServerPositionAsync(Name)}, the client at {Self.Position}");
            else
                await AssertSeatAsync();
            await LeaveAsync();
        }

        /// <summary>Flies a happy ghast through the air or swims a nautilus through water: up, down and around to three places and against a wall. A nautilus also dashes.</summary>
        internal async Task FlyAsync(string type)
        {
            bool ghast = type == "happy_ghast";
            await SendAsync($"fill -8 {Pasture - 2} -15 8 {Pasture + 11} 14 minecraft:glass");
            await SendAsync($"fill -7 {Pasture} -14 7 {Pasture + 10} 13 minecraft:{(ghast ? "air" : "water")}");
            await SendAsync($"tp {Name} 0.5 {Pasture} -13.5 0 0");
            await Task.Delay(700, Token);
            string data = ghast ? "equipment:{body:{id:\"minecraft:white_harness\",count:1}}" : "Owner:[I;1,2,3,4],equipment:{saddle:{id:\"minecraft:saddle\",count:1}}";
            Entity animal = await MountAsync(type, new Vec3d(0.5, Pasture, ghast ? -10.5 : -12.5), data);
            await Task.Delay(700, Token);
            int before = Corrections();
            if (ghast)
            {
                await SteerAsync(new MovementInput { Jump = true });
                await UntilAsync(() => animal.Position.Y > Pasture + 2, "the ghast rose");
            }

            await FlyToAsync(animal, new Vec3d(-4, Pasture + 5, -4));
            if (!ghast)
            {
                await SteerAsync(new MovementInput { Jump = true });
                await Task.Delay(700, Token);
                await SteerAsync(MovementInput.None);
                double fastest = 0;
                await UntilAsync(() => (fastest = Math.Max(fastest, animal.Velocity.Length())) > 0.5, "the nautilus dashed");
                await Task.Delay(500, Token);
            }

            await FlyToAsync(animal, new Vec3d(4, Pasture + 1, 3));
            await FlyToAsync(animal, new Vec3d(0, Pasture + 4, 10));
            await Client.Actions.Movement.SetRotationAsync(0, 0, Token);
            await Task.Delay(4000, Token);
            await RestAsync(animal);
            Vec3d place = await Client.InvokeAsync(_ => animal.Position, Token);
            Note($"{type} stays at {place}; {Corrections() - before} corrections");
            Assert.Equal(before, Corrections());
            Vec3d server = await ServerPositionAsync(_summoned!);
            Assert.True((server - place).Length() < 1E-3, $"server {server}, client {place}");
            await AssertServerPositionAsync(0.01);
            await LeaveAsync();
        }

        private async Task FlyToAsync(Entity animal, Vec3d target)
        {
            await SteerAsync(new MovementInput { Forward = true });
            await UntilAsync(
                async () =>
                {
                    Vec3d way = target - await Client.InvokeAsync(_ => animal.Position, Token);
                    double flat = Math.Sqrt(way.X * way.X + way.Z * way.Z);
                    await Client.Actions.Movement.SetRotationAsync((float)(Math.Atan2(-way.X, way.Z) * 180 / Math.PI), (float)(-Math.Atan2(way.Y, flat) * 180 / Math.PI), Token);
                    return way.Length() < 1.5;
                },
                $"the animal reached {target}");
            Note($"{animal.Type.Id.Path} reached {animal.Position}, speed {animal.Velocity.Length():F3}");
        }

        private async Task LeaveAsync()
        {
            await SteerAsync(MovementInput.None);
            await Client.Actions.Movement.DismountAsync(Token);
            Assert.Null(Self.Vehicle);
            await SendAsync($"clear {Name}");
            await CleanAsync();
        }

        /// <summary>Turns the player toward the target on every look, which an animal follows, and holds the forward key until the animal is there.</summary>
        private async Task LeadToAsync(Entity animal, Vec3d target, bool sprint = false)
        {
            await SteerAsync(new MovementInput { Forward = true, Sprint = sprint });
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
