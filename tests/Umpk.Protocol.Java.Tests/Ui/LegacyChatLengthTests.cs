using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests;

/// <summary>The unsigned chat string holds 100 characters up to 1.10 and 256 from 1.11 through 1.18.2 (1.16.5 <c>ServerboundChatPacket</c> reads <c>readUtf(256)</c>).</summary>
public sealed class LegacyChatLengthTests
{
    [Theory]
    [InlineData(315)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(758)]
    public void ChatLineOf256CharactersEncodes(int protocol)
    {
        var packet = new ServerboundLegacyChatPacket(new string('a', 256));
        BoundPacketCodec codec = BoundCodec.At(protocol, ProtocolPhase.Play, PacketFlow.Serverbound, "minecraft:chat");

        Assert.Equal(258, codec.Encode(packet).Length);
    }
}
