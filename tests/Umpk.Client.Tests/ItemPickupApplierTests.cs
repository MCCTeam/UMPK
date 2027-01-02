using Umpk.Client.Events;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>What <c>take_item_entity</c> does to the entity that was picked up. Vanilla <c>handleTakeItemEntity</c> removes every entity through 1.15.2, shrinks the stack of a dropped item from 1.16, and leaves an experience orb alone from 1.17.</summary>
public sealed class ItemPickupApplierTests
{
    private const int PickedId = 42;

    [Theory]
    [InlineData(47, false)]
    [InlineData(340, false)]
    [InlineData(578, false)]
    [InlineData(735, true)]
    [InlineData(754, true)]
    [InlineData(755, true)]
    [InlineData(777, true)]
    [InlineData(778, true)]
    [InlineData(779, true)]
    public async Task PartialPickupShrinksTheStackFrom1Point16(int protocol, bool stays)
    {
        ApplierHarness harness = Harness(protocol);
        Entity entity = Track(harness, protocol, "item", count: 10);
        int metadataChanges = 0;
        using IDisposable subscription = harness.Events.Subscribe<EntityMetadataChanged>(_ => metadataChanges++);

        await harness.ApplyAsync(Pickup(protocol, 4));

        Assert.Equal(stays, harness.State.Entities.TryGet(PickedId, out _));
        Assert.Equal(stays ? 1 : 0, metadataChanges);
        if (stays)
        {
            Assert.Equal(6, Assert.IsType<ItemStack>(entity.CarriedItem).Count);
            Assert.True(entity.Metadata.TryGet(EntityMetadataKeys.CarriedItem, out IMetadataSlot? stored));
            Assert.Same(entity.CarriedItem, stored);
        }
    }

    [Theory]
    [InlineData(735)]
    [InlineData(778)]
    public async Task PickupOfTheWholeStackRemovesTheItem(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        Track(harness, protocol, "item", count: 10);
        ItemPickedUp? seen = null;
        using IDisposable subscription = harness.Events.Subscribe<ItemPickedUp>(pickup => seen = pickup);

        await harness.ApplyAsync(Pickup(protocol, 6));
        await harness.ApplyAsync(Pickup(protocol, 4));

        Assert.False(harness.State.Entities.TryGet(PickedId, out _));
        Assert.Equal(new ItemPickedUp(PickedId, 7, 4), seen);
    }

    /// <summary>A dropped item without a known stack holds the empty stack in vanilla, which removes it.</summary>
    [Fact]
    public async Task PickupOfAnItemWithoutAStackRemovesIt()
    {
        ApplierHarness harness = Harness(778);
        Track(harness, 778, "item", count: 0);

        await harness.ApplyAsync(Pickup(778, 1));

        Assert.False(harness.State.Entities.TryGet(PickedId, out _));
    }

    [Theory]
    [InlineData(47, "xp_orb", false)]
    [InlineData(754, "experience_orb", false)]
    [InlineData(755, "experience_orb", true)]
    [InlineData(778, "experience_orb", true)]
    [InlineData(754, "arrow", false)]
    [InlineData(778, "arrow", false)]
    public async Task PickupKeepsOnlyAnExperienceOrbFrom1Point17(int protocol, string type, bool stays)
    {
        ApplierHarness harness = Harness(protocol);
        Track(harness, protocol, type, count: 0);

        await harness.ApplyAsync(Pickup(protocol, 1));

        Assert.Equal(stays, harness.State.Entities.TryGet(PickedId, out _));
    }

    private static object Pickup(int protocol, int amount)
        => BoundDescriptorCodec.RoundTrip(protocol, "take_item_entity", new ClientboundTakeItemEntityPacket(PickedId, 7, protocol >= 315 ? amount : null));

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return new ApplierHarness(version!, new ClientFeatures { Entities = true });
    }

    private static Entity Track(ApplierHarness harness, int protocol, string type, int count)
    {
        RegistryEntry<EntityTypeDefinition> entry = Registry.Direct(1, Identifier.Minecraft(type), new EntityTypeDefinition(0.25f, 0.25f));
        IMetadataKeySource keys = JavaGameData.EntityMetadataKeys(protocol);
        var entity = new Entity(PickedId, Guid.NewGuid(), entry, keys);
        if (count != 0)
        {
            var stack = new ItemStack(Registry.Direct(7, Identifier.Minecraft("sugar_cane"), new ItemDefinition(64)), count);
            entity.CarriedItem = stack;
            if (keys.TryResolveIndex(entry, EntityMetadataKeys.CarriedItem, out int index))
                entity.Metadata.Set(index, MetadataValue.Slot(stack));
        }

        harness.State.Entities.Add(entity);
        return entity;
    }
}
