using Umpk.Client.Internal;
using Xunit;

namespace Umpk.Client.Tests;

public sealed class VanillaEntityBodyEstimateTests
{
    [Theory]
    [InlineData("snowball", true)]
    [InlineData("ice_ball", true)]
    [InlineData("frostbite", false)]
    [InlineData("fireball", false)]
    [InlineData("wind_charge", false)]
    public void OnlyRedirectableProjectilesAndBodiesTakeTheCrosshair(string type, bool neverPickable)
        => Assert.Equal(neverPickable, VanillaEntityBodyEstimate.IsNeverPickable(Identifier.Minecraft(type)));
}
