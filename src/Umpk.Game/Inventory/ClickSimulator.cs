using Umpk.Game.Inventory.Menus;

namespace Umpk.Game.Inventory;

/// <summary>The pure click-semantics function. Given a container state, a semantic <see cref="ClickAction"/>, and the <see cref="SlotLayout"/>, it returns the predicted next state, the changed-slot list a client sends, and the new cursor. It has no I/O or session coupling and is deterministic. The function mutates only its own scratch copy of the state.</summary>
public static class ClickSimulator
{
    // A layout has no release and no player, so it gets the current click modes and a creative player.
    private static readonly MenuFacts LayoutFacts = new()
    {
        Era = new MenuEra { MergesToSlotLimit = true, KeepsResultsWhole = true, OneSlotDragIsPickup = true, SwapsOffhand = true, ThrowRepeats = true, HasOffhand = true },
        Creative = true,
    };

    /// <summary>Applies a click to a container snapshot and returns the prediction.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ClickResult Apply(ContainerSnapshot state, ClickAction action, SlotLayout layout)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(layout);

        int clicked = action switch
        {
            ClickAction.Pickup pickup => pickup.Slot,
            ClickAction.QuickMove quickMove => quickMove.Slot,
            ClickAction.Swap swap => swap.Slot,
            ClickAction.Throw thrown => thrown.Slot,
            _ => -1,
        };
        return ClickEngine.Apply(state, action, new LayoutRules(layout, LayoutFacts), partial: layout.IsOutputSlot(clicked));
    }

    /// <summary>Applies a click by the rules of a vanilla menu.</summary>
    internal static ClickResult Apply(ContainerSnapshot state, ClickAction action, MenuRules rules) => ClickEngine.Apply(state, action, rules);
}
