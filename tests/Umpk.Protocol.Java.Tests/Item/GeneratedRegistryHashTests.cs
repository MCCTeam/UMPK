using Umpk.Data.Java;
using Umpk.Game.Items;
using Umpk.Protocol.Java.Codecs;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>A live session takes the names of potions, block entity types and villager types from the generated registries, because no server sends them. Their hashes must equal the ones of the official classes without help from the fixture's registries.</summary>
public sealed class GeneratedRegistryHashTests
{
    public static TheoryData<int, string, string> Vectors
    {
        get
        {
            var data = new TheoryData<int, string, string>();
            for (int protocol = JavaProtocols.V1_21_5; protocol <= JavaProtocols.V26_4_1; protocol++)
            {
                data.Add(protocol, "potion_contents", "potion");

                // The component has carried its block entity type since 1.21.9.
                if (protocol >= JavaProtocols.V1_21_9)
                    data.Add(protocol, "block_entity_data", "chest");
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void TheGeneratedNamesAreEnoughForTheHash(int protocol, string component, string name)
    {
        ComponentVector vector = ItemComponentVectors.At(Math.Max(protocol, JavaProtocols.V26_2))[component, name];
        ItemComponentTable table = ItemPacketCodecShared.HashedStackComponentEras.Last(era => era.Protocol <= protocol).Table;
        var context = new PacketCodecContext(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);
        Assert.True(table.TryGetCodec(table.WireId(DataComponents.Unmodeled(vector.Component)), out ItemComponentCodec? codec));

        object value = ItemComponentVectors.Decode(codec, vector.Payload, context);

        Assert.Equal(vector.Hash, codec.Hash(new HashOps(), value, context));
    }

    [Theory]
    [InlineData(JavaProtocols.V26_3)]
    [InlineData(JavaProtocols.V26_4)]
    [InlineData(JavaProtocols.V26_4_1)]
    public void EveryVillagerTypeHashesWithItsGeneratedName(int protocol)
    {
        ItemComponentTable table = ItemComponentVectors.Table(protocol);
        var context = new PacketCodecContext(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);
        Assert.True(table.TryGetCodec(table.WireId(DataComponents.VillagerVariant), out ItemComponentCodec? codec));
        ComponentVector[] vectors = [.. ItemComponentVectors.At(protocol).Components.Where(static vector => vector.Component == DataComponents.VillagerVariant.Id)];
        Assert.Equal(7, vectors.Length);
        foreach (ComponentVector vector in vectors)
            Assert.Equal(vector.Hash, codec.Hash(new HashOps(), ItemComponentVectors.Decode(codec, vector.Payload, context), context));
    }
}
