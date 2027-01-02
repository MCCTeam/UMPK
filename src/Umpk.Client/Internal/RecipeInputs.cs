using System.Collections.Frozen;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>The items that the crafting stations accept, from the recipe synchronization.</summary>
internal sealed class RecipeInputs
{
    private readonly FrozenDictionary<Identifier, FrozenSet<int>> _sets;

    private RecipeInputs(IEnumerable<RecipePropertySet> sets, IReadOnlyList<StonecutterRecipe>? cuts)
    {
        _sets = sets.ToFrozenDictionary(static set => set.Property, static set => set.ItemIds.ToFrozenSet());
        Cuts = cuts;
    }

    /// <summary>The stonecutter recipes, or null when the release sends them in a form that is not decoded.</summary>
    public IReadOnlyList<StonecutterRecipe>? Cuts { get; }

    /// <summary>Reads the sets. Null before 1.21.2, where the server sends whole recipes instead.</summary>
    public static RecipeInputs? From(ClientboundUpdateRecipesPacket packet, int protocol)
    {
        if (packet.ItemSets is { } decoded)
            return new RecipeInputs(decoded, packet.StonecutterRecipes);
        if (protocol < JavaProtocols.V1_21_2)
            return null;

        // The sets lead the payload, and the undecoded stonecutter recipes follow them. The codec accepts any payload in this form, so sets that do not parse are unknown.
        try
        {
            var reader = new PacketReader(packet.Payload);
            return new RecipeInputs(reader.ReadList(ReadSet), cuts: null);
        }
        catch (ProtocolViolationException)
        {
            return null;
        }
    }

    /// <summary>Whether the set holds the item. A set that the server left out is empty.</summary>
    public bool Contains(Identifier set, int item) => _sets.TryGetValue(set, out FrozenSet<int>? items) && items.Contains(item);

    private static RecipePropertySet ReadSet(ref PacketReader reader) => new(
        Identifier.TryParse(reader.ReadString(), out Identifier property) ? property : throw new ProtocolViolationException("A recipe property set has no valid identifier."),
        reader.ReadList(static (ref PacketReader item) => item.ReadVarInt()));
}
