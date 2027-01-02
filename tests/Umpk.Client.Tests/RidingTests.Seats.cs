using System.Globalization;
using System.IO.Compression;
using Umpk.Client.Internal;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A seat that moves with the pose of the vehicle.</summary>
public sealed partial class RidingTests
{
    /// <summary>Replays the recorded rides and compares the place of each rider. The recordings are those of <c>VanillaMountTests</c>, whose last columns hold the riders after <c>positionRider</c>.</summary>
    [Theory]
    [InlineData(736, "1.16.1")]
    [InlineData(754, "1.16.5")]
    [InlineData(758, "1.18.2")]
    [InlineData(760, "1.19.2")]
    [InlineData(762, "1.19.4")]
    [InlineData(763, "1.20.1")]
    [InlineData(764, "1.20.2")]
    [InlineData(765, "1.20.4")]
    [InlineData(766, "1.20.6")]
    [InlineData(767, "1.21.1")]
    [InlineData(768, "1.21.3")]
    [InlineData(769, "1.21.4")]
    [InlineData(770, "1.21.5")]
    [InlineData(771, "1.21.6")]
    [InlineData(772, "1.21.8")]
    [InlineData(773, "1.21.10")]
    [InlineData(774, "1.21.11")]
    [InlineData(775, "26.1")]
    [InlineData(776, "26.2")]
    [InlineData(777, "26.3")]
    [InlineData(778, "26.4")]
    [InlineData(779, "26.4.1")]
    public void TheSeatFollowsThePoseOfTheVehicle(int protocol, string version)
    {
        using Stream resource = typeof(RidingTests).Assembly.GetManifestResourceStream($"Umpk.Client.Tests.Fixtures.Vehicle.{version}.mount.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(resource, CompressionMode.Decompress));
        RidingProfile profile = RidingProfile.ForProtocol(protocol);
        var failures = new List<string>();
        var motion = new SeatMotion(protocol);
        Entity? vehicle = null;
        string scenario = string.Empty;
        long gameTime = 0;
        int compared = 0, moved = 0;
        while (reader.ReadLine() is { } line)
        {
            string[] cells = line.Split('\t');
            switch (cells[0])
            {
                case "scenario":
                    scenario = cells[1];
                    gameTime = 1000;
                    break;
                case "mount":
                    vehicle = Vehicle(protocol, cells[1]);
                    vehicle.Position = Vector(2);
                    motion.Reset();
                    motion.Tick(vehicle, rears: false);
                    break;
                case "tick":
                    vehicle!.Position = Vector(2);
                    vehicle.Yaw = (float)Number(8);
                    if (cells[11] != "-")
                        vehicle.Metadata.Set(RidingProfile.CamelPoseIndex(protocol), MetadataValue.VarLong(long.Parse(cells[11], CultureInfo.InvariantCulture)));
                    motion.Tick(vehicle, cells[10] == "1");
                    int riders = (cells.Length - 14) / 3;
                    for (int index = 0; index < riders; index++)
                    {
                        (double Up, double Ahead) shift = motion.Shift(vehicle, index, gameTime);
                        Vec3d actual = vehicle.Position.Add(profile.SeatOffset(vehicle, index, riders, 1.0, shift));
                        compared++;
                        moved += shift == default ? 0 : 1;
                        if (actual.Subtract(Vector(14 + 3 * index)).Length() > 2.1E-4)
                            failures.Add($"{scenario} at {gameTime}, rider {index}: {actual} instead of {Vector(14 + 3 * index)}");
                    }

                    gameTime++;
                    break;
            }

            double Number(int cell) => double.Parse(cells[cell], CultureInfo.InvariantCulture);
            Vec3d Vector(int cell) => new(Number(cell), Number(cell + 1), Number(cell + 2));
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {compared}:\n{string.Join('\n', failures.Take(20))}");
        Assert.True(moved > 300, $"{moved} of {compared} seats moved");
    }

    /// <summary>The flag of a horse that stands on its hind legs: 64 through 1.10.2 and 32 later. In 1.8 it is part of an int.</summary>
    [Theory]
    [InlineData(47, 16, 64)]
    [InlineData(107, 12, 64)]
    [InlineData(210, 13, 64)]
    [InlineData(315, 13, 32)]
    [InlineData(754, 16, 32)]
    [InlineData(779, 18, 32)]
    public void AHorseThatTheServerDrivesRears(int protocol, int index, int flag)
    {
        Entity horse = Vehicle(protocol, "horse");
        Assert.False(RidingProfile.IsRearing(horse, protocol));
        horse.Metadata.Set(index, protocol == 47 ? MetadataValue.VarInt(flag | 2) : MetadataValue.Byte((sbyte)(flag | 2)));
        Assert.True(RidingProfile.IsRearing(horse, protocol));
        horse.Metadata.Set(index, protocol == 47 ? MetadataValue.VarInt(~flag & 0x7F) : MetadataValue.Byte((sbyte)(~flag & 0x7F)));
        Assert.False(RidingProfile.IsRearing(horse, protocol));
    }
}
