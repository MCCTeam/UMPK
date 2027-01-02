namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>Statistic values of the player (<c>minecraft:award_stats</c>).</summary>
        public static readonly PacketType<ClientboundAwardStatsPacket> AwardStats =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("award_stats"));
    }
}

/// <summary>Statistic values of the player.</summary>
/// <param name="Values">The changed statistics, in wire order.</param>
public sealed record ClientboundAwardStatsPacket(IReadOnlyList<StatisticValue> Values) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.AwardStats;
}

/// <summary>One statistic and its value.</summary>
/// <param name="TypeId">The id in the <c>minecraft:stat_type</c> registry.</param>
/// <param name="ValueId">The id in the registry that the type counts, for example the block registry for <c>minecraft:mined</c>.</param>
/// <param name="Amount">The value.</param>
public readonly record struct StatisticValue(int TypeId, int ValueId, int Amount);
