using System.Globalization;
using System.IO.Compression;
using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures.Movement;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>Replays rides on saddled animals that the client classes of each release simulated and compares every tick.</summary>
/// <remarks>See <c>Fixtures/Vehicle/README.md</c> for the recorder.</remarks>
public sealed class VanillaMountTests
{
    private const double Tolerance = 1.0E-6;

    private static readonly Dictionary<string, string[]> Files = VanillaBoatTests.Recordings.Values.Distinct().ToDictionary(version => version, Read);

    /// <summary>Every recorded ride except the camel of 1.19.3, which is an experiment there, keeps its pose in other metadata and is not steered.</summary>
    public static TheoryData<int, string> Scenarios()
    {
        var data = new TheoryData<int, string>();
        foreach ((int protocol, string version) in VanillaBoatTests.Recordings)
            foreach (string line in Files[version])
                if (line.StartsWith("scenario\t", StringComparison.Ordinal) && !(protocol == 761 && line.Contains("camel_", StringComparison.Ordinal)))
                    data.Add(protocol, line["scenario\t".Length..]);

        return data;
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EveryTick_MatchesVanilla(int protocol, string scenario)
    {
        string[] lines = Files[VanillaBoatTests.Recordings[protocol]];
        RecordedWorld world = RecordedWorld.Create(RecordedWorld.ReadTable(lines));
        MountPhysics? mount = null;
        float look = 0F;
        float pitch = 0F;
        long now = 1000;
        int tick = 0;
        foreach (string line in lines.Skip(Array.IndexOf(lines, "scenario\t" + scenario) + 1).TakeWhile(line => !line.StartsWith("scenario\t", StringComparison.Ordinal)))
        {
            string[] parts = line.Split('\t');
            switch (parts[0])
            {
                case "fill":
                    world.Fill(new BlockPos(Int(1), Int(2), Int(3)), new BlockPos(Int(4), Int(5), Int(6)), parts[7]);
                    break;
                case "mount":
                    MountKind kind = parts[1] switch { "pig" => MountKind.Pig, "skeleton_horse" => MountKind.SkeletonHorse, "strider" => MountKind.Strider, "camel" or "camel_husk" => MountKind.Camel, "nautilus" or "zombie_nautilus" => MountKind.Nautilus, "happy_ghast" => MountKind.HappyGhast, _ => MountKind.Horse };
                    mount = new MountPhysics(world, PhysicsProfile.ForProtocol(protocol), MountRules.ForProtocol(protocol), kind, (float)Number(8), (float)Number(9));
                    mount.SetAttributes(new MountAttributes(Number(6), Number(7), StepHeight: kind == MountKind.Camel ? 1.5 : 1.0));
                    look = (float)Number(5);
                    mount.Reset(Vector(2), look);
                    mount.SetPose(0, now);
                    break;
                case "velocity":
                    mount!.SetVelocity(Vector(1));
                    break;
                case "look":
                    look = (float)Number(1);
                    pitch = parts.Length > 2 ? (float)Number(2) : pitch;
                    break;
                case "jump":
                    mount!.Jump(Int(1));
                    break;
                case "stand":
                    mount!.SetStanding(Int(1) == 1);
                    break;
                case "boost":
                    mount!.Boost(Int(1));
                    break;
                case "sprint":
                    mount!.SetSprinting(Int(1) == 1);
                    break;
                case "dash":
                    mount!.ObserveDash();
                    break;
                case "pose":
                    mount!.SetPose(Int(1), now);
                    break;
                case "tick":
                    tick++;
                    now++;
                    mount!.Step(VanillaBoatTests.Keys(parts[1]), look, pitch);
                    Assert.True(
                        VanillaBoatTests.Near(mount.Position, Vector(2), Tolerance) && VanillaBoatTests.Near(mount.Velocity, Vector(5), Tolerance) && mount.Yaw == (float)Number(8) && mount.OnGround == (Int(9) == 1) && mount.Standing == (Int(10) == 1)
                            && (parts[11] == "-" || mount.PoseChangedAt == Int(11)) && (parts[12] == "-" || mount.DashCooldown == Int(12)) && (parts[13] == "-" || mount.Cold == (Int(13) == 1)),
                        string.Create(CultureInfo.InvariantCulture, $"tick {tick} ({parts[1]})\n vanilla {string.Join(' ', parts[2..14])}\n engine  {mount.Position.X} {mount.Position.Y} {mount.Position.Z} {mount.Velocity.X} {mount.Velocity.Y} {mount.Velocity.Z} {mount.Yaw} {mount.OnGround} {mount.Standing} {mount.PoseChangedAt} {mount.DashCooldown} {mount.Cold}"));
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

    /// <summary>LocalPlayer.aiStep raises the charge by a tenth per tick, reaches 100 in the eleventh tick of the key and then falls off towards 80.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 10)]
    [InlineData(6, 50)]
    [InlineData(10, 90)]
    [InlineData(11, 100)]
    [InlineData(12, 90)]
    [InlineData(21, 81)]
    public void TheJumpKey_ChargesAJump(int ticksHeld, int charge)
    {
        RecordedWorld world = RecordedWorld.Create(RecordedWorld.ReadTable([]));
        var mount = new MountPhysics(world, PhysicsProfile.ForProtocol(779), MountRules.ForProtocol(779), MountKind.Horse, 1.4F, 1.6F);
        mount.Reset(new Vec3d(0.5, 64, 0.5), 0F);
        for (int tick = 0; tick < ticksHeld; tick++)
            Assert.Null(mount.Step(new MovementInput { Jump = true }, 0F));

        Assert.Equal(charge, mount.Step(default, 0F));
        Assert.Null(mount.Step(default, 0F));
    }

    private static string[] Read(string version)
    {
        using Stream source = typeof(VanillaMountTests).Assembly.GetManifestResourceStream($"Umpk.Physics.Tests.Fixtures.Vehicle.{version}.mount.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(source, CompressionMode.Decompress));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
