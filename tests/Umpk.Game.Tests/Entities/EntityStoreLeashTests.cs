using Umpk.Game.Entities;
using Xunit;

namespace Umpk.Game.Tests.Entities;

/// <summary>A leash names its holder by id, and the store connects the two entities while both are tracked.</summary>
public sealed class EntityStoreLeashTests
{
    [Fact]
    public void AHolderIsFoundNowOrWhenItSpawns()
    {
        var store = new EntityStore();
        Entity first = store.Add(New(1)), second = store.Add(New(2)), holder = New(9);

        store.SetLeashHolder(first, 9);
        Assert.Equal((null, 9), (first.LeashHolder, first.LeashHolderId));

        store.Add(holder);
        store.SetLeashHolder(second, 9);
        Assert.Same(holder, first.LeashHolder);
        Assert.Same(holder, second.LeashHolder);

        store.SetLeashHolder(first, null);
        Assert.Equal((null, null), (first.LeashHolder, first.LeashHolderId));
        Assert.Same(holder, second.LeashHolder);
    }

    [Fact]
    public void ARemovedHolderIsForgottenButItsIdStays()
    {
        var store = new EntityStore();
        Entity leashed = store.Add(New(1));
        store.Add(New(9));
        store.SetLeashHolder(leashed, 9);

        store.Remove(9);
        Assert.Equal((null, 9), (leashed.LeashHolder, leashed.LeashHolderId));

        Entity again = store.Add(New(9));
        Assert.Same(again, leashed.LeashHolder);
    }

    [Fact]
    public void ARemovedEntityTakesNoHolderAnyMore()
    {
        var store = new EntityStore();
        Entity leashed = store.Add(New(1)), cleared = store.Add(New(2));
        store.SetLeashHolder(leashed, 9);
        store.SetLeashHolder(cleared, 9);

        store.Remove(1);
        store.Clear();
        store.Add(New(9));

        Assert.Null(leashed.LeashHolder);
        Assert.Null(cleared.LeashHolder);
    }

    [Fact]
    public void AHolderThatIsSetDirectlyKeepsTheIdInStep()
    {
        Entity leashed = New(1);

        leashed.LeashHolder = New(9);
        Assert.Equal(9, leashed.LeashHolderId);

        leashed.LeashHolder = null;
        Assert.Null(leashed.LeashHolderId);
    }

    private static Entity New(int id) => EntityTestFixtures.NewEntity(id, EntityTestFixtures.Zombie);
}
