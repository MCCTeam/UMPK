using Umpk.Game.Registries;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>The world clocks of a 26.1+ session. The server names each clock by its id in the synchronized <c>minecraft:world_clock</c> registry and sends only the clocks that changed, so the client advances the others from the game time. The day time of a dimension is the clock that its dimension type names.</summary>
internal sealed class WorldClockState
{
    private const string DefaultClockKey = "default_clock";

    private static readonly Identifier ClockRegistry = Identifier.Minecraft("world_clock");

    private static readonly Identifier OverworldClock = Identifier.Minecraft("overworld");

    private static readonly Identifier EndClock = Identifier.Minecraft("the_end");

    private readonly Dictionary<Identifier, int> _clockIds = [];

    private readonly Dictionary<Identifier, Identifier?> _defaultClocks = [];

    private readonly Dictionary<int, Clock> _clocks = [];

    private long _lastGameTime;

    /// <summary>Records the clock ids and the clock that each dimension type uses. Other registries have no effect.</summary>
    public void RecordContents(ClientboundConfigRegistryDataPacket registry)
    {
        if (registry.Registry == ClockRegistry)
        {
            _clockIds.Clear();
            for (int id = 0; id < registry.Entries.Count; id++)
                _clockIds[registry.Entries[id].Id] = id;
        }
        else if (registry.Registry == RegistryIds.DimensionType)
        {
            _defaultClocks.Clear();
            foreach (PackedRegistryEntry entry in registry.Entries)
                _defaultClocks[entry.Id] = entry.Data is NbtCompound type
                    ? Identifier.TryParse(type.GetString(DefaultClockKey), out Identifier clock) ? clock : null
                    : VanillaClock(entry.Id);
        }
    }

    /// <summary>Advances every clock to the packet's game time, then applies the clocks that it carries.</summary>
    public void Apply(ClientboundSetTimePacket packet)
    {
        if (packet.Clocks is not { } updates)
            return;

        long elapsed = packet.GameTime - _lastGameTime;
        _lastGameTime = packet.GameTime;
        foreach (Clock clock in _clocks.Values)
            clock.Advance(elapsed);

        foreach (WorldClockUpdate update in updates)
            _clocks[update.ClockId] = new Clock(update.TotalTicks, update.PartialTick, update.Rate);
    }

    /// <summary>The day time in a dimension type: its clock in total ticks, or 0 when the type has no clock.</summary>
    public long DayTime(Identifier dimensionType)
    {
        Identifier? name = _defaultClocks.TryGetValue(dimensionType, out Identifier? declared) ? declared : VanillaClock(dimensionType);
        return name is { } clockName && _clockIds.TryGetValue(clockName, out int id) && _clocks.TryGetValue(id, out Clock? clock)
            ? clock.TotalTicks
            : 0;
    }

    /// <summary>Forgets the clock values. The registry contents stay, because a configuration re-entry does not have to send them again.</summary>
    public void ResetClocks()
    {
        _clocks.Clear();
        _lastGameTime = 0;
    }

    /// <summary>Forgets everything that belongs to one connection.</summary>
    public void Clear()
    {
        ResetClocks();
        _clockIds.Clear();
        _defaultClocks.Clear();
    }

    // The server leaves out the contents of an entry that the client knows from the vanilla data pack.
    private static Identifier? VanillaClock(Identifier dimensionType) => dimensionType.IsMinecraft
        ? dimensionType.Path switch
        {
            "overworld" or "overworld_caves" => OverworldClock,
            "the_end" => EndClock,
            _ => null,
        }
        : null;

    private sealed class Clock(long totalTicks, float partialTick, float rate)
    {
        private float _partialTick = partialTick;

        public long TotalTicks { get; private set; } = totalTicks;

        public void Advance(long gameTicks)
        {
            double partial = _partialTick + ((double)gameTicks * rate);
            long whole = (long)Math.Floor(partial);
            _partialTick = (float)(partial - whole);
            TotalTicks += whole;
        }
    }
}
