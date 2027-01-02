using System.Globalization;
using Umpk.Protocol.Java.Codecs;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>Every 26.2 component against the bytes and hashes of the official 26.2 classes. Protocol 775 shares these codecs.</summary>
public sealed class ItemComponentEarlierHashTests
{
    private const int Protocol = JavaProtocols.V26_2;

    [Fact]
    public void EveryPayloadRoundTripsAndHashesLikeVanilla()
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(Protocol);
        PacketCodecContext context = vectors.Context(Protocol);
        ItemComponentTable table = ItemComponentVectors.Table(Protocol);
        var failures = new List<string>();
        foreach (ComponentVector vector in vectors.Components)
        {
            try
            {
                ItemComponentCodec codec = ItemComponentVectors.Codec(table, vector.Component.ToString());
                object value = ItemComponentVectors.Decode(codec, vector.Input ?? vector.Payload, context);
                Assert.Equal(Convert.ToHexString(vector.Payload), Convert.ToHexString(ItemComponentVectors.Encode(codec, value, context)));
                if (vector.Hash is { } hash)
                    Assert.Equal(hash, codec.Hash(new HashOps(), value, context));
                else
                    Assert.Throws<ComponentHashUnavailableException>(() => codec.Hash(new HashOps(), value, context));
            }
            catch (Exception exception)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{vector}: {exception.GetType().Name} {exception.Message}"));
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
