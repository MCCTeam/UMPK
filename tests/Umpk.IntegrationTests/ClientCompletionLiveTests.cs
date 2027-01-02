using System.Reflection;
using Umpk.Client;
using Umpk.Client.Commands;
using Umpk.Commands;
using Umpk.Data.Java;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Compares the suggestions that the client computes itself with those of a vanilla server, which answers a suggestion request for every argument type with the same code. Both lists have to agree in content and order wherever the client says that it needs no server.</summary>
[Collection(LiveServerCollection.Name)]
public sealed class ClientCompletionLiveTests(ITestOutputHelper output)
{
    private const int FirstPort = 25_900;

    // The server sends at most this many suggestions from 1.20.5.
    private const int ServerLimit = 1000;

    private static readonly (string Version, int Protocol)[] AllReleases =
    [
        ("26.4.1", 779), ("26.4", 778), ("26.3", 777), ("1.21.11", 774), ("1.20.4", 765), ("1.16.5", 754),
    ];

    private static readonly string[] Inputs =
    [
        "/", "/ga", "/GAMEM", "/gamemode ", "/gamemode s", "/execute run ga", "/execute as @s run gamemode ", "/weather ", "/difficulty ",
        "/give @s ", "/give @s minecraft:dia", "/give @s dia", "/give @s diamond", "/give @s sword", "/give @s minecraft:sword",
        "/clear @s ", "/clear @s #", "/clear @s #wo", "/clear @s #planks", "/clear @s stone", "/clear @s *",
        "/setblock ~ ~ ~ ", "/setblock ~ ~ ~ oak_st", "/setblock ~ ~ ~ oak_stairs[", "/setblock ~ ~ ~ oak_stairs[ha", "/setblock ~ ~ ~ oak_stairs[half", "/setblock ~ ~ ~ oak_stairs[half=",
        "/setblock ~ ~ ~ oak_stairs[half=t", "/setblock ~ ~ ~ oak_stairs[half=top", "/setblock ~ ~ ~ oak_stairs[half=top,", "/setblock ~ ~ ~ oak_stairs[half=top,half",
        "/execute if block ~ ~ ~ ", "/execute if block ~ ~ ~ #", "/execute if block ~ ~ ~ #wo",
        "/summon ", "/summon pi", "/summon minecraft:ender_", "/summon dragon", "/playsound ", "/playsound minecraft:entity.pig", "/playsound ambient",
        "/effect give @s ", "/effect give @s ha", "/enchant @s ", "/enchant @s sharp", "/execute in ", "/execute in nether", "/attribute @s ",
        "/tp ", "/tp C", "/tp @", "/tp @x", "/tp @e", "/tp @e[", "/tp @e[l", "/tp @e[ ", "/tp @e[foo", "/tp @e[limit", "/tp @e[limit=", "/tp @e[limit=1", "/tp @e[limit=1 ", "/tp @e[limit=1,", "/tp @e[limit=1,l", "/tp @e[limit=1]",
        "/tp @s[", "/tp @a[", "/tp @a[type=", "/tp @e[type=", "/tp @e[type=!", "/tp @e[type=#", "/tp @e[type=pi", "/tp @e[type=!pi", "/tp @e[type=!#", "/tp @e[type=!pig,type=", "/tp @e[type=#skeletons,type=", "/tp @e[type=pig,",
        "/tp @e[gamemode=", "/tp @e[gamemode=s", "/tp @e[gamemode=!s", "/tp @e[gamemode=!survival,gamemode=", "/tp @e[sort=", "/tp @e[sort=ne", "/tp @e[sort=nearest", "/tp @e[name=", "/tp @e[team=", "/tp @e[tag=!",
        "/tp @s 1", "/tp @s 1 ", "/tp @s 1 2", "/tp @s ^", "/tp @s ^ ^", "/tp @s 1.5 x", "/setblock 1", "/setblock 1 2 ", "/setblock 1.5", "/spreadplayers ", "/spreadplayers ~", "/forceload add ", "/forceload add 1", "/forceload add ^", "/spreadplayers ^",
        "/scoreboard objectives setdisplay ", "/scoreboard objectives setdisplay s", "/scoreboard players operation @s a ", "/scoreboard players operation @s a <", "/execute anchored ", "/execute facing entity @s ",
        "/team join ", "/team join R", "/team modify Reds color ", "/team modify Reds color RE", "/team modify Reds friendlyFire ",
        "/time set ", "/time set 5", "/time set 5.5", "/time set 5s", "/time add 1", "/item replace entity @s ", "/item replace entity @s hotbar.", "/item replace entity @s saddle", "/replaceitem entity @s ", "/execute if items entity @s ",
        "/locate biome ", "/locate biome #", "/locate structure ", "/locatebiome ", "/fillbiome 0 0 0 1 1 1 ", "/place feature ", "/place template x ~ ~ ~ ", "/place template x ~ ~ ~ none ", "/execute positioned over ", "/execute align ",
        "/kick ", "/op ", "/ban ", "/ban @", "/msg ", "/msg @s @", "/rotate @s ", "/swing @s ", "/waypoint modify @s color hex ", "/damage @s 1 ", "/worldborder set 5 ", "/gamerule ", "/stopsound @s master ", "/particle ", "/data get entity @s ",
    ];

    public static TheoryData<string, int> Releases()
    {
        var data = new TheoryData<string, int>();
        foreach ((string version, int protocol) in AllReleases)
            data.Add(version, protocol);

        return data;
    }

    [NightlyTheory]
    [MemberData(nameof(Releases))]
    public async Task TheClientSuggestsWhatTheServerSuggests(string version, int protocol)
    {
        int port = FirstPort + Array.FindIndex(AllReleases, release => release.Version == version);
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        await using LocalServer server = await LocalServer.StartAsync(
            IntegrationConfig.ServerDir(version), JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct.Token, port, port + 10, prepare: UseFlatWorld);

        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? negotiated));
        await using UmpkClient client = new UmpkClientBuilder()
            .UseVersion(negotiated!)
            .UseProfile(new GameProfile(Guid.NewGuid(), "Completer"))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .Build();
        await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.ServerPort), ct.Token);
        await client.Spawned.WaitAsync(TimeSpan.FromSeconds(30), ct.Token);
        await server.SendConsoleAsync("op Completer", ct.Token);
        await server.SendConsoleAsync("team add Reds", ct.Token);
        await Task.Delay(3000, ct.Token);

        // The server has no crosshair, so the client must not have a block at its own. Nothing is above the player in a flat world.
        await client.Actions.Movement.LookAtLocalAsync(client.SelfEyePosition + new Vec3d(0, 10, 0), ct.Token);

        var askServer = RequestOf(client);
        var differences = new List<string>();
        int compared = 0;
        int suggested = 0;
        foreach (string input in Inputs)
        {
            (bool needsServer, CompletionResult local) = await client.InvokeAsync(
                c => (c.State.ServerCommands.Tree!.NeedsServerCompletion(input[1..], input.Length - 1), c.State.ServerCommands.Tree.CompleteLocally(input[1..], input.Length - 1)), ct.Token);
            if (needsServer)
            {
                output.WriteLine($"SERVER | {version} | {input}");
                continue;
            }

            string[] own = [.. local.Suggestions.Select(suggestion => input[1..][..suggestion.StartIndex] + suggestion.Text)];
            CompletionResult answer = await askServer(input, ct.Token).WaitAsync(TimeSpan.FromSeconds(20), ct.Token);
            string[] vanilla = [.. answer.Suggestions.Select(suggestion => input[..suggestion.StartIndex][1..] + suggestion.Text)];
            compared++;
            suggested += vanilla.Length;
            if (vanilla.Length == ServerLimit && own.Length > ServerLimit)
                own = own[..ServerLimit];

            output.WriteLine($"{(own.SequenceEqual(vanilla) ? "SAME" : "DIFFERENT")} | {version} | {input} | {vanilla.Length}");
            if (!own.SequenceEqual(vanilla))
                differences.Add($"{input}: client only [{Sample(own.Except(vanilla))}], server only [{Sample(vanilla.Except(own))}], {own.Length} and {vanilla.Length}");
        }

        output.WriteLine($"RESULT | {version} | compared {compared} of {Inputs.Length} inputs, {suggested} suggestions, {differences.Count} differences");
        Assert.True(differences.Count == 0, string.Join('\n', differences));
        Assert.True(suggested > 0);
    }

    private static void UseFlatWorld(string directory)
    {
        string path = Path.Combine(directory, "server.properties");
        File.WriteAllLines(path, [.. File.ReadAllLines(path).Where(static line => !line.StartsWith("level-type=", StringComparison.Ordinal)), "level-type=flat"]);
    }

    private static string Sample(IEnumerable<string> texts) => string.Join(" | ", texts.Take(8));

    // The client has no public way to send a request that it does not need.
    private static Func<string, CancellationToken, Task<CompletionResult>> RequestOf(UmpkClient client)
    {
        object service = typeof(UmpkClient).GetField("_commandCompletions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
        return service.GetType().GetMethod("RequestAsync", BindingFlags.Instance | BindingFlags.Public)!
            .CreateDelegate<Func<string, CancellationToken, Task<CompletionResult>>>(service);
    }
}
