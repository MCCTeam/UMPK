using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Umpk.IntegrationTests;

/// <summary>The data reports the official server jar writes about itself. They are the oracle for ids: nothing here comes from a UMPK table.</summary>
internal sealed class VanillaReports
{
    private readonly string _directory;
    private readonly JsonElement _registries;
    private readonly IReadOnlyList<string> _dataFiles;

    private VanillaReports(string directory, (int Major, int Minor) dataPackFormat, IReadOnlyList<string> dataFiles)
    {
        _dataFiles = dataFiles;
        _directory = directory;
        DataPackFormat = dataPackFormat;
        _registries = Read("registries.json");
        BlockStates = [.. ReadStates()];
    }

    /// <summary>One block state: its id, its block, and its properties.</summary>
    public readonly record struct BlockStateRow(int Id, string Block, IReadOnlyDictionary<string, string> Properties)
    {
        public override string ToString() => Properties.Count == 0
            ? Block
            : $"{Block}[{string.Join(',', Properties.Select(static p => p.Key + "=" + p.Value))}]";
    }

    public (int Major, int Minor) DataPackFormat { get; }

    /// <summary>Every block state of the version, in id order.</summary>
    public IReadOnlyList<BlockStateRow> BlockStates { get; }

    /// <summary>The entries of a built-in registry with their network ids, in id order.</summary>
    public IReadOnlyList<(string Name, int Id)> Registry(string name) =>
        [.. _registries.GetProperty("minecraft:" + name).GetProperty("entries").EnumerateObject()
            .Select(static e => (e.Name, e.Value.GetProperty("protocol_id").GetInt32())).OrderBy(static e => e.Item2)];

    /// <summary>The default components of one item.</summary>
    public JsonElement ItemComponents(string item) =>
        Read(Path.Combine("minecraft", "components", "item", item["minecraft:".Length..] + ".json")).GetProperty("components");

    /// <summary>The command tree with every node the server registers.</summary>
    public JsonElement Commands => Read("commands.json");

    /// <summary>The names the built-in data pack has under one folder, such as <c>damage_type</c> or <c>tags/block</c>.</summary>
    public IReadOnlyList<string> DataPackEntries(string folder)
    {
        string prefix = $"data/minecraft/{folder}/";
        return
        [
            .. _dataFiles.Where(f => f.StartsWith(prefix, StringComparison.Ordinal) && f.EndsWith(".json", StringComparison.Ordinal))
                .Select(f => "minecraft:" + f[prefix.Length..^".json".Length]).Order(StringComparer.Ordinal),
        ];
    }

    public static async Task<VanillaReports> LoadAsync(string versionName, string serverDirectory, string java, CancellationToken ct)
    {
        string jar = Path.Combine(serverDirectory, "server.jar");
        string hash;
        await using (FileStream stream = File.OpenRead(jar))
            hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct))[..16];

        (int, int) format;
        List<string> dataFiles;
        using (ZipArchive archive = ZipFile.OpenRead(jar))
        using (Stream entry = archive.GetEntry("version.json")!.Open())
        using (JsonDocument version = await JsonDocument.ParseAsync(entry, cancellationToken: ct))
        {
            JsonElement pack = version.RootElement.GetProperty("pack_version");
            format = (pack.GetProperty("data_major").GetInt32(), pack.GetProperty("data_minor").GetInt32());

            // The distributed jar is a bundle: the game itself, with the data pack, is a jar inside it.
            ZipArchiveEntry game = archive.Entries.Single(static e => e.FullName.StartsWith("META-INF/versions/", StringComparison.Ordinal) && e.FullName.EndsWith(".jar", StringComparison.Ordinal));
            using var copy = new MemoryStream();
            await using (Stream nested = game.Open())
                await nested.CopyToAsync(copy, ct);

            using var gameArchive = new ZipArchive(copy);
            dataFiles = [.. gameArchive.Entries.Select(static e => e.FullName).Where(static n => n.StartsWith("data/minecraft/", StringComparison.Ordinal))];
        }

        string root = Path.Combine(Path.GetTempPath(), "umpk-sweep-reports", $"{versionName}-{hash}");
        string done = Path.Combine(root, "complete");
        if (!File.Exists(done))
        {
            Directory.CreateDirectory(root);
            var start = new ProcessStartInfo(java)
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in new[] { "-Xmx1G", "-DbundlerMainClass=net.minecraft.data.Main", "-jar", jar, "--reports", "--output", "out" })
                start.ArgumentList.Add(argument);

            using Process process = Process.Start(start)!;
            Task<string> log = process.StandardOutput.ReadToEndAsync(ct);
            Task<string> error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"The report generator failed with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.\n{await log}\n{await error}");

            Directory.Delete(Path.Combine(root, "libraries"), recursive: true);
            Directory.Delete(Path.Combine(root, "versions"), recursive: true);
            await File.WriteAllTextAsync(done, string.Empty, ct);
        }

        return new VanillaReports(Path.Combine(root, "out", "reports"), format, dataFiles);
    }

    private JsonElement Read(string name)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(_directory, name)));
        return document.RootElement.Clone();
    }

    private IEnumerable<BlockStateRow> ReadStates()
    {
        var rows = new List<BlockStateRow>();
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(_directory, "blocks.json")));
        foreach (JsonProperty block in document.RootElement.EnumerateObject())
            foreach (JsonElement state in block.Value.GetProperty("states").EnumerateArray())
                rows.Add(new BlockStateRow(
                    state.GetProperty("id").GetInt32(),
                    block.Name,
                    state.TryGetProperty("properties", out JsonElement properties)
                        ? properties.EnumerateObject().ToDictionary(static p => p.Name, static p => p.Value.GetString()!, StringComparer.Ordinal)
                        : []));

        return rows.OrderBy(static r => r.Id);
    }
}
