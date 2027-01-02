namespace Umpk.Client.Commands.Suggestions;

/// <summary>The parts of the vanilla client's suggestions that changed between versions and that the argument types of the tree do not show.</summary>
/// <param name="WordSeparators">The characters after which typed text can match as well as at the start of a suggestion: none before 1.16, the underscore from then on, the dot too from 1.20.5, and the slash too from 1.21.4.</param>
/// <param name="MatchesEveryPath">Whether text without a colon matches the path of any identifier. Before 1.21.11 only the paths of the <c>minecraft</c> namespace match.</param>
/// <param name="TagsKeepTheirPrefix">Whether a typed <c>#</c> stays part of the block and item tags (1.19). Earlier clients complete the tag name after it.</param>
/// <param name="EntitySelectorsNeedPermission">Whether only an operator is offered selectors for an entity, while the parser accepts them from everyone. From 1.21 the parser and the suggestions ask the same question.</param>
/// <param name="NearestEntitySelector"><c>@n</c> (1.21).</param>
/// <param name="PredicateOption">The <c>predicate</c> selector option (1.15).</param>
/// <param name="SnakeCaseBelowName">The display slot <c>below_name</c>, which was <c>belowName</c> before 1.20.2.</param>
/// <param name="SendsLevels">Whether the join packet names the dimensions (1.16). Earlier clients know the three vanilla ones.</param>
/// <param name="LightningIsNotSummonable">1.14 and 1.15 leave <c>lightning_bolt</c> out of the summonable entities.</param>
/// <param name="HasExperimentalEntries">Whether the version registers entries behind a feature flag, so that a registry holds entries the client does not offer.</param>
/// <param name="Slots">The names of the inventory slots.</param>
internal sealed record SuggestionRules(
    string WordSeparators,
    bool MatchesEveryPath,
    bool TagsKeepTheirPrefix,
    bool EntitySelectorsNeedPermission,
    bool NearestEntitySelector,
    bool PredicateOption,
    bool SnakeCaseBelowName,
    bool SendsLevels,
    bool LightningIsNotSummonable,
    bool HasExperimentalEntries,
    SlotNames Slots)
{
    /// <summary>The rules of the newest version, for a tree without a session.</summary>
    public static SuggestionRules Newest { get; } = For(int.MaxValue);

    public static SuggestionRules For(int protocol) => new(
        WordSeparators: protocol < 735 ? "" : protocol < 766 ? "_" : protocol < 769 ? "._" : "._/",
        MatchesEveryPath: protocol >= 774,
        TagsKeepTheirPrefix: protocol >= 759,
        EntitySelectorsNeedPermission: protocol < 767,
        NearestEntitySelector: protocol >= 767,
        PredicateOption: protocol >= 573,
        SnakeCaseBelowName: protocol >= 764,
        SendsLevels: protocol >= 735,
        LightningIsNotSummonable: protocol is >= 477 and < 735,
        HasExperimentalEntries: protocol is 761 or 762 or 765 or 766 or 768,
        Slots: protocol < 766 ? SlotNames.Classic : protocol < 770 ? SlotNames.Ranges : protocol < 775 ? SlotNames.SharedSaddle : SlotNames.MobInventory);
}
