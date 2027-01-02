using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

public static partial class WorldPackets
{
    public static partial class Clientbound
    {
        /// <summary>Time update (<c>minecraft:set_time</c> / 1.8 <c>update_time</c>).</summary>
        public static readonly PacketType<ClientboundSetTimePacket> SetTime =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("set_time"));
    }
}

// Time, spawn, respawn, and difficulty

/// <summary>Time update. The 1.8/1.21.5 shape carries <see cref="GameTime"/> and <see cref="DayTime"/> (with a 1.21.5-only tick-day-time flag); the 26.2 shape drops those two and carries a per-world-clock map (<see cref="ClockUpdates"/>) as raw payload bytes, which 26.3+ also decodes into <see cref="Clocks"/>. The clock registry is host state, so the packet cannot say which clock is the day time.</summary>
public sealed record ClientboundSetTimePacket(
    long GameTime,
    long DayTime,
    bool TickDayTime,
    byte[] ClockUpdates) : IPacket
{
    /// <summary>The changed world clocks in wire order (26.3+), or null on earlier versions. A 26.3+ frame encodes from this list when it is set, and from <see cref="ClockUpdates"/> otherwise.</summary>
    public IReadOnlyList<WorldClockUpdate>? Clocks { get; init; }

    /// <inheritdoc />
    public PacketType Type => WorldPackets.Clientbound.SetTime;
}

/// <summary>The state of one world clock.</summary>
/// <param name="ClockId">The id in the <c>minecraft:world_clock</c> registry.</param>
/// <param name="TotalTicks">The clock time in ticks.</param>
/// <param name="PartialTick">The part of the next tick that has passed.</param>
/// <param name="Rate">How many clock ticks pass per game tick. 0 is a stopped clock.</param>
public readonly record struct WorldClockUpdate(int ClockId, long TotalTicks, float PartialTick, float Rate);
