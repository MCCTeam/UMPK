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
    private const int GamemasterLevel = 2;

    /// <summary>The profile of a tree without a session: it accepts every selector and entity type.</summary>
    public static CommandClientProfile Unrestricted { get; } = new(SignsInnermostCommand: false, static () => true, static _ => true);

    public static CommandClientProfile For(JavaVersion version, ClientState state)
    {
        bool checksPermission = ChecksSelectorPermission(version.Version.Protocol);
        return new CommandClientProfile(
            ChatSigningEras.TryFromFeature(version.Features.ChatSigning, out ChatSignatureEra era) && era == ChatSignatureEra.V1_19,
            () => !checksPermission || state.Self.PermissionLevel >= GamemasterLevel,
            id => state.Registries is not { } registries || (Identifier.TryParse(id, out Identifier type) && registries.EntityTypes.TryGet(type, out _)));
    }

    // 1.21.1 to 1.21.5 and 1.21.11 onward ask the local player. The clients before 1.21.1 have no check, and those of 1.21.6 to 1.21.10 allow selectors to everyone. 1.21 shares its protocol with 1.21.1 and is treated the same.
    private static bool ChecksSelectorPermission(int protocol) => protocol is (>= 767 and <= 770) or >= 774;
}
