using Umpk.Client.Internal;
using Umpk.Game.Registries;
using Umpk.Game.World;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>What the vanilla client reads from its session to suggest arguments. Every member reads the live state, so use it on the session loop.</summary>
internal sealed class SuggestionSession(ClientState state, int protocol, Func<InteractionPickResult> pick)
{
    private const int GamemasterLevel = 2;

    private readonly RegistrySuggestionSource _typedRegistries = new(() => state.Registries);

    public bool IsOperator => state.Self.PermissionLevel >= GamemasterLevel;

    public IEnumerable<string> PlayerNames => state.TabList.Entries.Select(static entry => entry.Profile.Name);

    public IEnumerable<string> TeamNames => state.Scoreboard.Teams.Select(static team => team.Name);

    /// <summary>The dimensions of the server, or null before the server has named them.</summary>
    public IReadOnlyList<Identifier>? Levels => state.Levels;

    /// <summary>The UUID of the entity at the crosshair.</summary>
    public string? SelectedEntity =>
        pick() is { Kind: InteractionPickKind.Entity, EntityId: { } id } && state.EntitiesOrNull?.TryGet(id, out Game.Entities.Entity? entity) == true
            ? entity.Uuid.ToString()
            : null;

    /// <summary>The block at the crosshair.</summary>
    public BlockHitResult? SelectedBlock => pick() is { Kind: InteractionPickKind.Block, BlockHit: { Hit: true } hit } ? hit : null;

    public Registry<BlockDefinition>? Blocks => state.Registries?.Blocks;

    public IEnumerable<Identifier>? EnabledItems =>
        Entries(RegistryIds.Item)?.Where(id => state.EnabledFeatures.IsItemEnabled(id, protocol) != false);

    public IEnumerable<Identifier>? EnabledBlocks =>
        Entries(RegistryIds.Block)?.Where(id => state.EnabledFeatures.IsBlockEnabled(id, protocol) != false);

    /// <summary>The entries of a registry, or null when the client does not know them.</summary>
    public IReadOnlyCollection<Identifier>? Entries(Identifier registry)
    {
        Identifier[] ids = [.. _typedRegistries.GetEntries(registry)];
        if (ids.Length == 0 && state.Registries?.Snapshot.TryGetRegistry(registry, out Registry<object> names) == true)
            ids = [.. names.Select(static entry => entry.Id)];

        return ids.Length == 0 ? null : ids;
    }

    /// <summary>The tags of a registry, or null when the server has not sent them.</summary>
    public IReadOnlyCollection<Identifier>? Tags(Identifier registry) => state.RegistryTags.TagsOf(registry);
}
