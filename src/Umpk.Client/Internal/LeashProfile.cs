using Umpk.Game.Entities;

namespace Umpk.Client.Internal;

/// <summary>How a version reads the leash packet.</summary>
/// <param name="WaitsForHolder">Whether the client keeps the holder's id and looks for the entity later (1.14+). Id 0 then means no leash. Earlier clients look for the holder once, and an unknown id means no leash.</param>
internal readonly record struct LeashProfile(bool WaitsForHolder)
{
    private const int FirstWaitingProtocol = 477;
    private const int FirstLeashableBoatProtocol = 767;

    public static LeashProfile ForProtocol(int protocol) => new(protocol >= FirstWaitingProtocol);

    /// <summary>Whether the client accepts a leash on the entity: every mob, and boats and rafts from 1.21. Players, armor stands and mannequins are living but no mobs.</summary>
    public static bool CanBeLeashed(Entity entity, int protocol)
    {
        string path = entity.Type.Id.Path;
        return !entity.Type.Id.IsMinecraft
            || path is not ("player" or "armor_stand" or "mannequin")
            && (protocol >= FirstLeashableBoatProtocol || !path.EndsWith("boat", StringComparison.Ordinal) && !path.EndsWith("raft", StringComparison.Ordinal));
    }
}
