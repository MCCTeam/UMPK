using System.Buffers;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Players;
using Umpk.Game.Scoreboard;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Boss bars, team options, the recipe book, block entities and numeric chat arguments against servers older than the ones of <see cref="ServerContentSweepLiveTests"/>.</summary>
[Trait("Category", "Nightly")]
public sealed class TrackedStateLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkTracked";

    [NightlyTheory]
    [InlineData("1.16.5", 754)]
    [InlineData("1.20.4", 765)]
    [InlineData("1.21.4", 769)]
    [InlineData("1.21.5", 770)]
    public async Task Tracked_State_Follows_The_Server(string versionName, int protocol)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        CancellationToken ct = budget.Token;
        string source = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        await using LocalServer server = await LocalServer.StartAsync(
            source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, 25_677, 26_677,
            static directory => File.AppendAllText(Path.Combine(directory, "server.properties"), "\nlevel-type=flat\ngenerate-structures=false\ngamemode=creative\n"));
        await using UmpkClient client = new UmpkClientBuilder()
            .UseVersion(version!)
            .UseProfile(new GameProfile(ServerContentSweep.OfflineId(Username), Username))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .UseBlockShapes(JavaGameData.BlockShapes(protocol))
            .ConfigureFeatures(static f => { f.Physics = false; f.Pathfinding = false; })
            .ConfigureOptions(static o => { o.AutoSendPosition = false; o.LoopStallThreshold = TimeSpan.Zero; })
            .Build();
        var chats = new List<(byte[] Frame, ClientboundSystemChatPacket Packet)>();
        client.PacketFrameObserved += frame =>
        {
            if (frame is { Flow: PacketFlow.Clientbound, DecodedPacket: ClientboundSystemChatPacket chat })
                lock (chats)
                    chats.Add((frame.RawPayload.ToArray(), chat));

        };
        Assert.True(await client.ConnectAndWaitForSpawnAsync(new ServerEndpoint("127.0.0.1", (ushort)server.ServerPort), ct), server.LogText);
        await server.SendConsoleAsync("op " + Username, ct);

        await BossBarAsync();
        await TeamAsync();
        await RecipesAsync();
        await BlockEntityAsync();
        if (protocol >= 765)
            await NumericArgumentsAsync();

        async Task BossBarAsync()
        {
            await server.SendConsoleAsync("bossbar add umpk:bar \"one\"", ct);
            await server.SendConsoleAsync("bossbar set umpk:bar color green", ct);
            await server.SendConsoleAsync("bossbar set umpk:bar style notched_12", ct);
            await server.SendConsoleAsync("bossbar set umpk:bar players " + Username, ct);
            await ExpectBarAsync("one 0 Green Notched12");
            await server.SendConsoleAsync("bossbar set umpk:bar value 25", ct);
            await ExpectBarAsync("one 25 Green Notched12");
            await server.SendConsoleAsync("bossbar set umpk:bar name \"two\"", ct);
            await ExpectBarAsync("two 25 Green Notched12");
            await server.SendConsoleAsync("bossbar set umpk:bar color red", ct);
            await ExpectBarAsync("two 25 Red Notched12");
        }

        Task ExpectBarAsync(string expected) => ExpectAsync(expected, static state => state.BossBars.Bars.SingleOrDefault() is { } bar
            ? FormattableString.Invariant($"{bar.Title.ToPlainText()} {bar.Progress * 100:0} {bar.Color} {bar.Overlay}")
            : "none");

        async Task TeamAsync()
        {
            await server.SendConsoleAsync("team add red", ct);
            await ExpectAsync("True True", Options);
            await server.SendConsoleAsync("team modify red friendlyFire false", ct);
            await ExpectAsync("False True", Options);
            await server.SendConsoleAsync("team modify red seeFriendlyInvisibles false", ct);
            await ExpectAsync("False False", Options);
            await server.SendConsoleAsync("team modify red friendlyFire true", ct);
            await ExpectAsync("True False", Options);

            static string Options(ClientState state) => state.Scoreboard.TryGetTeam("red", out Team? team) && team is not null
                ? $"{team.AllowFriendlyFire} {team.CanSeeFriendlyInvisibles}"
                : "none";
        }

        async Task RecipesAsync()
        {
            await server.SendConsoleAsync($"recipe take {Username} *", ct);
            await server.SendConsoleAsync($"recipe give {Username} *", ct);
            Match unlocked = await LogAsync(@"Unlocked (\d+) recipes?");
            await ExpectAsync(protocol >= 768 ? "True True" : "False True", static state =>
                $"{state.Recipes.UnlockedRecipeIds.Count > 1000 && state.Recipes.UnlockedRecipeIds.Count == state.Recipes.Displays.Count} {state.Recipes.UnlockedRecipes.Count > 500}");
            output.WriteLine($"{versionName}: {unlocked.Value}, client {await client.InvokeAsync(static c => $"{c.State.Recipes.UnlockedRecipeIds.Count} ids, {c.State.Recipes.Displays.Count} displays, {c.State.Recipes.UnlockedRecipes.Count} names", ct)}");
            await server.SendConsoleAsync($"recipe take {Username} *", ct);
            await ExpectAsync("0 0 0", static state => $"{state.Recipes.UnlockedRecipeIds.Count} {state.Recipes.Displays.Count} {state.Recipes.UnlockedRecipes.Count}");
        }

        async Task BlockEntityAsync()
        {
            Vec3d self = await client.InvokeAsync(static c => c.State.Self.Position, ct);
            var position = new BlockPos((int)Math.Floor(self.X) + 2, (int)Math.Floor(self.Y) + 2, (int)Math.Floor(self.Z));
            string at = FormattableString.Invariant($"{position.X} {position.Y} {position.Z}");
            await server.SendConsoleAsync($"setblock {at} minecraft:oak_sign", ct);
            await ExpectAsync(protocol >= 770 ? "True minecraft:sign" : "True none", Entry);
            await server.SendConsoleAsync($"setblock {at} minecraft:oak_sign[rotation=4]", ct);
            await ExpectAsync(protocol >= 770 ? "True minecraft:sign" : "True none", Entry);
            await server.SendConsoleAsync($"setblock {at} minecraft:stone", ct);
            await ExpectAsync("False none", Entry);

            string Entry(ClientState state) => $"{state.World.GetBlockEntityNbt(position) is not null} {state.World.GetBlockEntity(position)?.Type.Id.ToString() ?? "none"}";
        }

        // The time that the command reports is an Integer, alone in its argument list.
        async Task NumericArgumentsAsync()
        {
            await server.SendConsoleAsync("time set 1000", ct);
            (byte[] frame, ClientboundSystemChatPacket packet) = await ChatAsync("commands.time.set");
            TranslatableContent time = Find(packet.Content, "commands.time.set")!;
            TextContent argument = Assert.IsType<TextContent>(Assert.Single(time.Args).Content);
            Assert.Equal("1000", argument.Text);
            Assert.NotNull(argument.Number);

            var buffer = new ArrayBufferWriter<byte>();
            var writer = new PacketWriter(buffer);
            Assert.True(version!.Protocol.GetRegistry(ProtocolPhase.Play, PacketFlow.Clientbound).TryGetOutbound(packet.Type, out int _, out BoundPacketCodec codec));
            codec.Encode(ref writer, packet, new PacketCodecContext(JavaGameData.Registries(protocol), IConnectionCodecState.Empty));

            // The members of a compound have no order on the wire, so the trees are compared, not the bytes.
            Assert.Equal(frame.Length, buffer.WrittenCount);
            Assert.True(ReadTree(frame).Equals(ReadTree(buffer.WrittenSpan)));
        }

        async Task<(byte[] Frame, ClientboundSystemChatPacket Packet)> ChatAsync(string key)
        {
            while (true)
            {
                lock (chats)
                    if (chats.Find(chat => Find(chat.Packet.Content, key) is not null) is { Packet: not null } found)
                        return found;

                await Task.Delay(50, ct);
            }
        }

        async Task<Match> LogAsync(string pattern)
        {
            while (true)
            {
                if (Regex.Match(server.LogText, pattern) is { Success: true } match)
                    return match;

                await Task.Delay(50, ct);
            }
        }

        async Task ExpectAsync(string expected, Func<ClientState, string> read)
        {
            string actual = string.Empty;
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                actual = await client.InvokeAsync(c => read(c.State), ct);
                if (actual == expected)
                    break;

                await Task.Delay(50, ct);
            }

            Assert.Equal(expected, actual);
        }
    }

    private static NbtTag ReadTree(ReadOnlySpan<byte> frame)
    {
        var reader = new PacketReader(frame);
        return reader.ReadNbt(NbtWireFormat.JavaRootTagOrString)!;
    }

    private static TranslatableContent? Find(Component component, string key)
    {
        if (component.Content is TranslatableContent content)
            return content.Key == key ? content : content.Args.Select(arg => Find(arg, key)).FirstOrDefault(static found => found is not null);

        return component.Children.Select(child => Find(child, key)).FirstOrDefault(static found => found is not null);
    }
}
