using Umpk.Client.Actions;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;

namespace Umpk.Client.Internal;

/// <summary>The item that the local player uses: a drawn bow, a raised shield, food. It slows the movement keys and keeps a sprint from starting. Session-loop only.</summary>
/// <remarks>A use starts from the action of this client where the client can tell that it does, and otherwise from the flags that the server sends for the player. It ends with a release, with the server's finish event or flags, when the hand holds another item, and with the player.</remarks>
internal sealed class ItemUseState
{
    private const float DefaultSpeedFactor = 0.2F;

    private ItemStack? _stack;
    private int _heldSlot;
    private bool _eatsOnServer;

    /// <summary>The hand that holds the item in use, or null.</summary>
    public Hand? Hand { get; private set; }

    /// <summary>The factor for the movement keys, or null while no item is in use.</summary>
    public float? SpeedFactor { get; private set; }

    /// <summary>Whether the item in use lets a sprint start.</summary>
    public bool AllowsSprint { get; private set; }

    /// <summary>Starts a use, unless one is running or the hand is known to be empty.</summary>
    public void Start(ClientState state, int protocol, Hand hand)
    {
        ItemStack? stack = StackIn(state, hand);
        if (Hand is not null || stack is { IsEmpty: true })
            return;

        Hand = hand;
        _heldSlot = state.Self.HeldSlot;
        SetStack(stack, protocol);
    }

    public void Stop()
    {
        Hand = null;
        _stack = null;
        SpeedFactor = null;
        AllowsSprint = false;
    }

    /// <summary>Forgets the use of a player that is gone.</summary>
    public void Reset()
    {
        Stop();
        _eatsOnServer = false;
    }

    /// <summary>Applies the living-entity flags that the server sent for this player: bit 0 says that an item is in use, bit 1 that it is in the offhand.</summary>
    public void ObserveLivingFlags(ClientState state, int protocol, byte flags)
    {
        if ((flags & 1) == 0)
            Stop();
        else
            Start(state, protocol, (flags & 2) != 0 ? Actions.Hand.Off : Actions.Hand.Main);
    }

    /// <summary>Applies the shared entity flags of 1.8, where bit 4 says that an item is in use. The same byte carries the sneak and the sprint, so only a change of the bit counts.</summary>
    public void ObserveSharedFlags(ClientState state, int protocol, byte flags)
    {
        bool eats = (flags & 0x10) != 0;
        if (eats == _eatsOnServer)
            return;

        _eatsOnServer = eats;
        if (eats)
            Start(state, protocol, Actions.Hand.Main);
        else
            Stop();
    }

    /// <summary>Ends the use when the player died or the hand holds another item.</summary>
    public void Tick(ClientState state, int protocol)
    {
        if (Hand is not { } hand)
            return;

        ItemStack? current = StackIn(state, hand);
        bool sameItem = current is null
            ? hand == Actions.Hand.Off || state.Self.HeldSlot == _heldSlot
            : !current.IsEmpty && (_stack is null || current.IsSameItem(_stack));
        if (state.Self.Health <= 0F || !sameItem)
            Stop();
        else
            SetStack(current, protocol);
    }

    /// <summary>Whether a use of this hand's item certainly starts. Food, crossbows and the like depend on rules that only the server knows here, and its flags report them.</summary>
    public static bool CertainlyStarts(ClientState state, int protocol, Hand hand)
    {
        if (StackIn(state, hand) is not { IsEmpty: false } stack || state.Self.IsItemOnCooldown(stack, protocol) || stack.Item.Id.Namespace != "minecraft")
            return false;

        string item = stack.Item.Id.Path;
        return item switch
        {
            "shield" or "milk_bucket" or "spyglass" => true,
            "potion" => protocol >= 107 || (stack.Damage & 0x4000) == 0,
            "bow" => state.Self.InstantBuild || HasArrow(state),
            _ => protocol < 107 && item.EndsWith("_sword", StringComparison.Ordinal),
        };
    }

    private static bool HasArrow(ClientState state)
    {
        foreach (ItemStack stack in state.Inventory.PlayerSlots)
            if (!stack.IsEmpty && stack.Item.Id.Path is "arrow" or "spectral_arrow" or "tipped_arrow")
                return true;

        return false;
    }

    private static ItemStack? StackIn(ClientState state, Hand hand)
    {
        int slot = hand == Actions.Hand.Main ? 36 + state.Self.HeldSlot : 45;
        return state.Features.Inventory && state.Inventory.IsPlayerSlotAvailable(slot) && slot < state.Inventory.PlayerSlots.Count
            ? state.Inventory.PlayerSlots[slot]
            : null;
    }

    private void SetStack(ItemStack? stack, int protocol)
    {
        _stack = stack ?? _stack;
        UseEffectsComponent? effects = protocol >= 774 ? _stack?.Components.Get(DataComponents.UseEffects) : null;

        // A spear is the only item with use effects of its own, and the item table does not carry them.
        if (effects is null && protocol >= 774 && _stack is { IsEmpty: false } spear && spear.Item.Id.Path.EndsWith("_spear", StringComparison.Ordinal))
            effects = new UseEffectsComponent(CanSprint: true, InteractVibrations: false, SpeedMultiplier: 1F);

        SpeedFactor = effects?.SpeedMultiplier ?? DefaultSpeedFactor;
        AllowsSprint = effects?.CanSprint ?? false;
    }
}
