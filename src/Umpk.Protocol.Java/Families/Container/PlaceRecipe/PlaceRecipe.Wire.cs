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
    /// <summary>place-recipe (1.21.2+): VarInt container id, VarInt recipe display id, bool use-max-items.</summary>
    public static PacketCodec<ServerboundPlaceRecipePacket> PlaceRecipeModern { get; } =
        PacketCodec<ServerboundPlaceRecipePacket>.Of(
            static (ref PacketWriter w, ServerboundPlaceRecipePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.ContainerId);
                w.WriteVarInt(p.RecipeId);
                w.WriteBool(p.UseMaxItems);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundPlaceRecipePacket(r.ReadVarInt(), r.ReadVarInt(), r.ReadBool()));

    /// <summary>place-recipe (1.12.1-1.12.2): byte container id, VarInt crafting-manager recipe id, bool use-max-items.</summary>
    public static PacketCodec<ServerboundPlaceRecipePacket> PlaceRecipeV1_12_1 { get; } =
        PacketCodec<ServerboundPlaceRecipePacket>.Of(
            static (ref PacketWriter w, ServerboundPlaceRecipePacket p, PacketCodecContext _) =>
            {
                w.WriteByte((byte)p.ContainerId);
                w.WriteVarInt(p.RecipeId);
                w.WriteBool(p.UseMaxItems);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundPlaceRecipePacket(r.ReadByte(), r.ReadVarInt(), r.ReadBool()));

    /// <summary>place-recipe (1.14-1.20.1): byte container id, a resource-location recipe identifier, bool use-max-items. The container id and recipe became a VarInt container id and a network recipe-display id only in 1.21.2.</summary>
    public static PacketCodec<ServerboundPlaceRecipeByNamePacket> PlaceRecipeByNameV1_13 { get; } =
        PacketCodec<ServerboundPlaceRecipeByNamePacket>.Of(
            static (ref PacketWriter w, ServerboundPlaceRecipeByNamePacket p, PacketCodecContext _) =>
            {
                w.WriteByte((byte)p.ContainerId);
                w.WriteString(p.Recipe.ToString());
                w.WriteBool(p.UseMaxItems);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int containerId = r.ReadByte();
                Identifier recipe = Identifier.Parse(r.ReadString());
                return new ServerboundPlaceRecipeByNamePacket(containerId, recipe, r.ReadBool());
            });

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlaceRecipe(PacketBindings bindings)
    {
        // 1.12.1 and 1.12.2 carry a byte window id and the numeric crafting-manager recipe id. 1.13-1.21.1 carries the recipe as a resource-location identifier. 1.21.2+ switched to a VarInt window id and a network recipe-display id.
        bindings.Packet(ItemPackets.Serverbound.PlaceRecipe)
            .From(JavaProtocols.V1_12_1, RecipeCodecs.PlaceRecipeV1_12_1)
            .FromAs(JavaProtocols.V1_13, ItemPackets.Serverbound.PlaceRecipeByName, RecipeCodecs.PlaceRecipeByNameV1_13)
            .From(JavaProtocols.V1_21_2, RecipeCodecs.PlaceRecipeModern);
    }
}
