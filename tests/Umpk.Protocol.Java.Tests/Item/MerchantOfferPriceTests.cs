using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>The server sends the base price and the numbers that change it. The price itself comes from the formula in vanilla's <c>MerchantOffer.getCostA</c>, which is the same from 1.14 to 26.4.1. Only 1.14 sends the finished price.</summary>
public class MerchantOfferPriceTests
{
    /// <summary>Every wire form that carries the demand.</summary>
    private static readonly (string Name, PacketCodec<ClientboundMerchantOffersPacket> Codec)[] WithDemand =
    [
        ("1.14.4", MerchantCodecs.MerchantOffersV1_14_4),
        ("1.19", MerchantCodecs.MerchantOffersV1_19),
        ("1.20.2", MerchantCodecs.MerchantOffersV1_20_2),
        ("1.20.5", MerchantCodecs.MerchantOffersV1_20_5),
        ("1.21", MerchantCodecs.MerchantOffersV1_21),
        ("1.21.5", MerchantCodecs.MerchantOffers770),
        ("26.1", MerchantCodecs.MerchantOffers776),
    ];

    [Theory]
    [InlineData(10, 0, 0, .05f, 10)]
    [InlineData(10, -3, 0, .05f, 7)]
    [InlineData(10, 0, 10, .05f, 15)]
    [InlineData(10, -3, 10, .05f, 12)]
    [InlineData(10, 0, 5, .05f, 12)]
    [InlineData(10, 0, -8, .2f, 10)]
    [InlineData(10, -50, 0, .05f, 1)]
    [InlineData(10, 0, 200, .2f, 64)]
    public void TheFirstCost_FollowsTheVanillaFormula(int basePrice, int specialPrice, int demand, float multiplier, int expected)
    {
        foreach ((string name, PacketCodec<ClientboundMerchantOffersPacket> codec) in WithDemand)
        {
            MerchantOffer offer = Receive(codec, ItemTestRegistries.Stone, basePrice, specialPrice, demand, multiplier);

            Assert.Equal((name, expected), (name, offer.AdjustedFirstCost.Count));
            Assert.Equal((name, basePrice), (name, offer.BaseFirstCost.Count));
            Assert.Equal(offer.BaseFirstCost, offer.AdjustedFirstCost.WithCount(basePrice));
        }
    }

    /// <summary>1.14.1 to 1.14.3 do not send the demand, so only the special price can apply.</summary>
    [Fact]
    public void WithoutDemandOnTheWire_OnlyTheSpecialPriceCounts()
    {
        Assert.Equal(7, Receive(MerchantCodecs.MerchantOffersV1_14_1, ItemTestRegistries.Stone, 10, -3, 10, .05f).AdjustedFirstCost.Count);
        Assert.Equal(7, Receive(MerchantCodecs.MerchantOffersV1_14_3, ItemTestRegistries.Stone, 10, -3, 10, .05f).AdjustedFirstCost.Count);
    }

    /// <summary>A 1.14 server sends the finished price next to the special price. Applying the special price again would report 7 for an offer that costs 10.</summary>
    [Fact]
    public void TheCostOfA1_14Server_IsAlreadyThePrice() =>
        Assert.Equal(10, Receive(MerchantCodecs.MerchantOffersV1_14, ItemTestRegistries.Stone, 10, -3, 10, .05f).AdjustedFirstCost.Count);

    /// <summary>The price never exceeds one stack of the item.</summary>
    [Fact]
    public void AnItemThatDoesNotStack_CostsOne()
    {
        foreach ((string name, PacketCodec<ClientboundMerchantOffersPacket> codec) in WithDemand)
            Assert.Equal((name, 1), (name, Receive(codec, ItemTestRegistries.DiamondSword, 1, 4, 10, .2f).AdjustedFirstCost.Count));
    }

    /// <summary>Only the base price goes on the wire, so the price change must not leak into a forwarded packet.</summary>
    [Fact]
    public void AForwardedOffer_KeepsItsBytes()
    {
        foreach ((string name, PacketCodec<ClientboundMerchantOffersPacket> codec) in WithDemand)
        {
            byte[] wire = ItemCodecRoundTrip.Encode(codec, Packet(ItemTestRegistries.Stone, 10, -3, 10, .05f));
            var reader = new PacketReader(wire);
            Assert.Equal((name, Convert.ToHexString(wire)), (name, Convert.ToHexString(ItemCodecRoundTrip.Encode(codec, codec.Decode(ref reader, ItemTestRegistries.Context)))));
        }
    }

    private static MerchantOffer Receive(PacketCodec<ClientboundMerchantOffersPacket> codec, int item, int basePrice, int specialPrice, int demand, float multiplier) =>
        Assert.Single(ItemCodecRoundTrip.Cycle(codec, Packet(item, basePrice, specialPrice, demand, multiplier)).Offers.Offers);

    private static ClientboundMerchantOffersPacket Packet(int item, int basePrice, int specialPrice, int demand, float multiplier)
    {
        var cost = new ItemStack(ItemTestRegistries.Item(item), basePrice);
        var result = new ItemStack(ItemTestRegistries.Item(ItemTestRegistries.Stone), 1);
        return new ClientboundMerchantOffersPacket(3, new MerchantOffers(
            [new MerchantOffer(cost, cost, SecondCost: null, result, Uses: 0, MaxUses: 12, Xp: 2, multiplier, specialPrice, demand)], VillagerLevel: 1));
    }
}
