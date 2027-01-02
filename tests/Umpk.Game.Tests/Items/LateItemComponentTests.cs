using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Xunit;

namespace Umpk.Game.Tests.Items;

public sealed class LateItemComponentTests
{
    [Fact]
    public void EveryComponentKeyIsListedOnce() =>
        Assert.Equal(DataComponents.All.Count, DataComponents.All.Select(static type => type.Id).Distinct().Count());

    [Theory]
    [InlineData("minecraft:use_effects")]
    [InlineData("minecraft:weapon")]
    [InlineData("minecraft:kinetic_weapon")]
    [InlineData("minecraft:dispense_behavior")]
    [InlineData("minecraft:tropical_fish/pattern")]
    [InlineData("minecraft:sign_text_back")]
    [InlineData("minecraft:cushion/color")]
    public void TheListNamesTheLateComponents(string id) =>
        Assert.Contains(DataComponents.All, type => type.Id == Identifier.Parse(id));

    /// <summary>The parameterless records are the values vanilla uses for an empty data form.</summary>
    [Fact]
    public void DefaultsAreTheVanillaOnes()
    {
        Assert.Equal(new UseEffectsComponent(false, true, 0.2f), new UseEffectsComponent());
        Assert.Equal(new WeaponComponent(1, 0.0f), new WeaponComponent());
        Assert.Equal(new AttackRangeComponent(0.0f, 3.0f, 0.0f, 5.0f, 0.3f, 1.0f), new AttackRangeComponent());
        Assert.Equal(new SwingAnimationComponent("whack", 6), new SwingAnimationComponent());
        Assert.Equal(new BlockItemDamage(1.0f, 0.0f, 1.0f), new BlockItemDamage());
        Assert.True(new ConsumeEffectEntry(3).DirectionalParticles);
    }

    [Fact]
    public void InlineTrimPartsTakePartInEquality()
    {
        var reference = new TrimComponent(Identifier.Minecraft("gold"), Identifier.Minecraft("coast"));
        TrimComponent inline = reference with
        {
            InlinePattern = new TrimPatternDetails(Identifier.Parse("example:p"), Umpk.Text.Component.Text("P"), Decal: true),
        };

        Assert.NotEqual(reference, inline);
        Assert.Null(reference.InlineMaterial);
        Assert.Equal(reference, inline with { InlinePattern = null });
    }

    [Fact]
    public void AHiddenEffectTakesPartInEquality()
    {
        var effect = new MobEffectDetail(Identifier.Minecraft("speed"), 1, 20);

        Assert.NotEqual(effect, effect with { HiddenEffect = effect });
        Assert.Equal(effect with { HiddenEffect = effect }, effect with { HiddenEffect = effect with { } });
    }
}
