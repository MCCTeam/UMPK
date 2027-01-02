using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class ItemComponentCodecs
{
    /// <summary><c>minecraft:trim</c> on 770-776: a material holder then a pattern holder. An inline material names an asset suffix and its per-equipment overrides.</summary>
    public static ItemComponentCodec Trim { get; } = new TrimCodecImpl(paletteForm: false);

    /// <summary><c>minecraft:trim</c> from 777: an inline material names a palette instead of the asset suffixes.</summary>
    public static ItemComponentCodec TrimV26_3 { get; } = new TrimCodecImpl(paletteForm: true);

    private sealed class TrimCodecImpl(bool paletteForm) : ItemComponentCodec(DataComponents.Trim)
    {
        private const string MaterialPrefix = "trim_material_";

        private const string PatternPrefix = "trim_pattern_";

        private static readonly Identifier InlineMaterialId = new("umpk", "trim_material_direct");

        private static readonly Identifier InlinePatternId = new("umpk", "trim_pattern_direct");

        public override object Decode(ref PacketReader reader, PacketCodecContext context)
        {
            int material = ReadHolderMarker(ref reader);
            TrimMaterialDetails? inlineMaterial = material == 0 ? ReadTrimMaterial(ref reader, paletteForm) : null;
            int pattern = ReadHolderMarker(ref reader);
            TrimPatternDetails? inlinePattern = pattern == 0 ? ReadTrimPattern(ref reader) : null;
            return new TrimComponent(
                inlineMaterial is null ? new Identifier("umpk", $"{MaterialPrefix}{material - 1}") : InlineMaterialId,
                inlinePattern is null ? new Identifier("umpk", $"{PatternPrefix}{pattern - 1}") : InlinePatternId)
            {
                InlineMaterial = inlineMaterial,
                InlinePattern = inlinePattern,
            };
        }

        public override void Encode(ref PacketWriter writer, object value, PacketCodecContext context)
        {
            var trim = (TrimComponent)value;
            if (trim.InlineMaterial is { } material)
            {
                writer.WriteVarInt(0);
                WriteTrimMaterial(ref writer, material, paletteForm);
            }
            else
                writer.WriteVarInt(Reference(context, RegistryNames.TrimMaterial, trim.Material, MaterialPrefix) + 1);

            if (trim.InlinePattern is { } pattern)
            {
                writer.WriteVarInt(0);
                WriteTrimPattern(ref writer, pattern);
            }
            else
                writer.WriteVarInt(Reference(context, RegistryNames.TrimPattern, trim.Pattern, PatternPrefix) + 1);
        }

        public override int Hash(in HashOps ops, object value, PacketCodecContext context)
        {
            var trim = (TrimComponent)value;
            return new HashFields(ops)
                .Add("material", trim.InlineMaterial is { } material
                    ? HashTrimMaterial(ops, material, paletteForm)
                    : HashPlaceholder(ops, context, RegistryNames.TrimMaterial, trim.Material, MaterialPrefix))
                .Add("pattern", trim.InlinePattern is { } pattern
                    ? HashTrimPattern(ops, pattern)
                    : HashPlaceholder(ops, context, RegistryNames.TrimPattern, trim.Pattern, PatternPrefix))
                .Build();
        }

        /// <summary>The network id behind a reference: the decoder's placeholder, or a name that the session's registry knows.</summary>
        private static int Reference(PacketCodecContext context, Identifier registryId, Identifier id, string prefix)
        {
            if (TryParsePlaceholder(id, prefix, out int networkId))
                return networkId;

            return context.Registries.TryGetRegistry(registryId, out IRegistry registry) && registry.TryGetNetworkId(id, out networkId)
                ? networkId
                : throw new ProtocolViolationException($"'{id}' is not an entry of '{registryId}' in this session, so the armor trim has no wire form.");
        }
    }

    private static TrimMaterialDetails ReadTrimMaterial(ref PacketReader reader, bool paletteForm)
    {
        if (paletteForm)
        {
            var palette = Identifier.Parse(reader.ReadString());
            return new TrimMaterialDetails(null, [], palette, ItemTextCodec.Read(ref reader, ComponentWireEra.Modern));
        }

        string assetName = reader.ReadString();
        TrimAssetOverride[] overrides = reader.ReadList(static (ref PacketReader r) => new TrimAssetOverride(Identifier.Parse(r.ReadString()), r.ReadString()));
        return new TrimMaterialDetails(assetName, overrides, null, ItemTextCodec.Read(ref reader, ComponentWireEra.Modern));
    }

    private static void WriteTrimMaterial(ref PacketWriter writer, TrimMaterialDetails material, bool paletteForm)
    {
        if (paletteForm)
            writer.WriteString(material.PaletteId?.ToString() ?? throw new ProtocolViolationException("An inline trim material needs a palette id on this protocol."));
        else
        {
            writer.WriteString(material.AssetName ?? throw new ProtocolViolationException("An inline trim material needs an asset name on this protocol."));
            writer.WriteList(material.Overrides, static (ref PacketWriter w, TrimAssetOverride entry) =>
            {
                w.WriteString(entry.EquipmentAsset.ToString());
                w.WriteString(entry.AssetName);
            });
        }

        ItemTextCodec.Write(ref writer, material.Description, ComponentWireEra.Modern);
    }

    private static int HashTrimMaterial(in HashOps ops, TrimMaterialDetails material, bool paletteForm)
    {
        var fields = new HashFields(ops);
        if (paletteForm)
            fields.Id("palette_id", material.PaletteId);
        else
        {
            fields.String("asset_name", material.AssetName);
            if (material.Overrides.Count > 0)
            {
                var overrides = new HashFields(ops);
                foreach (TrimAssetOverride entry in material.Overrides)
                    overrides.String(entry.EquipmentAsset.ToString(), entry.AssetName);

                fields.Add("override_armor_assets", overrides.Build());
            }
        }

        return fields.Add("description", ItemTextCodec.Hash(ops, material.Description, ComponentWireEra.Modern)).Build();
    }

    private static TrimPatternDetails ReadTrimPattern(ref PacketReader reader) =>
        new(Identifier.Parse(reader.ReadString()), ItemTextCodec.Read(ref reader, ComponentWireEra.Modern), reader.ReadBool());

    private static void WriteTrimPattern(ref PacketWriter writer, TrimPatternDetails pattern)
    {
        writer.WriteString(pattern.AssetId.ToString());
        ItemTextCodec.Write(ref writer, pattern.Description, ComponentWireEra.Modern);
        writer.WriteBool(pattern.Decal);
    }

    private static int HashTrimPattern(in HashOps ops, TrimPatternDetails pattern) => new HashFields(ops)
        .Id("asset_id", pattern.AssetId)
        .Add("description", ItemTextCodec.Hash(ops, pattern.Description, ComponentWireEra.Modern))
        .Bool("decal", pattern.Decal)
        .Build();
}
