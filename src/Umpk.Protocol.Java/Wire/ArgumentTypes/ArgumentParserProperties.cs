using Umpk.Text;

namespace Umpk.Protocol.Java.Packets;

/// <summary>The typed property payload of a command argument parser. Most vanilla parsers are singletons with an empty payload (<see cref="Empty"/>); a handful carry structured data (the brigadier numerics and string, entity, score_holder, time, and the resource*/resource_or_tag* family that names a registry). This hierarchy models exactly the payloads the serializers write, so a decoded tree re-encodes byte-identically. Unknown parsers are never decoded into this type: the codec rejects a parser id outside the version's argument-type table (its payload has no length prefix and cannot be skipped), so there is no opaque-bytes fallback.</summary>
/// <remarks>The structured payloads match the 1.21.5 numeric, string, entity, score-holder, time, and resource argument serializers.</remarks>
public abstract record ArgumentParserProperties
{
    private protected ArgumentParserProperties()
    {
    }

    /// <summary>The shared empty payload for every singleton parser (no property bytes on the wire).</summary>
    public static EmptyArgumentProperties Empty { get; } = new();
}

/// <summary>A parser with no property bytes.</summary>
public sealed record EmptyArgumentProperties : ArgumentParserProperties;

/// <summary>The brigadier string type (<c>brigadier:string</c>): a single VarInt enum (single-word=0, quotable-phrase=1, greedy-phrase=2).</summary>
public sealed record StringArgumentProperties(BrigadierStringKind Kind) : ArgumentParserProperties;

/// <summary>The Brigadier string parser mode: word, quotable phrase, or greedy phrase.</summary>
public enum BrigadierStringKind
{
    /// <summary>A single unquoted word.</summary>
    SingleWord = 0,

    /// <summary>A word or a double-quoted phrase.</summary>
    QuotablePhrase = 1,

    /// <summary>The greedy remainder of the input.</summary>
    GreedyPhrase = 2,
}

/// <summary>A brigadier integer range (<c>brigadier:integer</c>): a flags byte then the present bounds (bit 1 = has-min, bit 2 = has-max). Absence is encoded as <c>Int32.MinValue</c>/<c>Int32.MaxValue</c>.</summary>
public sealed record IntegerArgumentProperties(int Min, int Max) : ArgumentParserProperties
{
    /// <summary>The 26.4+ bound-presence flags as received. They can name a bound that equals the type's own limit, which the values alone cannot show. Null derives the flags from the values.</summary>
    internal byte? BoundFlags { get; init; }
}

/// <summary>A brigadier long range (<c>brigadier:long</c>): flags byte then present bounds.</summary>
public sealed record LongArgumentProperties(long Min, long Max) : ArgumentParserProperties
{
    /// <summary>The 26.4+ bound-presence flags as received. They can name a bound that equals the type's own limit, which the values alone cannot show. Null derives the flags from the values.</summary>
    internal byte? BoundFlags { get; init; }
}

/// <summary>A brigadier float range (<c>brigadier:float</c>): flags byte then present bounds.</summary>
public sealed record FloatArgumentProperties(float Min, float Max) : ArgumentParserProperties
{
    /// <summary>The 26.4+ bound-presence flags as received. They can name a bound that equals the type's own limit, which the values alone cannot show. Null derives the flags from the values.</summary>
    internal byte? BoundFlags { get; init; }
}

/// <summary>A brigadier double range (<c>brigadier:double</c>): flags byte then present bounds.</summary>
public sealed record DoubleArgumentProperties(double Min, double Max) : ArgumentParserProperties
{
    /// <summary>The 26.4+ bound-presence flags as received. They can name a bound that equals the type's own limit, which the values alone cannot show. Null derives the flags from the values.</summary>
    internal byte? BoundFlags { get; init; }
}

/// <summary>The <c>minecraft:entity</c> parser: a single flags byte (bit 1 = single, bit 2 = players-only).</summary>
public sealed record EntityArgumentProperties(bool SingleTarget, bool PlayersOnly) : ArgumentParserProperties;

/// <summary>The <c>minecraft:score_holder</c> parser: a single flags byte (bit 1 = allows-multiple).</summary>
public sealed record ScoreHolderArgumentProperties(bool AllowsMultiple) : ArgumentParserProperties;

/// <summary>The <c>minecraft:time</c> parser: a big-endian int minimum from 1.19.4. <c>Int32.MinValue</c> means no limit, which is what a 26.4+ node without a minimum decodes to.</summary>
public sealed record TimeArgumentProperties(int Min) : ArgumentParserProperties
{
    /// <summary>The largest accepted time in ticks (26.4+). <c>Int32.MaxValue</c> means no limit, which is the only value earlier versions have.</summary>
    public int Max { get; init; } = int.MaxValue;

    /// <summary>The 26.4+ bound-presence flags as received, or null to derive them from the values.</summary>
    internal byte? BoundFlags { get; init; }
}

/// <summary>A registry-scoped parser (<c>minecraft:resource</c>, <c>resource_key</c>, <c>resource_or_tag</c>, <c>resource_or_tag_key</c>, <c>resource_selector</c>): a single resource-location naming the registry key.</summary>
public sealed record RegistryArgumentProperties(Identifier Registry) : ArgumentParserProperties;

/// <summary>The <c>minecraft:pattern</c> parser (26.4+): the input must match a regular expression.</summary>
/// <param name="Pattern">The Java regular expression.</param>
/// <param name="ErrorMessage">The message to show when the input does not match, or null for the default one.</param>
public sealed record PatternArgumentProperties(string Pattern, Component? ErrorMessage) : ArgumentParserProperties;

/// <summary>A <c>minecraft:vec2</c> or <c>minecraft:vec3</c> parser from 26.4, which names whether whole-number coordinates move to the block center.</summary>
/// <param name="CenterCorrect">Whether a whole-number horizontal coordinate means the center of the block.</param>
public sealed record CoordinatesArgumentProperties(bool CenterCorrect) : ArgumentParserProperties;

/// <summary>A loot-context parser from 26.4 (<c>loot_table</c>, <c>loot_predicate</c>, <c>loot_modifier</c>, <c>slot_source</c>, <c>context_int_provider</c>, <c>context_float_provider</c>): the context keys that an inline definition may use.</summary>
/// <param name="ContextKeySetId">The numeric id in the <c>minecraft:context_key_set</c> registry.</param>
public sealed record ContextKeySetArgumentProperties(int ContextKeySetId) : ArgumentParserProperties;
