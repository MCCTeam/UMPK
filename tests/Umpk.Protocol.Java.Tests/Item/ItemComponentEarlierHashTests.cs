using System.Globalization;
using Umpk.Protocol.Java.Codecs;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>The components that 26.2 models against the bytes and hashes of the official 26.2 classes. The data forms are the same back to 1.21.5 unless a codec has its own step.</summary>
public sealed class ItemComponentEarlierHashTests
{
    private const int Protocol = JavaProtocols.V26_2;

    /// <summary>The values that the 26.2 table refuses or reduces: adventure predicates other than damage, the hash of their exact matchers, attribute displays and hidden effects.</summary>
    private static readonly HashSet<string> Reduced =
    [
        "minecraft:can_break list",
        "minecraft:can_break partial_enchantments",
        "minecraft:can_break partial_custom_data",
        "minecraft:can_break partial_firework",
        "minecraft:can_break partial_fireworks",
        "minecraft:can_break partial_container",
        "minecraft:can_break partial_bundle",
        "minecraft:can_break partial_writable_book",
        "minecraft:can_break partial_written_book",
        "minecraft:can_break partial_attributes",
        "minecraft:can_break partial_trim",
        "minecraft:can_break partial_jukebox",
        "minecraft:can_break partial_villager",
        "minecraft:attribute_modifiers displays",
        "minecraft:consumable hidden_effects",
        "minecraft:death_protection hidden_effects",
    ];

    [Fact]
    public void EveryModeledPayloadRoundTripsAndHashesLikeVanilla()
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(Protocol);
        PacketCodecContext context = vectors.Context(Protocol);
        ItemComponentTable table = ItemComponentVectors.Table(Protocol);
        var failures = new List<string>();
        int modeled = 0;
        foreach (ComponentVector vector in vectors.Components)
        {
            if (!table.TryGetCodec(table.WireId(Umpk.Game.Items.DataComponents.Unmodeled(vector.Component)), out ItemComponentCodec? codec) || Reduced.Contains(vector.ToString()))
                continue;

            modeled++;
            try
            {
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
        Assert.InRange(modeled, 100, vectors.Components.Count);
    }
}
