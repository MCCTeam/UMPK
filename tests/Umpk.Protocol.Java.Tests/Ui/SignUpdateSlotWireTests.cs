using System.Buffers.Binary;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests;

/// <summary>From 26.3 vanilla writes sign_update as the position, the four lines and then the side as a VarInt (<c>SignTextSlot</c>: back 0, front 1). 26.2 and older write a front-text boolean before the lines, and a 26.3 server drops the connection on that body.</summary>
public sealed class SignUpdateSlotWireTests
{
    [Theory]
    [InlineData(777, true, 1)]
    [InlineData(777, false, 0)]
    [InlineData(778, true, 1)]
    [InlineData(779, false, 0)]
    public void SideFollowsTheLines(int protocol, bool front, byte slot)
    {
        var packet = new ServerboundSignUpdatePacket(new BlockPos(10, 64, -30), front, "a", "b", "c", "d");
        byte[] expected = new byte[8 + 8 + 1];
        BinaryPrimitives.WriteInt64BigEndian(expected, (10L << 38) | ((-30L & 0x3FFFFFF) << 12) | 64L);
        byte[] lines = [1, (byte)'a', 1, (byte)'b', 1, (byte)'c', 1, (byte)'d', slot];
        lines.CopyTo(expected, 8);

        BoundPacketCodec codec = BoundCodec.At(protocol, ProtocolPhase.Play, PacketFlow.Serverbound, "minecraft:sign_update");

        Assert.Equal(expected, codec.Encode(packet));
    }
}
