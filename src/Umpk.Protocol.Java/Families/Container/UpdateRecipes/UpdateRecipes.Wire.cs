using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.ItemPacketCodecShared;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class RecipeCodecs
{
    /// <summary>update-recipes: the whole payload preserved raw (nested recipe-property trees).</summary>
    public static PacketCodec<ClientboundUpdateRecipesPacket> UpdateRecipesModern { get; } =
        PacketCodec<ClientboundUpdateRecipesPacket>.Of(
            static (ref PacketWriter w, ClientboundUpdateRecipesPacket p, PacketCodecContext _) => w.WriteBytes(p.Payload),
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundUpdateRecipesPacket(r.ReadRemaining().ToArray()));

    /// <summary>update-recipes (26.3+): a counted map of property id to item ids, then a counted list of stonecutter recipes, each an item holder set and a slot display.</summary>
    /// <param name="era">The era's slot-display rules and item-stack pair.</param>
    /// <returns>The codec.</returns>
    internal static PacketCodec<ClientboundUpdateRecipesPacket> UpdateRecipes(RecipeBookWire era) =>
        PacketCodec<ClientboundUpdateRecipesPacket>.Of(
            (ref PacketWriter w, ClientboundUpdateRecipesPacket p, PacketCodecContext context) =>
            {
                if (p.ItemSets is not { } itemSets || p.StonecutterRecipes is not { } recipes)
                {
                    w.WriteBytes(p.Payload);
                    return;
                }

                w.WriteList(itemSets, static (ref PacketWriter sw, RecipePropertySet set) =>
                {
                    sw.WriteString(set.Property.ToString());
                    sw.WriteList(set.ItemIds, static (ref PacketWriter iw, int id) => iw.WriteVarInt(id));
                });
                w.WriteVarInt(recipes.Count);
                foreach (StonecutterRecipe recipe in recipes)
                {
                    RecipeDisplayCodecs.WriteHolderSet(ref w, recipe.Input);
                    RecipeDisplayCodecs.WriteSlot(ref w, recipe.Option, context, era.Slots, era.Stacks.Write);
                }
            },
            (ref PacketReader r, PacketCodecContext context) =>
            {
                PacketReader start = r;
                RecipePropertySet[] itemSets = r.ReadList(static (ref PacketReader sr) =>
                    new RecipePropertySet(
                        Identifier.Parse(sr.ReadString()),
                        sr.ReadList(static (ref PacketReader ir) => ir.ReadVarInt())));
                int count = r.ReadVarInt();
                if (count < 0 || count > r.Remaining)
                    throw new ProtocolViolationException($"Stonecutter recipe count {count} is implausible for {r.Remaining} remaining bytes.");

                var recipes = new StonecutterRecipe[count];
                for (int i = 0; i < count; i++)
                    recipes[i] = new StonecutterRecipe(
                        RecipeDisplayCodecs.ReadHolderSet(ref r),
                        RecipeDisplayCodecs.ReadSlot(ref r, context, era.Slots, era.Stacks.Read));

                byte[] raw = start.ReadBytes(r.Position - start.Position).ToArray();
                return new ClientboundUpdateRecipesPacket(raw) { ItemSets = itemSets, StonecutterRecipes = recipes };
            },
            WireShape.OfEra("update_recipes", era));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareUpdateRecipes(PacketBindings bindings)
    {
        // update_recipes carries a VarInt count and then one nested, per-recipe-serializer property tree per entry, whose shape is a function of the recipe type rather than of the protocol. The codec preserves the whole payload verbatim, so it is byte-exact on every band the identifier exists on and the 393-404 and 764-767 markers were gaps, not eras. From 26.3 the payload is the two lists that vanilla 1.21.2 introduced, and it decodes structurally.
        bindings.Packet(ItemPackets.Clientbound.UpdateRecipes)
            .From(JavaEras.Flattening, RecipeCodecs.UpdateRecipesModern)
            .From(JavaProtocols.V26_3, RecipeCodecs.UpdateRecipes(RecipeBookWire.V26_3(Table777)))
            .From(JavaProtocols.V26_4, RecipeCodecs.UpdateRecipes(RecipeBookWire.V26_3(Table778)));
    }
}
