using System.Text.Json;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Protocol.Java.Tests;

/// <summary>Decodes and re-encodes packets that the vanilla 26.4 codecs wrote, for each packet whose wire form changed in 26.4. Protocol 779 binds the same codecs.</summary>
public sealed class Java26_4PacketNativeTests
{
    private static readonly Lazy<IReadOnlyDictionary<string, NativeCase>> Cases = new(ReadCases);

    public static TheoryData<string, int> Rows()
    {
        var rows = new TheoryData<string, int>();
        foreach (NativeCase row in Cases.Value.Values)
            foreach (int protocol in row.Protocol is { } only ? [only] : new[] { 778, 779 })
                rows.Add(row.Name, protocol);

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void NativeBodyRoundTripsByteForByte(string name, int protocol)
    {
        NativeCase row = Cases.Value[name];
        BoundPacketCodec codec = BoundCodec.At(protocol, row.Phase, row.Flow, row.Packet);

        Assert.Equal(row.Body, codec.Encode(codec.DecodeFrame(row.Body)));
    }

    [Theory]
    [InlineData("login-finished-compression")]
    [InlineData("transfer-configuration")]
    [InlineData("transfer-play")]
    [InlineData("commands-play")]
    [InlineData("move-pos-stepped-true")]
    [InlineData("move-pos-rot-stepped-true")]
    [InlineData("position-sync-stepped-true")]
    [InlineData("position-sync-linear")]
    [InlineData("login")]
    [InlineData("respawn")]
    [InlineData("explode")]
    [InlineData("entity-data-item")]
    [InlineData("slot-item")]
    [InlineData("recipe-book")]
    public void Protocol777DoesNotWriteTheSameBody(string name)
    {
        NativeCase row = Cases.Value[name];
        object packet = BoundCodec.At(778, row.Phase, row.Flow, row.Packet).DecodeFrame(row.Body);
        BoundPacketCodec older = BoundCodec.At(777, row.Phase, row.Flow, row.Packet);

        byte[]? body = null;
        Exception? error = Record.Exception(() => body = older.Encode(packet));

        Assert.True(error is not null || !row.Body.AsSpan().SequenceEqual(body), $"{name}: protocol 777 writes the 26.4 body");
    }

    [Theory]
    [InlineData("minecraft:setup_compression", ProtocolPhase.Login)]
    [InlineData("minecraft:apply_options", ProtocolPhase.Login)]
    [InlineData("minecraft:commands", ProtocolPhase.Configuration)]
    [InlineData("minecraft:add_entity_motion", ProtocolPhase.Play)]
    public void PacketsNewIn26Point4AreUnboundOn777(string identifier, ProtocolPhase phase)
    {
        Assert.False(BoundCodec.IsImplementedAt(777, phase, PacketFlow.Clientbound, identifier));
        Assert.True(BoundCodec.IsImplementedAt(778, phase, PacketFlow.Clientbound, identifier));
    }

    [Fact]
    public void HandshakeCarriesPropertiesInTheAddress()
    {
        string address = HandshakeCodecs.AddressWithProperties("mc.example.test", new OrderedDictionary<string, string>
        {
            ["_o"] = "play.example.test:25565",
            ["key with space"] = "a&b=c/\u00e9",
            ["empty"] = string.Empty,
        });

        var packet = Decode<ServerboundHandshakePacket>("intention-properties");

        Assert.Equal(address, packet.ServerAddress);
        Assert.Equal(3, packet.NextState);
        Assert.Equal("mc.example.test", HandshakeCodecs.AddressWithProperties("mc.example.test", null));
    }

    [Fact]
    public void LoginOptionsDecode()
    {
        Assert.Equal(LoginConnectionOptions.Compression, Decode<ClientboundLoginFinishedPacket>("login-finished-compression").Options);
        Assert.Equal(LoginConnectionOptions.Encryption | LoginConnectionOptions.Compression, Decode<ClientboundApplyOptionsPacket>("apply-options-both").Options);
        Assert.Equal(256, Decode<ClientboundSetupCompressionPacket>("setup-compression").Threshold);
    }

    [Fact]
    public void TransferCarriesProperties()
    {
        Assert.Equal("abc", Decode<ClientboundTransferPacket>("transfer-play").Properties["token"]);
        Assert.Equal("abc", Decode<ClientboundConfigTransferPacket>("transfer-configuration").Properties["token"]);
        Assert.Empty(Decode<ClientboundTransferPacket>("transfer-empty-play").Properties);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteppedMovementDecodes(bool start)
    {
        EntityMoveStep[] steps = [new(1, 1, 2, -3), new(200, 400, 0, -500)];

        var move = Decode<ClientboundMoveEntityPosPacket>($"move-pos-stepped-{(start ? "true" : "false")}");
        Assert.Equal(steps, move.Steps);
        Assert.Equal(start, move.StartImmediately);
        Assert.True(move.OnGround);

        var turn = Decode<ClientboundMoveEntityPosRotPacket>($"move-pos-rot-stepped-{(start ? "true" : "false")}");
        Assert.Equal(steps, turn.Steps);
        Assert.Equal(start, turn.StartImmediately);
        Assert.False(turn.OnGround);

        var sync = Decode<ClientboundEntityPositionSyncPacket>($"position-sync-stepped-{(start ? "true" : "false")}");
        Assert.Equal(45f, sync.Path!.HeadYRot);
        Assert.Equal(90f, sync.Values.YRot);
        Assert.Equal(-30f, sync.Values.XRot);
        Assert.Equal(new Vec3d(1.75, 65, -2.5), Assert.IsType<EntityPositionPath.Stepped>(sync.Path).Steps[1].Position);
    }

    [Fact]
    public void LinearMovementDecodes()
    {
        var move = Decode<ClientboundMoveEntityPosPacket>("move-pos-linear");
        Assert.Equal((100, -200, 4096), (move.DeltaX, move.DeltaY, move.DeltaZ));
        Assert.Empty(move.Steps);
        Assert.Equal(new Vec3d(1.5, 64, -2.25), Assert.IsType<EntityPositionPath.Linear>(Decode<ClientboundEntityPositionSyncPacket>("position-sync-linear").Path).Position);
    }

    [Fact]
    public void SpawnInfoOmitsSeedAndDebug()
    {
        var login = Decode<ClientboundLoginPacket>("login");
        foreach (CommonPlayerSpawnInfo info in new[] { login.SpawnInfo, Decode<ClientboundRespawnPacket>("respawn").SpawnInfo! })
        {
            Assert.Equal("minecraft:overworld", info.Dimension);
            Assert.Equal(0, info.Seed);
            Assert.False(info.IsDebug);
            Assert.True(info.IsFlat);
            Assert.Equal(30, info.PortalCooldown);
            Assert.Equal(63, info.SeaLevel);
        }

        Assert.True(login.OnlineMode);
        Assert.False(login.EnforcesSecureChat);
    }

    [Fact]
    public void ExplosionHasNoKnockback()
    {
        var packet = Decode<ClientboundExplodePacket>("explode");

        Assert.Null(packet.Knockback);
        Assert.Equal(4f, packet.Radius);
        Assert.Equal(5, packet.BlockCount);
        Assert.Equal([0.5f, 1f], packet.BlockParticles.Select(particle => particle.Scaling));
        Assert.Equal([1, 2], packet.BlockParticles.Select(particle => particle.Weight));
    }

    [Fact]
    public void ItemTooltipCarriesSplitLines()
    {
        var packet = Decode<ClientboundContainerSetSlotPacket>("slot-item");

        Assert.True(packet.Item.Components.TryGet(DataComponents.TooltipDisplay, out TooltipDisplayComponent? display));
        Assert.False(display!.SplitLines);
        Assert.True(display.HideTooltip);
        Assert.Equal(2, display.HiddenComponents.Count);
    }

    [Fact]
    public void ChunkKeepsOneBiomePerBlock()
    {
        ChunkColumn column = Decode<ClientboundLevelChunkPacket>("chunk-block-biomes").Column;
        ChunkSection single = Assert.IsType<ChunkSection>(column.GetSection(0));
        ChunkSection mixed = Assert.IsType<ChunkSection>(column.GetSection(1));

        Assert.True(single.HasBlockBiomes);
        Assert.Equal(15, single.GetBiomeIdAtBlock(1, 2, 3));
        Assert.Equal(42, single.GetBiomeIdAtBlock(0, 2, 3));
        for (int i = 0; i < 4096; i++)
            Assert.Equal(i % 20, mixed.GetBiomeIdAtBlock(i & 15, i >> 8, (i >> 4) & 15));
    }

    // These packets write parts of their received bytes back, so the older era has to fail on the read side.
    [Theory]
    [InlineData("chunk-block-biomes")]
    [InlineData("particles-item")]
    public void Protocol777RejectsTheBody(string name)
    {
        NativeCase row = Cases.Value[name];
        Assert.ThrowsAny<Exception>(() => BoundCodec.At(777, row.Phase, row.Flow, row.Packet).DecodeFrame(row.Body));
    }

    [Fact]
    public void NewCommandArgumentsDecode()
    {
        CommandTreeData tree = Decode<ClientboundCommandsPacket>("commands-play").Tree;
        CommandArgumentData Argument(string name) => tree.Nodes.Single(node => node.Name == name).Argument!;

        Assert.Equal(new PatternArgumentProperties("x?", null), Argument("pattern2").Properties);
        Assert.NotNull(Assert.IsType<PatternArgumentProperties>(Argument("pattern").Properties).ErrorMessage);
        Assert.Equal((1, 9), Assert.IsType<IntegerArgumentProperties>(Argument("a2").Properties) is var bounds ? (bounds.Min, bounds.Max) : default);
        Assert.Equal(1000, Assert.IsType<TimeArgumentProperties>(Argument("a9").Properties).Max);
        Assert.True(Assert.IsType<CoordinatesArgumentProperties>(Argument("a11").Properties).CenterCorrect);
        Assert.False(Assert.IsType<CoordinatesArgumentProperties>(Argument("a12").Properties).CenterCorrect);
        Assert.IsType<ContextKeySetArgumentProperties>(Argument("a15").Properties);
        Assert.Equal(["one", "two"], Argument("word").SuggestionLiterals!.Value.ToArray());
        Assert.Equal(tree.Nodes.Length, Decode<ClientboundConfigCommandsPacket>("commands-configuration").Tree.Nodes.Length);
    }

    [Theory]
    [InlineData(778)]
    [InlineData(779)]
    public void FullVanillaCommandTreeRoundTrips(int protocol)
    {
        byte[] body = File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "fixtures", "commands", "778", "declare-commands-native.bin"));
        BoundPacketCodec codec = BoundCodec.At(protocol, PacketFlow.Clientbound, "minecraft:commands");

        var packet = Assert.IsType<ClientboundCommandsPacket>(codec.DecodeFrame(body));

        Assert.Equal(body, codec.Encode(packet));
        Assert.Contains(packet.Tree.Nodes, node => node.Name == "gamemode");
        Assert.All(packet.Tree.Nodes.Where(node => node.Argument is not null), node => Assert.StartsWith("minecraft:", node.Argument!.ParserName, StringComparison.Ordinal));
    }

    private static T Decode<T>(string name)
        where T : IPacket
    {
        NativeCase row = Cases.Value[name];
        return Assert.IsType<T>(BoundCodec.At(778, row.Phase, row.Flow, row.Packet).DecodeFrame(row.Body));
    }

    private static IReadOnlyDictionary<string, NativeCase> ReadCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "Java26_4Packets.native.json")));
        return document.RootElement.GetProperty("cases").EnumerateArray().Select(static row =>
        {
            ProtocolPhase phase = Enum.Parse<ProtocolPhase>(row.GetProperty("phase").GetString()!, ignoreCase: true);
            return new NativeCase(
                row.GetProperty("name").GetString()!,
                phase,
                phase == ProtocolPhase.Handshake ? PacketFlow.Serverbound : PacketFlow.Clientbound,
                row.GetProperty("packet").GetString()!,
                Convert.FromHexString(row.GetProperty("body_hex").GetString()!),
                row.TryGetProperty("protocol", out JsonElement protocol) ? protocol.GetInt32() : null);
        }).ToDictionary(static row => row.Name);
    }

    private sealed record NativeCase(string Name, ProtocolPhase Phase, PacketFlow Flow, string Packet, byte[] Body, int? Protocol);
}
