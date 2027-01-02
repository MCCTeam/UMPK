using Umpk.Client.Internal;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client;

/// <summary>
/// Which version-optional client actions the negotiated protocol version can actually perform.
/// <para>Every property here is the OUTBOUND-TABLE answer for the exact packet record the matching action constructs, which is the same predicate the encoder applies. Three things make an identifier lookup (<c>the version's serverbound play table holds minecraft:X</c>) the wrong question, and all three are live in this codebase:</para>
/// <list type="number">
/// <item>A registered-but-unimplemented MARKER occupies a real wire id, so the identifier is present and
/// the encode throws.</item>
/// <item>An era can bind a DIFFERENT record under the same identifier: <c>edit_book</c> is an item stack on 393-754 and a page list from 755, so the identifier cannot say which record to send.</item>
/// <item>An action can span two records that are chosen by era rather than by caller
/// (<c>place_recipe</c>), where the identifier cannot say which form is live.</item>
/// </list>
/// <para>A true answer means the matching action will not raise <see cref="ActionNotSupportedException"/>. Resolved once per session from the negotiated version; the only phase-sensitive member is <see cref="CanSubmitDialog"/>, which is documented on itself.</para>
/// </summary>
public sealed class ClientActionCapabilities
{
    private static readonly Identifier CustomPayloadId = Identifier.Minecraft("custom_payload");

    /// <summary>The LAST protocol whose server still handles the <c>MC|</c> channels (anvil rename, book editor, trade selection): 340 (1.12.2). 1.13 gave each of them a packet.</summary>
    private const int LastLegacyChannelProtocol = 340;
    private const int FirstEntityOffHandProtocol = 107;
    private const int FirstEntityInteractionLocationProtocol = 775;

    private readonly WireIndex _wire;
    private readonly Func<ProtocolPhase> _currentPhase;

    internal ClientActionCapabilities(WireIndex wire, int protocol, Func<ProtocolPhase> currentPhase)
    {
        _wire = wire;
        _currentPhase = currentPhase;
        Protocol = protocol;
        EntityInteractionHasOffHand = protocol >= FirstEntityOffHandProtocol;
        EntityInteractionRequiresLocation = protocol >= FirstEntityInteractionLocationProtocol;

        CanClickContainerButton = wire.CanSendPlay(ItemPackets.Serverbound.ContainerButtonClick);
        CanEditBookDirect = wire.CanSendPlay(UiPackets.Serverbound.EditBook);
        CanEditBookStack = wire.CanSendPlay(UiPackets.Serverbound.LegacyEditBook);
        CanPlaceRecipe = wire.CanSendPlay(ItemPackets.Serverbound.PlaceRecipe);
        CanPlaceRecipeByName = wire.CanSendPlay(ItemPackets.Serverbound.PlaceRecipeByName);
        CanUpdateSign = wire.CanSendPlay(UiPackets.Serverbound.SignUpdate);
        CanSpectatorTeleport = wire.CanSendPlay(EntityPackets.Serverbound.TeleportToEntity);
        CanUpdateCommandBlock = wire.CanSendPlay(WorldPackets.Serverbound.SetCommandBlock);
        CanSwapHands = wire.CanSendPlay(ItemPackets.Serverbound.UseItem);
        CanSetGameRules = wire.CanSendPlay(WorldPackets.Serverbound.SetGameRule);

        // Place/use route across the 1.9 boundary: the modern packet where it exists, the 1.8 block_place otherwise. The capability is the OR, because the action itself picks.
        bool legacyBlockPlace = wire.CanSendPlay(ItemPackets.Serverbound.LegacyBlockPlace);
        CanPlaceBlock = wire.CanSendPlay(ItemPackets.Serverbound.UseItemOn) || legacyBlockPlace;
        CanUseItem = wire.CanSendPlay(ItemPackets.Serverbound.UseItem) || legacyBlockPlace;

        // The plugin-channel send writes a RAW frame (wire id + hand-built body) rather than encoding a
        // record, so the identifier lookup is the right question here and the outbound table is not:
        // play custom_payload is a marker on every version by design.
        CanSendPluginMessage = wire.ServerboundPlay(CustomPayloadId) >= 0;

        // The anvil rename routes across the 1.13 boundary exactly the way place/use route across 1.9: the dedicated rename_item packet where it exists, the MC|ItemName plugin channel before that. 1.13 deleted processVanilla250Packet along with every MC| channel, so the legacy route is bounded ABOVE at 1.12.2 rather than being "whenever rename_item is missing": claiming it on a version whose server has no handler would be the false-success shape this class exists to stop.
        CanRenameItemDirect = wire.CanSendPlay(ItemPackets.Serverbound.RenameItem);
        CanRenameItemLegacy = !CanRenameItemDirect
            && protocol <= LastLegacyChannelProtocol
            && CanSendPluginMessage;
        CanRenameItem = CanRenameItemDirect || CanRenameItemLegacy;

        // The book editor used the MC|BEdit and MC|BSign channels until the same boundary.
        CanEditBook = CanEditBookDirect || CanEditBookStack || (protocol <= LastLegacyChannelProtocol && CanSendPluginMessage);
        CanSelectTradeDirect = wire.CanSendPlay(ItemPackets.Serverbound.SelectTrade);
    }

    /// <summary>The negotiated wire protocol number these answers were resolved for.</summary>
    public int Protocol { get; }

    /// <summary>The entity-interaction hand field begins at 1.9; 1.8 always uses the main hand.</summary>
    internal bool EntityInteractionHasOffHand { get; }

    /// <summary>The native 26.1+ interaction form requires the picked hit relative to the observed actor position.</summary>
    internal bool EntityInteractionRequiresLocation { get; }

    /// <summary>Whether <see cref="Actions.InventoryActions.ClickContainerButtonAsync"/> can send.</summary>
    public bool CanClickContainerButton { get; }

    /// <summary>Whether <see cref="Actions.InventoryActions.RenameItemAsync"/> can send the anvil rename at all, by EITHER route: the dedicated <c>rename_item</c> packet from 1.13, or the <c>MC|ItemName</c> plugin channel on 1.8 through 1.12.2. True on every supported version. A consumer can branch on this answer without knowing which route carries the rename.</summary>
    public bool CanRenameItem { get; }

    /// <summary>Whether the rename goes out as the dedicated 1.13+ <c>rename_item</c> packet. Internal because which of the two wire routes carries it is the ACTION's business, not a branch a consumer should have to make: both routes produce the same server-side effect.</summary>
    internal bool CanRenameItemDirect { get; }

    /// <summary>Whether the rename goes out on the pre-1.13 <c>MC|ItemName</c> plugin channel. Mutually exclusive with <see cref="CanRenameItemDirect"/>.</summary>
    internal bool CanRenameItemLegacy { get; }

    /// <summary>Whether <see cref="Actions.InventoryActions.EditBookAsync"/> can send by any route: the page list from 1.17, the book as an item stack on 1.13-1.16.5, or the <c>MC|BEdit</c> and <c>MC|BSign</c> plugin channels on 1.8-1.12.2. True on every supported version.</summary>
    public bool CanEditBook { get; }

    /// <summary>Whether the book edit goes out as the 1.17+ page list.</summary>
    internal bool CanEditBookDirect { get; }

    /// <summary>Whether the book edit goes out as the 1.13-1.16.5 item stack.</summary>
    internal bool CanEditBookStack { get; }

    /// <summary>Whether the trade selection goes out as the 1.13+ <c>select_trade</c> packet rather than on the <c>MC|TrSel</c> plugin channel.</summary>
    internal bool CanSelectTradeDirect { get; }

    /// <summary>Whether <see cref="Actions.InventoryActions.PlaceRecipeAsync"/> (the numeric form of 1.12.1, 1.12.2 and 1.21.2+) can send.</summary>
    public bool CanPlaceRecipe { get; }

    /// <summary>Whether <see cref="Actions.InventoryActions.PlaceRecipeByNameAsync"/> (the 1.13-1.21.1 identifier form) can send.</summary>
    public bool CanPlaceRecipeByName { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.UpdateSignAsync"/> can send. True on every supported version.</summary>
    public bool CanUpdateSign { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.SwapHandsAsync"/> can send. False on 47, which has no offhand.</summary>
    public bool CanSwapHands { get; }

    /// <summary>Whether <see cref="Actions.SessionActions.SetGameRulesAsync"/> and <see cref="Actions.SessionActions.RequestGameRulesAsync"/> can send (26.1+).</summary>
    public bool CanSetGameRules { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.SpectatorTeleportAsync"/> can send.</summary>
    public bool CanSpectatorTeleport { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.UpdateCommandBlockAsync"/> can send (1.13+).</summary>
    public bool CanUpdateCommandBlock { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.PlaceBlockAsync"/> can send on either side of the 1.9 boundary.</summary>
    public bool CanPlaceBlock { get; }

    /// <summary>Whether <see cref="Actions.InteractionActions.UseItemAsync"/> can send on either side of the 1.9 boundary.</summary>
    public bool CanUseItem { get; }

    /// <summary>Whether a plugin can put a custom-payload frame on the wire.</summary>
    public bool CanSendPluginMessage { get; }

    /// <summary>Whether <see cref="Actions.DialogActions"/> can answer a dialog right now. Unlike the others this is evaluated per read: <c>custom_click_action</c> is a COMMON packet registered separately in the configuration and play phases under distinct identities, and the answer has to be the live phase's.</summary>
    public bool CanSubmitDialog =>
        _currentPhase() == ProtocolPhase.Configuration
            ? _wire.CanSendConfiguration(LoginFamilyPackets.Config.CustomClickAction)
            : _wire.CanSendPlay(UiPackets.Serverbound.CustomClickAction);
}
