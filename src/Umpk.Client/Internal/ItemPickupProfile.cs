namespace Umpk.Client.Internal;

/// <summary>What the vanilla client does to the entity a <c>take_item_entity</c> packet names. An entity outside both rules is removed.</summary>
/// <param name="ShrinksItemStack">A dropped item loses the picked-up amount and is removed only when its stack is empty.</param>
/// <param name="KeepsExperienceOrb">An experience orb stays until the server removes it.</param>
internal readonly record struct ItemPickupProfile(bool ShrinksItemStack, bool KeepsExperienceOrb)
{
    // 1.15.2-client-decompiled net/minecraft/client/multiplayer/ClientPacketListener.java:956 removes every entity; 1.16-client-decompiled net/minecraft/client/multiplayer/ClientPacketListener.java:998 shrinks an item; 1.17-client-decompiled net/minecraft/client/multiplayer/ClientPacketListener.java:810 excludes the orb.
    public static ItemPickupProfile ForProtocol(int protocol) => new(protocol >= 735, protocol >= 755);
}
