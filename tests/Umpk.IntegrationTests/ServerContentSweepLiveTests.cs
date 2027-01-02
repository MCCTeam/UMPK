using System.Globalization;
using System.Text;
using Umpk.Game.Blocks;
using Umpk.Game.World;
using Umpk.Geometry;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Makes a real vanilla server send as much of its content as commands can trigger, and compares what the client tracked with the server's own reports and command answers.</summary>
/// <remarks>Each leg owns its port in 25650-25679, so legs of different versions can run in separate processes at once. Set <c>UMPK_SWEEP_RESULTS</c> to a directory to get one packet ledger per leg.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed partial class ServerContentSweepLiveTests(ITestOutputHelper output)
{
    private const int SectionVolume = 16 * 16 * 16;

    public static TheoryData<string, int> Versions => new()
    {
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static string Minecraft(string path) => "minecraft:" + path;

    /// <summary>Places every block state of the version: packed into sections so the chunk format needs the global palette, repeated in sections with few states so it needs the small palettes, and alone in a section so the server sends single updates.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryBlockState(string versionName, int protocol)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        CancellationToken ct = timeout.Token;
        List<(string Name, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> Blocks)> functions = [];
        await using ServerContentSweep sweep = await ServerContentSweep.StartAsync(
            output, versionName, protocol, 0, "blocks", ct,
            reports =>
            {
                functions = PlanBlocks(reports);
                var files = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach ((string name, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> blocks) in functions)
                {
                    var place = new StringBuilder();
                    var verify = new StringBuilder();
                    foreach ((BlockPos pos, VanillaReports.BlockStateRow state) in blocks)
                    {
                        place.Append(CultureInfo.InvariantCulture, $"setblock {pos.X} {pos.Y} {pos.Z} {state} strict\n");
                        verify.Append(CultureInfo.InvariantCulture, $"execute unless block {pos.X} {pos.Y} {pos.Z} {state} run say sweep-wrong {pos.X} {pos.Y} {pos.Z} {state}\n");
                    }

                    files[$"function/place_{name}.mcfunction"] = place.ToString();
                    files[$"function/verify_{name}.mcfunction"] = verify.ToString();
                }

                return files;
            });

        sweep.Note($"block states={sweep.Reports.BlockStates.Count} functions={functions.Count} positions={functions.Sum(static f => f.Blocks.Count)}");
        await sweep.StepAsync("freeze", async () =>
        {
            await sweep.CommandAsync("tick freeze", ct);
            await sweep.CommandAsync(Invariant($"tp {ServerContentSweep.Username} 8.5 40 8.5"), ct);
            await sweep.WaitForTerrainAsync(ct);
        }, ct);

        var properties = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string name, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> blocks) in functions)
            await sweep.StepAsync("place " + name, async () =>
            {
                string log = await sweep.CommandAsync("function sweep:place_" + name, ct);
                sweep.Check(!log.Contains("sweep-wrong", StringComparison.Ordinal) && !log.Contains("Unknown function", StringComparison.Ordinal), "place function", () => log);
                string verify = await sweep.CommandAsync("function sweep:verify_" + name, ct);
                sweep.Check(!verify.Contains("sweep-wrong", StringComparison.Ordinal), "server changed a placed block", () => verify);
                await CompareBlocksAsync(sweep, blocks, properties, "update", ct);
            }, ct);

        await sweep.StepAsync("rejoin", async () =>
        {
            await sweep.ReconnectAsync(ct);
            foreach ((string name, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> blocks) in functions)
                await CompareBlocksAsync(sweep, blocks, properties, "chunk", ct);

        }, ct);

        // The shared block attribute data has no value domain for the shelves' side_chain, the trumpet instruments and potent_sulfur_state, so these blocks give no property values (see JavaGameData.ReadBlockAttributes). It also lacks the pitcher crop in its list of two-block plants. A value that is present must otherwise be right.
        string[] known = [.. properties.Where(static entry => IsKnownPropertyGap(entry.Key, entry.Value)).Select(static entry => entry.Key)];
        if (known.Length > 0)
            sweep.Note($"block properties without the right values (known gap): {string.Join(", ", known)}");

        foreach (string key in known)
            properties.Remove(key);

        sweep.Check(properties.Count == 0, "block properties", () => $"{properties.Count} properties: {string.Join("; ", properties.Values)}");
        sweep.Finish();
    }

    private static bool IsKnownPropertyGap(string property, string difference) =>
        property == "minecraft:pitcher_crop.half"
        || ((property.StartsWith("minecraft:note_block.", StringComparison.Ordinal) || property.StartsWith("minecraft:potent_sulfur.", StringComparison.Ordinal) || property.Contains("_shelf.", StringComparison.Ordinal))
            && difference.EndsWith("reads ''", StringComparison.Ordinal));

    private static async Task CompareBlocksAsync(
        ServerContentSweep sweep, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> blocks, SortedDictionary<string, string> properties, string source, CancellationToken ct)
    {
        List<string> wrong = await sweep.ReadAsync(
            state =>
            {
                var differences = new List<string>();
                foreach ((BlockPos pos, VanillaReports.BlockStateRow expected) in blocks)
                {
                    BlockState actual = state.World.GetBlock(pos);
                    string? difference =
                        state.World.GetColumn(pos) is null ? "chunk not loaded"
                        : actual.StateId != expected.Id ? $"id {actual.StateId} ({actual})"
                        : actual.Block.Id.ToString() != expected.Block ? $"block {actual.Block.Id}"
                        : null;
                    if (difference is not null)
                    {
                        differences.Add($"{pos}: server {expected.Id} {expected}, client {difference}");
                        continue;
                    }

                    if (actual.PropertyNames.Count != expected.Properties.Count)
                        properties.TryAdd(expected.Block, $"{expected.Block} has only {string.Join(',', actual.PropertyNames)}");

                    foreach ((string property, string value) in expected.Properties)
                        if (!actual.TryGetProperty(property, out string read) || read != value)
                            properties.TryAdd($"{expected.Block}.{property}", $"{expected.Block["minecraft:".Length..]}.{property}={value} reads '{read}'");

                }

                return differences;
            },
            ct);
        sweep.Check(wrong.Count == 0, $"block states from {source} data", () => $"{wrong.Count} of {blocks.Count} differ: {string.Join("; ", wrong.Take(8))}");
    }

    private static List<(string Name, List<(BlockPos Pos, VanillaReports.BlockStateRow State)> Blocks)> PlanBlocks(VanillaReports reports)
    {
        var functions = new List<(string, List<(BlockPos, VanillaReports.BlockStateRow)>)>();
        IReadOnlyList<VanillaReports.BlockStateRow> states = reports.BlockStates;

        // Every state once, 4096 distinct states in one section.
        int section = 0;
        for (int from = 0; from < states.Count; from += SectionVolume, section++)
        {
            var blocks = new List<(BlockPos, VanillaReports.BlockStateRow)>();
            for (int i = from; i < Math.Min(states.Count, from + SectionVolume); i++)
                blocks.Add((At(section, i - from), states[i]));

            functions.Add(($"all{section}", blocks));
        }

        // The palette widths: one value, 4 bits, 5 to 8 bits, and the first count that needs the global palette.
        foreach (int distinct in new[] { 1, 2, 16, 17, 33, 100, 200, 256, 257 })
        {
            var blocks = new List<(BlockPos, VanillaReports.BlockStateRow)>();
            int step = states.Count / (distinct + 1);
            for (int i = 0; i < SectionVolume; i++)
                blocks.Add((At(section, i), states[((i % distinct) + 1) * step]));

            functions.Add(($"palette{distinct}", blocks));
            section++;
        }

        // One block in each section makes the server send block_update instead of section_blocks_update.
        var single = new List<(BlockPos, VanillaReports.BlockStateRow)>();
        int next = 7;
        for (int cx = -4; cx <= 4; cx++)
            for (int cz = -4; cz <= 4; cz++)
                for (int y = 120; y < 312; y += 16)
                {
                    single.Add((new BlockPos((cx * 16) + 5, y + 3, (cz * 16) + 9), states[next % states.Count]));
                    next += 37;
                }

        functions.Add(("single", single));
        return functions;

        static BlockPos At(int section, int index)
        {
            int chunk = section % 25;
            int x = ((chunk % 5) - 2) * 16;
            int z = ((chunk / 5) - 2) * 16;
            int y = section / 25 * 16;
            return new BlockPos(x + (index & 15), y + (index >> 8), z + ((index >> 4) & 15));
        }
    }
}
