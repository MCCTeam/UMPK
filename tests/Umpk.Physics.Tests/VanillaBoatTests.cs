using System.Globalization;
using System.IO.Compression;
using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures.Movement;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>Replays boat rides that the client classes of each release simulated and compares every tick.</summary>
/// <remarks>See <c>Fixtures/Vehicle/README.md</c> for the recorder.</remarks>
public sealed class VanillaBoatTests
{
    private const double Tolerance = 1.0E-6;

    /// <summary>The recorded release of each protocol. A protocol without its own recording shares the boat and entity classes of the one named here.</summary>
    internal static readonly Dictionary<int, string> Recordings = new()
    {
        [498] = "1.14.4",
        [578] = "1.15.2",
        [736] = "1.16.1",
        [754] = "1.16.5",
        [756] = "1.17.1",
        [758] = "1.18.2",
        [760] = "1.19.2",
        [761] = "1.19.3",
        [762] = "1.19.4",
        [763] = "1.20.1",
        [764] = "1.20.2",
        [765] = "1.20.4",
        [766] = "1.20.6",
        [767] = "1.21.1",
        [768] = "1.21.3",
        [769] = "1.21.4",
        [770] = "1.21.5",
        [771] = "1.21.6",
        [772] = "1.21.8",
        [773] = "1.21.10",
        [774] = "1.21.11",
        [775] = "26.1",
        [776] = "26.2",
        [777] = "26.3",
        [778] = "26.4",
        [779] = "26.4.1",
    };

    private static readonly Dictionary<string, string[]> Files = Recordings.Values.Distinct().ToDictionary(version => version, Read);

    public static TheoryData<int, string> Scenarios()
    {
        var data = new TheoryData<int, string>();
        foreach ((int protocol, string version) in Recordings)
            foreach (string line in Files[version])
                if (line.StartsWith("scenario\t", StringComparison.Ordinal))
                    data.Add(protocol, line["scenario\t".Length..]);

        return data;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EveryTick_MatchesVanilla(int protocol, string scenario)
    {
        string[] lines = Files[Recordings[protocol]];
        RecordedWorld world = RecordedWorld.Create(RecordedWorld.ReadTable(lines));
        BoatRules rules = BoatRules.ForProtocol(protocol);
        var boat = new BoatPhysics(world, PhysicsProfile.ForProtocol(protocol), rules);
        int tick = 0;
        foreach (string line in lines.Skip(Array.IndexOf(lines, "scenario\t" + scenario) + 1).TakeWhile(line => !line.StartsWith("scenario\t", StringComparison.Ordinal)))
        {
            string[] parts = line.Split('\t');
            switch (parts[0])
            {
                case "fill":
                    world.Fill(new BlockPos(Int(1), Int(2), Int(3)), new BlockPos(Int(4), Int(5), Int(6)), parts[7]);
                    break;
                case "boat":
                    boat.Reset(Vector(1), (float)Number(4));
                    break;
                case "velocity":
                    boat.SetVelocity(Vector(1));
                    break;
                case "event":
                    boat.SetVelocity(rules.AfterBubbleColumn(boat.Velocity, dragsDown: Int(1) == 71));
                    break;
                case "tick":
                    tick++;
                    boat.Step(Keys(parts[1]));
                    Assert.True(
                        Near(boat.Position, Vector(2)) && Near(boat.Velocity, Vector(5)) && Math.Abs(boat.Yaw - Number(8)) <= 1.0E-4 && Math.Abs(boat.Turn - Number(9)) <= 1.0E-4
                            && boat.OnGround == (Int(10) == 1) && boat.Status == StatusOf(parts[11]) && boat.LeftPaddle == (parts[12][0] == '1') && boat.RightPaddle == (parts[12][1] == '1'),
                        string.Create(CultureInfo.InvariantCulture, $"tick {tick} ({parts[1]})\n vanilla {string.Join(' ', parts[2..13])}\n engine  {boat.Position} {boat.Velocity} {boat.Yaw} {boat.Turn} {boat.OnGround} {boat.Status} {boat.LeftPaddle} {boat.RightPaddle}"));
                    break;
                default:
                    Assert.Fail($"unknown line {line}");
                    break;
            }

            int Int(int index) => int.Parse(parts[index], CultureInfo.InvariantCulture);
            double Number(int index) => double.Parse(parts[index], CultureInfo.InvariantCulture);
            Vec3d Vector(int index) => new(Number(index), Number(index + 1), Number(index + 2));
        }

        Assert.True(tick > 0, "the scenario has no ticks");
    }

    internal static bool Near(Vec3d actual, Vec3d expected, double tolerance = Tolerance) =>
        Math.Abs(actual.X - expected.X) <= tolerance && Math.Abs(actual.Y - expected.Y) <= tolerance && Math.Abs(actual.Z - expected.Z) <= tolerance;

    private static BoatStatus StatusOf(string name) => name switch
    {
        "IN_WATER" => BoatStatus.InWater,
        "UNDER_WATER" => BoatStatus.UnderWater,
        "UNDER_FLOWING_WATER" => BoatStatus.UnderFlowingWater,
        "ON_LAND" => BoatStatus.OnLand,
        "IN_AIR" => BoatStatus.InAir,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    internal static MovementInput Keys(string keys) => new()
    {
        Forward = keys.Contains('W'),
        Back = keys.Contains('S'),
        Left = keys.Contains('A'),
        Right = keys.Contains('D'),
        Jump = keys.Contains('J'),
    };

    private static string[] Read(string version)
    {
        using Stream source = typeof(VanillaBoatTests).Assembly.GetManifestResourceStream($"Umpk.Physics.Tests.Fixtures.Vehicle.{version}.boat.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(source, CompressionMode.Decompress));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
