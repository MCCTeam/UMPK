using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Ui;

/// <summary>The 1.8 sign update and the 1.12.1/1.12.2 recipe placement, against bytes the official servers' own packet classes wrote.</summary>
public sealed class LegacyActionPacketTests
{
    [Fact]
    public void SignUpdate_1_8_WritesEachLineAsATextComponent()
    {
        const string vanilla = "FFFFFD01180001590C22616C706861206C696E652202222234225C7530303363625C7530303365205C7530303236205C7530303237715C7530303237205C7530303364205C22785C22205C5C220F22C3A9E282AC5C75323032385C7422";
        var packet = new ServerboundSignUpdatePacket(new BlockPos(-12, 70, 345), true, "alpha line", "", "<b> & 'q' = \"x\" \\", "é€\u2028\t");
        var bound = BoundCodec.At(47, PacketFlow.Serverbound, "minecraft:sign_update");

        Assert.Equal(vanilla, Convert.ToHexString(bound.Encode(packet)));
        Assert.Equal(packet, bound.DecodeFrame(Convert.FromHexString(vanilla)));
    }

    [Theory]
    [InlineData("{\"text\":\"a\",\"extra\":[\"b\"]}", "ab")]
    [InlineData("\"c\"", "c")]
    public void SignUpdate_1_8_ReadsAComponentAsItsPlainText(string json, string line)
    {
        var bound = BoundCodec.At(47, PacketFlow.Serverbound, "minecraft:sign_update");
        byte[] text = System.Text.Encoding.UTF8.GetBytes(json);
        byte[] frame = [0, 0, 0, 0, 0, 0, 0, 0, (byte)text.Length, .. text, 2, .. "\"\""u8, 2, .. "\"\""u8, 2, .. "\"\""u8];

        Assert.Equal(line, Assert.IsType<ServerboundSignUpdatePacket>(bound.DecodeFrame(frame)).Line1);
    }

    [Fact]
    public void SignUpdate_1_8_RejectsALineThatIsNotAComponent()
    {
        var bound = BoundCodec.At(47, PacketFlow.Serverbound, "minecraft:sign_update");
        byte[] frame = [0, 0, 0, 0, 0, 0, 0, 0, 5, .. "alpha"u8, 2, .. "\"\""u8, 2, .. "\"\""u8, 2, .. "\"\""u8];

        Assert.ThrowsAny<ProtocolViolationException>(() => bound.DecodeFrame(frame));
    }

    [Theory]
    [InlineData(338)]
    [InlineData(340)]
    public void PlaceRecipe_1_12_CarriesTheCraftingManagerId(int protocol)
    {
        var bound = BoundCodec.At(protocol, PacketFlow.Serverbound, "minecraft:place_recipe");
        foreach ((string vanilla, ServerboundPlaceRecipePacket packet) in ((string, ServerboundPlaceRecipePacket)[])[("00E80200", new(0, 360, false)), ("07E80201", new(7, 360, true))])
        {
            Assert.Equal(vanilla, Convert.ToHexString(bound.Encode(packet)));
            Assert.Equal(packet, bound.DecodeFrame(Convert.FromHexString(vanilla)));
        }
    }
}
