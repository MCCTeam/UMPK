using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Data.Java;
using Umpk.Game.Items;
using Umpk.Protocol.Java;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Drops the held stack, swaps the hands and shoots a bow on a real server, and compares the client's inventory with the count that the server reports.</summary>
/// <remarks>The client keeps its position packets, because a 1.8 server advances a used item only when one arrives.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed partial class HandActionLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkHands";
    private const int ServerPort = 25650;
    private const int FirstHotbarSlot = 36;
    private const int OffhandSlot = 45;

    [NightlyTheory]
    [InlineData("1.8.9", 47)]
    [InlineData("1.9.4", 110)]
    [InlineData("1.12.2", 340)]
    [InlineData("1.14.4", 498)]
    [InlineData("1.16.5", 754)]
    [InlineData("1.21.11", 774)]
    [InlineData("26.2", 776)]
    [InlineData("26.3", 777)]
    [InlineData("26.4", 778)]
    [InlineData("26.4.1", 779)]
    public async Task HandActions_ChangeTheInventoryAsOnTheServer(string versionName, int protocol)
    {
        string source = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        CancellationToken ct = timeout.Token;
        bool named = protocol >= 477;
        var properties = new Dictionary<string, string> { ["level-type"] = protocol >= 759 ? "minecraft:flat" : "flat", ["gamemode"] = named ? "survival" : "0", ["difficulty"] = named ? "peaceful" : "0" };
        await using LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, ServerPort, ServerPort + 1, properties: properties);
        await using UmpkClient client = new UmpkClientBuilder()
            .UseVersion(version!)
            .UseProfile(new GameProfile(Guid.NewGuid(), Username))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .Build();
        await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)ServerPort), ct);
        await WaitAsync(() => client.State.Self.HasSpawned && client.State.IsLocalChunkLoaded, "the spawn");
        InteractionActions hands = client.Actions.Interaction;

        await server.SendConsoleAsync($"give {Username} minecraft:stone 5", ct);
        await WaitAsync(() => Held().Count == 5, "five stones");
        await hands.DropHeldItemAsync(ct: ct);
        await ExpectAsync("stone", 4, "one dropped stone");
        await hands.DropHeldItemAsync(wholeStack: true, ct);
        await ExpectAsync("stone", 0, "the dropped stack");

        if (client.Capabilities.CanSwapHands)
        {
            await server.SendConsoleAsync($"give {Username} minecraft:dirt 7", ct);
            await WaitAsync(() => Held().Count == 7, "seven dirt");
            await hands.SwapHandsAsync(ct);
            await WaitAsync(() => Held().IsEmpty && client.State.Inventory.PlayerSlots[OffhandSlot].Count == 7, "the dirt in the offhand");
            await hands.SwapHandsAsync(ct);
            await WaitAsync(() => Held().Count == 7 && client.State.Inventory.PlayerSlots[OffhandSlot].IsEmpty, "the dirt in the main hand");
            await hands.DropHeldItemAsync(wholeStack: true, ct);
            await ExpectAsync("dirt", 0, "the dropped dirt");
        }

        await server.SendConsoleAsync($"give {Username} minecraft:bow 1", ct);
        await WaitAsync(() => Held().Count == 1, "the bow");
        await server.SendConsoleAsync($"give {Username} minecraft:arrow 5", ct);
        await WaitAsync(() => client.State.Inventory.PlayerSlots[FirstHotbarSlot + 1].Count == 5, "five arrows");
        await hands.UseItemAsync(ct: ct);
        await Task.Delay(1500, ct);
        Assert.Equal(5, await CountAsync("arrow"));
        await hands.ReleaseUseItemAsync(ct);
        await WaitAsync(() => client.State.Inventory.PlayerSlots[FirstHotbarSlot + 1].Count == 4, "the shot arrow");
        Assert.Equal(4, await CountAsync("arrow"));
        Assert.Equal(ClientStatus.Playing, client.Status);
        output.WriteLine($"{versionName}: dropped, {(client.Capabilities.CanSwapHands ? "swapped" : "no offhand")} and shot.");

        ItemStack Held() => client.State.Inventory.PlayerSlots[FirstHotbarSlot + client.State.Self.HeldSlot];

        async Task ExpectAsync(string item, int count, string what)
        {
            // The thrown items would come back after two seconds.
            await server.SendConsoleAsync($"kill @e[type={(protocol < 315 ? "Item" : "item")}]", ct);
            await WaitAsync(() => Held().Count == count, what);
            await Task.Delay(500, ct);
            Assert.Equal((what, count), (what, await CountAsync(item)));
            Assert.Equal((what, count), (what, Held().Count));
        }

        // A clear command with the limit 0 counts the items and takes none.
        async Task<int> CountAsync(string item)
        {
            int start = server.LogText.Length;
            await server.SendConsoleAsync($"clear {Username} minecraft:{item} {(protocol < 393 ? "-1 0" : "0")}", ct);
            Match match = Match.Empty;
            await WaitAsync(() => (match = Answer().Match(server.LogText[start..])).Success, $"the number of {item}");
            return match.Groups["count"] is { Success: true } count ? int.Parse(count.Value, CultureInfo.InvariantCulture) : 0;
        }

        async Task WaitAsync(Func<bool> condition, string what)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < deadline, $"{versionName}: {what} did not arrive. Server log:\n{server.LogText[^Math.Min(1500, server.LogText.Length)..]}");
                await Task.Delay(50, ct);
            }
        }
    }

    [GeneratedRegex(@"Found (?<count>\d+) matching|has (?<count>\d+) items that match|No items were found|Could not clear")]
    private static partial Regex Answer();
}
