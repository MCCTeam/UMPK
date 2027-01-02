using Umpk.Client.Commands.Suggestions;
using Umpk.Client.Internal;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Signing;

namespace Umpk.Client.Commands;

/// <summary>What the parser of the vanilla client looks up outside the command tree. The delegates read the live session, because a tree outlives changes to both.</summary>
/// <param name="SignsInnermostCommand">Whether the message arguments of the innermost redirected command are signed, as in 1.19. From 1.19.1 a redirect back to the root, such as <c>execute ... run</c>, ends the signed part of the command.</param>
/// <param name="AllowsSelectors">Whether the player may use <c>@</c> selectors. Without the permission a selector argument is rejected and a message is plain text.</param>
/// <param name="IsEntityType">Whether an entity type is registered.</param>
internal sealed record CommandClientProfile(bool SignsInnermostCommand, Func<bool> AllowsSelectors, Func<string, bool> IsEntityType)
{
    /// <summary>What the suggestions read from the session. Without one the server has to complete everything that depends on it.</summary>
    public SuggestionSession? Session { get; init; }

    /// <summary>The suggestion rules of the version.</summary>
    public SuggestionRules Rules { get; init; } = SuggestionRules.Newest;

    private const int GamemasterLevel = 2;

    /// <summary>The profile of a tree without a session: it accepts every selector and entity type.</summary>
    public static CommandClientProfile Unrestricted { get; } = new(SignsInnermostCommand: false, static () => true, static _ => true);

    /// <param name="version">The version of the session.</param>
    /// <param name="state">The state of the session.</param>
    /// <param name="pick">Reads the block or entity at the crosshair.</param>
    public static CommandClientProfile For(JavaVersion version, ClientState state, Func<InteractionPickResult> pick)
    {
        bool checksPermission = ChecksSelectorPermission(version.Version.Protocol);
        return new CommandClientProfile(
            ChatSigningEras.TryFromFeature(version.Features.ChatSigning, out ChatSignatureEra era) && era == ChatSignatureEra.V1_19,
            () => !checksPermission || state.Self.PermissionLevel >= GamemasterLevel,
            id => state.Registries is not { } registries || (Identifier.TryParse(id, out Identifier type) && registries.EntityTypes.TryGet(type, out _)))
        {
            Session = new SuggestionSession(state, version.Version.Protocol, pick),
            Rules = SuggestionRules.For(version.Version.Protocol),
        };
    }

    // 1.21.1 to 1.21.5 and 1.21.11 onward ask the local player. The clients before 1.21.1 have no check, and those of 1.21.6 to 1.21.10 allow selectors to everyone. 1.21 shares its protocol with 1.21.1 and is treated the same.
    private static bool ChecksSelectorPermission(int protocol) => protocol is (>= 767 and <= 770) or >= 774;
}
