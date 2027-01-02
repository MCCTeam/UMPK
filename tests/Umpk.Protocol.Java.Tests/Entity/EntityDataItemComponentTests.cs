using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Item;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;
using static Umpk.Protocol.Java.Tests.Support.LiteralFrame;

namespace Umpk.Protocol.Java.Tests.Entity;

/// <summary>Item metadata carries the component ids of its own protocol. 1.21 put <c>jukebox_playable</c> at id 42, so every id from 42 on differs from 1.20.5.</summary>
public sealed class EntityDataItemComponentTests
{
    private const int ItemSerializer = 7;

    private static readonly byte[] JukeboxPayload = [.. new byte[] { 0 }, .. Str("minecraft:pigstep"), 0];

    private static readonly byte[] ProfilePayload = [1, .. Str("Steve"), 1, .. Uuid(SampleUuid), 1, .. Str("textures"), .. Str("e30="), 0];

    private static readonly byte[] ContainerPayload = [.. VarInt(2), .. VarInt(0), .. VarInt(5), .. VarInt(ItemTestRegistries.Stone), 0, 0];

    [Fact]
    public void JukeboxPlayableIsId42From1_21()
    {
        JukeboxPlayableComponent playable = Decode(767, 42, JukeboxPayload, DataComponents.JukeboxPlayable);

        Assert.Equal(Identifier.Minecraft("pigstep"), playable.ReferenceKey);
        Assert.False(playable.ShowInTooltip);
    }

    [Theory]
    [InlineData(766, 46)]
    [InlineData(767, 47)]
    public void ProfileUsesTheIdOfItsProtocol(int protocol, int id)
    {
        ProfileComponent profile = Decode(protocol, id, ProfilePayload, DataComponents.Profile);

        Assert.Equal("Steve", profile.Profile.Name);
        Assert.Equal(SampleUuid, profile.Profile.Id);
        Assert.Equal("textures", Assert.Single(profile.Profile.Properties).Name);
    }

    [Theory]
    [InlineData(766, 51)]
    [InlineData(767, 52)]
    public void ContainerUsesTheIdOfItsProtocol(int protocol, int id)
    {
        ContainerComponent container = Decode(protocol, id, ContainerPayload, DataComponents.Container);

        Assert.Equal(2, container.Items.Count);
        Assert.True(container.Items[0].Item.IsEmpty);
        Assert.Equal(5, container.Items[1].Item.Count);
    }

    private static T Decode<T>(int protocol, int componentId, byte[] payload, DataComponentType<T> type)
        where T : class
    {
        BoundPacketCodec codec = Clientbound(protocol, "set_entity_data");
        byte[] frame = Cat(
            VarInt(300), [8], VarInt(ItemSerializer),
            VarInt(1), VarInt(ItemTestRegistries.Stone), VarInt(1), VarInt(0), VarInt(componentId), payload,
            [9], VarInt(1), VarInt(77), [0xFF]);
        var packet = Assert.IsType<ClientboundSetEntityDataPacket>(codec.DecodeFrame(frame));

        Assert.Empty(packet.Metadata.RawTail);
        Assert.Equal(2, packet.Metadata.Entries.Count);
        Assert.Equal(77, packet.Metadata.Entries[1].Value.AsVarInt());
        Assert.Equal(frame, codec.Encode(packet));
        ItemStack stack = Assert.IsType<ItemStack>(packet.Metadata.Entries[0].Value.AsSlot());
        return Assert.IsType<T>(stack.Components.Get(type));
    }
}
