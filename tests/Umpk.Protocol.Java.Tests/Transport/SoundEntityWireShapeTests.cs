using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Transport;

/// <summary><c>ClientboundSoundEntityPacket.write</c>: a plain sound id through 1.19.2 and a seed from 1.19. From 1.19.3 an id counts from one, and zero starts a sound that the server describes itself.</summary>
public sealed class SoundEntityWireShapeTests
{
    private static readonly byte[] s_tail = [7, 0xac, 0x02, 0x3f, 0, 0, 0, 0x3f, 0x80, 0, 0];
    private static readonly byte[] s_seed = [0, 0, 0, 0, 0, 0, 0, 9];

    [Theory]
    [InlineData(477, 0, 0, false)]
    [InlineData(498, 5, 5, false)]
    [InlineData(754, 5, 5, false)]
    [InlineData(758, 0, 0, false)]
    [InlineData(759, 0, 0, true)]
    [InlineData(760, 5, 5, true)]
    [InlineData(761, 6, 5, true)]
    [InlineData(767, 1, 0, true)]
    [InlineData(779, 6, 5, true)]
    public void AnEntitySound_HasTheFormOfItsRelease(int protocol, byte written, int sound, bool seeded)
    {
        byte[] frame = [written, .. s_tail, .. seeded ? s_seed : []];
        var codec = BoundCodec.At(protocol, PacketFlow.Clientbound, "minecraft:sound_entity");
        var packet = Assert.IsType<ClientboundSoundEntityPacket>(codec.DecodeFrame(frame));
        Assert.Equal(new ClientboundSoundEntityPacket(new SoundEventHolder(sound, null, null), 7, 300, 0.5F, 1F, seeded ? 9L : 0L), packet);
        Assert.Equal(frame, codec.Encode(packet));
    }

    [Fact]
    public void ADescribedSound_KeepsItsName()
    {
        byte[] frame = [0, 3, (byte)'a', (byte)':', (byte)'b', 0, .. s_tail, .. s_seed];
        var codec = BoundCodec.At(761, PacketFlow.Clientbound, "minecraft:sound_entity");
        var packet = Assert.IsType<ClientboundSoundEntityPacket>(codec.DecodeFrame(frame));
        Assert.Equal("a:b", packet.Sound.InlineName);
        Assert.Equal(frame, codec.Encode(packet));
    }
}
