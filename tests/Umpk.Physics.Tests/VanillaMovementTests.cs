using System.Globalization;
using System.IO.Compression;
using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures.Movement;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>Replays input scripts that a vanilla player ran on its own server classes and compares every tick.</summary>
/// <remarks>See <c>Fixtures/Movement/README.md</c> for the recorder. A recording holds the block table of its version, the script of each scenario and the state after every tick.</remarks>
public sealed class VanillaMovementTests
{
    private const double Tolerance = 1.0E-12;

    /// <summary>The game rounds the combined input of two movement keys to floats several times, and the engine does not.</summary>
    private const double DiagonalTolerance = 1.0E-6;

    private static readonly Dictionary<int, string> Recordings = new() { [776] = "26.2", [777] = "26.3", [778] = "26.4", [779] = "26.4" };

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
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));

        // The scaled path runs the pose phase after the tick's travel, as a session with an attribute map does.
        PhysicsConditions conditions = PhysicsConditions.Default with { Scale = 1F };
        int first = Array.IndexOf(lines, "scenario\t" + scenario) + 1;
        int tick = 0;
        double tolerance = Tolerance;
        foreach (string line in lines.Skip(first).TakeWhile(line => !line.StartsWith("scenario\t", StringComparison.Ordinal)))
        {
            string[] parts = line.Split('\t');
            switch (parts[0])
            {
                case "fill":
                    world.Fill(new BlockPos(Int(1), Int(2), Int(3)), new BlockPos(Int(4), Int(5), Int(6)), parts[7]);
                    break;
                case "fly":
                    conditions = conditions with { CreativeFlying = true, MayFly = true };
                    break;
                case "glide":
                    conditions = conditions with { ElytraEquipped = parts[1] == "on", ElytraFlying = parts[1] == "on" };
                    engine.SetConditions(conditions);
                    break;
                case "look":
                    engine.SetRotation((float)Number(1), (float)Number(2));
                    break;
                case "attribute":
                    conditions = WithAttribute(conditions, parts[1], Number(2));
                    break;
                case "effect":
                    conditions = WithEffect(conditions, parts[1], Int(2));
                    break;
                case "start":
                    engine.SetConditions(conditions);
                    engine.Reset(new Vec3d(Number(1), Number(2), Number(3)), (float)Number(4), (float)Number(5));
                    break;
                case "use":
                    conditions = conditions with { ItemUseSpeedFactor = parts[1] == "-" ? null : (float)Number(2), ItemUseAllowsSprint = bool.Parse(parts[3]) };
                    engine.SetConditions(conditions);
                    break;
                case "velocity":
                    engine.SetVelocity(new Vec3d(Number(1), Number(2), Number(3)));
                    break;
                case "tick":
                    tick++;
                    if (parts[1].AsSpan().ContainsAny('W', 'S') && parts[1].AsSpan().ContainsAny('A', 'D'))
                        tolerance = DiagonalTolerance;

                    bool wasOnGround = engine.State.OnGround;
                    StepResult step = engine.Step(Keys(parts[1]));
                    PhysicsState state = step.State;
                    string actual = Describe(state.Position, state.Velocity, state.FallDistance, state.OnGround, state.IsSwimming, step.Events.Landed ? step.Events.LandingFallDistance : 0.0);
                    string expected = Describe(new Vec3d(Number(2), Number(3), Number(4)), new Vec3d(Number(5), Number(6), Number(7)), Number(8), Int(9) == 1, Int(10) == 1, Number(11));
                    Assert.True(
                        Near(state.Position, 2) && Near(state.Velocity, 5)
                            && Math.Abs(state.FallDistance - Number(8)) <= tolerance && state.OnGround == (Int(9) == 1) && state.IsSwimming == (Int(10) == 1)
                            && (wasOnGround || Math.Abs((step.Events.Landed ? step.Events.LandingFallDistance : 0.0) - Number(11)) <= tolerance),
                        $"tick {tick} ({parts[1]})\n vanilla {expected}\n engine  {actual}");
                    break;
                default:
                    Assert.Fail($"unknown line {line}");
                    break;
            }

            int Int(int index) => int.Parse(parts[index], CultureInfo.InvariantCulture);
            double Number(int index) => double.Parse(parts[index], CultureInfo.InvariantCulture);
            bool Near(Vec3d value, int index) =>
                Math.Abs(value.X - Number(index)) <= tolerance && Math.Abs(value.Y - Number(index + 1)) <= tolerance && Math.Abs(value.Z - Number(index + 2)) <= tolerance;
        }

        Assert.True(tick > 0, "the scenario has no ticks");
    }

    private static PhysicsConditions WithAttribute(PhysicsConditions conditions, string id, double value) => id switch
    {
        "minecraft:bounciness" => conditions with { Bounciness = value },
        "minecraft:air_drag_modifier" => conditions with { AirDragModifier = (float)value },
        "minecraft:friction_modifier" => conditions with { FrictionModifier = (float)value },
        "minecraft:gravity" => conditions with { Gravity = value },
        "minecraft:jump_strength" => conditions with { JumpStrength = (float)value },
        "minecraft:step_height" => conditions with { StepHeight = (float)value },
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
    };

    private static PhysicsConditions WithEffect(PhysicsConditions conditions, string id, int amplifier) => id switch
    {
        "minecraft:slow_falling" => conditions with { HasSlowFalling = true },
        "minecraft:levitation" => conditions with { HasLevitation = true, LevitationAmplifier = amplifier },
        "minecraft:jump_boost" => conditions with { HasJumpBoost = true, JumpBoostAmplifier = amplifier },
        "minecraft:weaving" => conditions with { HasWeaving = true },
        "minecraft:dolphins_grace" => conditions with { HasDolphinsGrace = true },
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
    };

    private static MovementInput Keys(string keys) => new()
    {
        Forward = keys.Contains('W'),
        Back = keys.Contains('S'),
        Left = keys.Contains('A'),
        Right = keys.Contains('D'),
        Jump = keys.Contains('J'),
        Sneak = keys.Contains('N'),
        Sprint = keys.Contains('P'),
    };

    private static string Describe(Vec3d position, Vec3d velocity, double fall, bool onGround, bool swimming, double landed) => string.Create(
        CultureInfo.InvariantCulture,
        $"pos {position.X:F12} {position.Y:F12} {position.Z:F12} vel {velocity.X:F12} {velocity.Y:F12} {velocity.Z:F12} fall {fall:F12} landed {landed:F12}{(onGround ? " ground" : "")}{(swimming ? " swimming" : "")}");

    private static string[] Read(string version)
    {
        using Stream source = typeof(VanillaMovementTests).Assembly.GetManifestResourceStream($"Umpk.Physics.Tests.Fixtures.Movement.{version}.movement.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(source, CompressionMode.Decompress));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
