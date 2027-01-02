using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Actions;

public sealed partial class InventoryActions
{
    /// <summary>The slot number that names the off hand in a book edit.</summary>
    private const int OffHandBookSlot = 40;

    /// <summary>The first hotbar slot and the off hand in the player window.</summary>
    private const int HotbarWindowStart = 36;
    private const int OffHandWindowSlot = 45;

    private static readonly Identifier WritableBook = Identifier.Minecraft("writable_book");
    private static readonly Identifier WrittenBook = Identifier.Minecraft("written_book");

    /// <summary>Sends the book of <paramref name="slot"/> with its new pages as an item stack, which is the form up to 1.16.5.</summary>
    private async ValueTask EditBookStackOnLoopAsync(int slot, IReadOnlyList<string> pages, string? title, CancellationToken ct)
    {
        int protocol = _services.Version.Version.Protocol;
        int? handOrSlot = BookHandOrSlot(slot, protocol);
        ItemStack held = Inventory.PlayerSlots[slot == OffHandBookSlot ? OffHandWindowSlot : HotbarWindowStart + slot];
        if (held.IsEmpty || held.Item.Id != WritableBook)
            throw new InvalidOperationException($"Slot {slot} does not hold a writable book.");

        ItemStack book = WithPages(held, pages, title, protocol);
        if (_services.Capabilities.CanEditBookStack)
        {
            await _sink.SendAsync(new ServerboundLegacyEditBookPacket(book, title is not null, handOrSlot), ct).ConfigureAwait(false);
            return;
        }

        var context = new PacketCodecContext(Registries, IConnectionCodecState.Empty);
        await SendPayloadAsync(LegacyMenuPayloads.WriteBook(book, title is not null, context), ct).ConfigureAwait(false);
    }

    /// <summary>The value behind the signing flag: the slot from 1.16.4, the hand from 1.13.1, nothing before. A version that names no slot edits the book in the hand, so a book in another slot cannot be sent there.</summary>
    private int? BookHandOrSlot(int slot, int protocol)
    {
        if (slot is (< 0 or > 8) and not OffHandBookSlot)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "The book's slot must be 0-8, or 40 for the off hand.");

        if (protocol >= JavaProtocols.V1_16_4)
            return slot;

        bool namesHand = protocol >= JavaProtocols.V1_13_1;
        if (slot == _services.State.Self.HeldSlot)
            return namesHand ? 0 : null;

        return namesHand && slot == OffHandBookSlot
            ? 1
            : throw new InvalidOperationException($"This version edits the book in the hand, and slot {slot} is not in the hand.");
    }

    /// <summary>The stack the vanilla book screen sends: the held book with its pages, and the author and title when it is signed. 1.8 signs by sending a written book whose pages are JSON text components; later servers convert the plain pages themselves.</summary>
    private ItemStack WithPages(ItemStack held, IReadOnlyList<string> pages, string? title, int protocol)
    {
        int count = pages.Count;
        while (count > 1 && pages[count - 1].Length == 0)
            count--;

        bool signsAsWrittenBook = title is not null && protocol < JavaProtocols.V1_9;
        var list = new NbtList();
        for (int i = 0; i < count; i++)
            list.Add(new NbtString(signsAsWrittenBook ? LegacyTextJson.FromPlain(pages[i]) : pages[i]));

        NbtCompound tag = held.Components.TryGet(DataComponents.LegacyNbt, out LegacyNbtComponent? legacy)
            ? (NbtCompound)legacy.Nbt.Copy()
            : new NbtCompound();
        tag.Put("pages", list);
        if (title is not null)
        {
            tag.PutString("author", _services.State.Self.Username);
            tag.PutString("title", title.Trim());
        }

        DataComponentMap components = held.Components.With(DataComponents.LegacyNbt, new LegacyNbtComponent(tag));
        return signsAsWrittenBook && Registries.Items.TryGet(WrittenBook, out RegistryEntry<ItemDefinition> written)
            ? new ItemStack(written, held.Count, components)
            : held.WithComponents(components);
    }

    private RegistryAccess Registries => _services.State.Registries ?? JavaGameData.Registries(_services.Version.Version.Protocol);

    /// <summary>Writes a raw serverbound play <c>custom_payload</c> frame. The channels of 1.8-1.12.2 are not valid identifiers, so the plugin-channel surface cannot name them.</summary>
    private ValueTask SendPayloadAsync(ReadOnlyMemory<byte> body, CancellationToken ct) =>
        _sink.SendFrameAsync(_services.Wire.ServerboundPlay(CustomPayloadId), body, ct);
}
