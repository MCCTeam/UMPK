using Umpk.Game.Entities;
using Xunit;

namespace Umpk.Game.Tests.Entities;

/// <summary>The villager ids in vanilla's registration order, which every dataset from 1.14 repeats.</summary>
public sealed class VillagerDataTests
{
    [Fact]
    public void ProfessionNames_MatchTheVanillaRegistrationOrder()
    {
        string[] expected =
        [
            "none", "armorer", "butcher", "cartographer", "cleric", "farmer", "fisherman", "fletcher", "leatherworker",
            "librarian", "mason", "nitwit", "shepherd", "toolsmith", "weaponsmith",
        ];

        Assert.Equal(expected, Enumerable.Range(0, 15).Select(id => VillagerDataNames.ProfessionName(id)!.Value.Path));
        Assert.Null(VillagerDataNames.ProfessionName(15));
        Assert.Null(VillagerDataNames.ProfessionName(-1));
    }

    [Fact]
    public void TypeNames_MatchTheVanillaRegistrationOrder()
    {
        string[] expected = ["desert", "jungle", "plains", "savanna", "snow", "swamp", "taiga"];

        Assert.Equal(expected, Enumerable.Range(0, 7).Select(id => VillagerDataNames.TypeName(id)!.Value.Path));
        Assert.Null(VillagerDataNames.TypeName(7));
        Assert.Null(VillagerDataNames.TypeName(-1));
    }
}
