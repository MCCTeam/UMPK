using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Item;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.Text;
using Xunit;
using static Umpk.Protocol.Java.Tests.Support.LiteralFrame;

namespace Umpk.Protocol.Java.Tests.Robustness;

/// <summary>Vanilla gives an enum id that it does not know a defined meaning: most enums fall back to the first value, some wrap around, and only the plain ordinal form is refused.</summary>
public sealed class UnknownEnumIdTests
{
    private static readonly BlockPos Position = new(1, 2, 3);

    public static TheoryData<int> Protocols => [777, 778, 779];

    [Theory]
    [MemberData(nameof(Protocols))]
    public void EveryUnknownAnimationIsIgnored(int protocol)
    {
        BoundPacketCodec codec = Clientbound(protocol, "animate");
        for (int wire = 3; wire <= byte.MaxValue; wire++)
        {
            byte[] frame = [5, (byte)wire];
            var packet = Assert.IsType<ClientboundAnimatePacket>(codec.DecodeFrame(frame));

            // 0 to 5 are the actions of the earlier versions.
            Assert.True(packet.Action > 5, $"Wire action {wire} became the known action {packet.Action}.");
            if (wire <= 252)
                Assert.Equal(frame, codec.Encode(packet));
        }
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void AnUnknownPositionPathIsLinear(int protocol)
    {
        foreach (int type in new[] { 2, 77, -1, int.MinValue })
        {
            byte[] frame = [.. VarInt(15), .. VarInt(type), .. F64(1), .. F64(2), .. F64(-3), .. F32(90), .. F32(0), .. protocol >= 778 ? F32(0) : [], 1];
            var packet = Assert.IsType<ClientboundEntityPositionSyncPacket>(Clientbound(protocol, "entity_position_sync").DecodeFrame(frame));

            Assert.Equal(new Vec3d(1, 2, -3), Assert.IsType<EntityPositionPath.Linear>(packet.Path).Position);
            Assert.True(packet.OnGround);
        }
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void AnUnknownSwingIsTheMainHandWithoutAnAnimation(int protocol)
    {
        BoundPacketCodec codec = Clientbound(protocol, "swing_animation");

        Assert.Equal(new ClientboundSwingAnimationPacket(9, 1, 2, 6), codec.DecodeFrame([9, 1, 2, 6]));
        Assert.Equal(new ClientboundSwingAnimationPacket(9, 0, 0, 6), codec.DecodeFrame([9, 2, 3, 6]));
        Assert.Equal(new ClientboundSwingAnimationPacket(9, 0, 0, 6), codec.DecodeFrame([9, .. VarInt(-1), .. VarInt(-1), 6]));
    }

    [Theory]
    [InlineData(0, 0, 0, -1)]
    [InlineData(3, 4, 3, 3)]
    [InlineData(4, 5, 0, 0)]
    [InlineData(300, 500, 0, 0)]
    [InlineData(-1, -1, 0, 0)]
    public void AnUnknownGameTypeIsSurvival(int wire, int previousWire, int gameType, int previous)
    {
        foreach (bool seedAndDebug in new[] { true, false })
        {
            byte[] bytes = [0, .. Str("minecraft:overworld"), .. seedAndDebug ? I64(7) : [], .. VarInt(wire), .. VarInt(previousWire), .. seedAndDebug ? new byte[1] : [], 0, 0, 0, 63];
            var reader = new PacketReader(bytes);
            CommonPlayerSpawnInfo info = CommonSpawnInfoCodec.Read(ref reader, seedAndDebug ? CommonSpawnInfoWire.V26_3 : CommonSpawnInfoWire.V26_4);

            Assert.Equal(0, reader.Remaining);
            Assert.Equal((gameType, previous), (info.GameType, info.PreviousGameType));
        }
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void TheDifficultyWrapsAround(int protocol)
    {
        BoundPacketCodec codec = Serverbound(protocol, "change_difficulty");

        foreach ((int wire, byte difficulty) in new (int, byte)[] { (3, 3), (4, 0), (7, 3), (-1, 3), (-4, 0), (int.MinValue, 0) })
            Assert.Equal(new ServerboundChangeDifficultyPacket(difficulty), codec.DecodeFrame(VarInt(wire)));
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void TestBlocksFallBackToTheirFirstValues(int protocol)
    {
        foreach ((int mode, int expected) in new[] { (3, 3), (4, 0), (-1, 0) })
            Assert.Equal(new ServerboundSetTestBlockPacket(Position, expected, "m"), Decode(protocol, "set_test_block", new ServerboundSetTestBlockPacket(Position, mode, "m")));

        var known = new ServerboundTestInstanceBlockActionPacket(Position, 6, null, Position, 3, true, 2, null);
        Assert.Equal(known, Decode(protocol, "test_instance_block_action", known));
        Assert.Equal(known with { Action = 0, Rotation = 1, Status = 0 }, Decode(protocol, "test_instance_block_action", known with { Action = 7, Rotation = 5, Status = 3 }));
        Assert.Equal(known with { Action = 0, Rotation = 3, Status = 0 }, Decode(protocol, "test_instance_block_action", known with { Action = -1, Rotation = -1, Status = -1 }));
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void AStructureBlockEditIsReadAsVanillaReadsIt(int protocol)
    {
        var known = new ServerboundSetStructureBlockPacket(Position, 3, 3, "n", new BlockPos(-48, 0, 48), new BlockPos(0, 1, 48), 2, 3, "d", true, false, true, false, 1f, 5);
        Assert.Equal(known, Decode(protocol, "set_structure_block", known));
        Assert.Equal(
            known with { Rotation = 2, Integrity = 0f },
            Decode(protocol, "set_structure_block", known with { Rotation = -2, Offset = new BlockPos(-128, 0, 127), Size = new BlockPos(-5, 1, 49), Integrity = -3f }));

        foreach (ServerboundSetStructureBlockPacket unknown in new[] { known with { Action = 4 }, known with { Mode = 4 }, known with { Mirror = 3 }, known with { Action = -1 } })
            Assert.Throws<ProtocolViolationException>(() => Decode(protocol, "set_structure_block", unknown));
    }

    [Theory]
    [InlineData(776, 9, 9)]
    [InlineData(777, 9, 0)]
    [InlineData(778, 9, 0)]
    [InlineData(778, -1, 0)]
    [InlineData(778, 2, 2)]
    public void AnUnknownAdvancementFrameIsATaskFrom26_3(int protocol, int wire, int expected)
    {
        var display = new AdvancementDisplayInfo(Component.Text("t"), Component.Text("d"), new ItemStack(ItemTestRegistries.Item(ItemTestRegistries.Stone), 1), (AdvancementFrameType)wire, null, true, false, 0, 0);
        var entry = new AdvancementEntry(Identifier.Minecraft("a"), new AdvancementNode(null, display, [], [], false)) { PositionX = 0, PositionY = 0 };
        var packet = new ClientboundUpdateAdvancementsPacket(false, [entry], [], [], true);
        BoundPacketCodec codec = Clientbound(protocol, "update_advancements");

        var decoded = Assert.IsType<ClientboundUpdateAdvancementsPacket>(codec.DecodeFrame(codec.Encode(packet)));
        Assert.Equal((AdvancementFrameType)expected, Assert.Single(decoded.Added).Value.Display!.Frame);
    }

    private static object Decode(int protocol, string identifier, IPacket packet)
    {
        BoundPacketCodec codec = Serverbound(protocol, identifier);
        return codec.DecodeFrame(codec.Encode(packet));
    }
}
