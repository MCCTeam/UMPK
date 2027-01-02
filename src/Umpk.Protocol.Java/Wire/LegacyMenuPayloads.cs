using System.Buffers;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Protocol.Java.Packets;
using static Umpk.Protocol.Java.Codecs.ItemPacketCodecShared;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>The menu traffic that had no packet of its own before 1.13 or 1.14 and travels as the body of a play <c>custom_payload</c>: the book editor, the trade selection and the merchant's offers. Each method writes or reads the whole body, channel name included.</summary>
internal static class LegacyMenuPayloads
{
    private const string EditBookChannel = "MC|BEdit";
    private const string SignBookChannel = "MC|BSign";
    private const string SelectTradeChannel = "MC|TrSel";

    /// <summary>The offers of 1.8-1.12.2.</summary>
    internal static OffersForm OffersV1_8 { get; } = new("MC|TrList", StackWire.Legacy);

    /// <summary>The offers of 1.13 and 1.13.1.</summary>
    internal static OffersForm OffersV1_13 { get; } = new("minecraft:trader_list", StackWire.ShortId);

    /// <summary>The offers of 1.13.2, the last version before the <c>merchant_offers</c> packet.</summary>
    internal static OffersForm OffersV1_13_2 { get; } = new("minecraft:trader_list", StackWire.PresentId);

    /// <summary>1.8-1.12.2: the channel, then the book as an item stack.</summary>
    internal static ReadOnlyMemory<byte> WriteBook(ItemStack book, bool signing, PacketCodecContext context)
    {
        var body = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(body);
        writer.WriteString(signing ? SignBookChannel : EditBookChannel);
        StackWire.Legacy.Write(ref writer, book, context);
        return body.WrittenMemory;
    }

    /// <summary>1.8-1.12.2: the channel, then the index of the trade as an int.</summary>
    internal static ReadOnlyMemory<byte> WriteSelectTrade(int tradeIndex)
    {
        var body = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(body);
        writer.WriteString(SelectTradeChannel);
        writer.WriteInt(tradeIndex);
        return body.WrittenMemory;
    }

    /// <summary>Reads the offers of a merchant window from a clientbound payload of 1.8-1.13.2. Returns null for any other channel.</summary>
    /// <exception cref="ProtocolViolationException">The payload is on the offers channel and malformed.</exception>
    internal static ClientboundMerchantOffersPacket? ReadOffers(ReadOnlySpan<byte> payload, OffersForm form, PacketCodecContext context)
    {
        var reader = new PacketReader(payload);
        if (reader.ReadString() != form.Channel)
            return null;

        int windowId = reader.ReadInt();
        var offers = new MerchantOffer[reader.ReadByte()];
        for (int i = 0; i < offers.Length; i++)
        {
            ItemStack firstCost = form.Stacks.Read(ref reader, context);
            ItemStack result = form.Stacks.Read(ref reader, context);
            ItemStack? secondCost = reader.ReadBool() ? form.Stacks.Read(ref reader, context) : null;
            bool disabled = reader.ReadBool();
            int uses = reader.ReadInt();
            int maxUses = reader.ReadInt();

            // Vanilla counts a disabled offer as used up.
            offers[i] = new MerchantOffer(firstCost, firstCost, secondCost, result, disabled ? maxUses : uses, maxUses, Xp: 0, PriceMultiplier: 0, SpecialPrice: 0, Demand: 0);
        }

        return new ClientboundMerchantOffersPacket(windowId, new MerchantOffers(offers));
    }

    /// <summary>The plugin channel that carries the offers, and the form of its item stacks.</summary>
    internal sealed record OffersForm(string Channel, StackWire Stacks);
}
