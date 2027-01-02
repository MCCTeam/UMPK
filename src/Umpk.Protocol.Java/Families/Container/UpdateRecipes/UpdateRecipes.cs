using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Protocol.Java.Codecs;
using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

public static partial class ItemPackets
{
    public static partial class Clientbound
    {
        /// <summary>Update the recipe definitions (<c>minecraft:update_recipes</c>).</summary>
        public static readonly PacketType<ClientboundUpdateRecipesPacket> UpdateRecipes =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("update_recipes"));
    }
}

/// <summary>Update the recipe definitions; the recipe payload is retained opaquely, and from 26.3 also decoded in <see cref="ItemSets"/> and <see cref="StonecutterRecipes"/>.</summary>
/// <param name="Payload">The raw update-recipes payload.</param>
public sealed record ClientboundUpdateRecipesPacket(byte[] Payload) : IPacket
{
    /// <summary>The item sets by property (26.3+), for example the items a smithing table or a furnace accepts, or null on earlier versions. A 26.3+ frame encodes from the decoded lists when both are set, and from <see cref="Payload"/> otherwise.</summary>
    public IReadOnlyList<RecipePropertySet>? ItemSets { get; init; }

    /// <summary>The stonecutter recipes (26.3+), or null on earlier versions.</summary>
    public IReadOnlyList<StonecutterRecipe>? StonecutterRecipes { get; init; }

    /// <inheritdoc/>
    public PacketType Type => ItemPackets.Clientbound.UpdateRecipes;
}

/// <summary>The items that satisfy one recipe property.</summary>
/// <param name="Property">The property id, for example <c>minecraft:furnace_input</c>.</param>
/// <param name="ItemIds">The item network ids, in wire order.</param>
public sealed record RecipePropertySet(Identifier Property, IReadOnlyList<int> ItemIds);

/// <summary>One stonecutter recipe.</summary>
/// <param name="Input">The items the recipe accepts.</param>
/// <param name="Option">What the stonecutter shows for the result.</param>
public sealed record StonecutterRecipe(RecipeIngredient Input, SlotDisplay Option);
