using System.Collections.Immutable;
using Umpk.Protocol.Java.Codecs;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Packets;

/// <summary>How one era writes the part of an argument node after its name: the parser id, the parser's properties, and the suggestion provider.</summary>
/// <param name="Registry">The era's parser table.</param>
/// <param name="TimeHasMin">Whether <c>minecraft:time</c> carries a minimum (762+). Always true from 26.4, which also adds a maximum.</param>
/// <param name="RegistryForm">26.4+: parsers and suggestion providers are both registry entries with their own stream codecs.</param>
internal readonly record struct ArgumentWire(ArgumentTypeRegistry Registry, bool TimeHasMin = true, bool RegistryForm = false)
{
    private const byte HasMin = 1;
    private const byte HasMax = 2;

    private const string LiteralProvider = "minecraft:literal";

    // The 26.4 minecraft:command_suggestion_type registry, in id order (SerializableSuggestionTypes.bootstrap).
    private static readonly string[] SuggestionTypesV26_4 =
    [
        "minecraft:ask_server",
        "minecraft:available_sounds",
        "minecraft:summonable_entities",
        "minecraft:post_effects",
        LiteralProvider,
    ];

    /// <summary>The era token for the codec's wire shape. The registry form is named only when set, so the earlier eras keep their pinned tokens.</summary>
    public string ShapeToken => $"{Registry.ShapeToken},timemin={(TimeHasMin ? 1 : 0)}" + (RegistryForm ? ",registryform=1" : string.Empty);

    public ArgumentParserProperties? ReadProperties(ref PacketReader r, string parserName) =>
        RegistryForm ? ReadRegistryForm(ref r, parserName) : ArgumentTypeRegistry.ReadProperties(ref r, parserName, TimeHasMin);

    public void WriteProperties(ref PacketWriter w, string parserName, ArgumentParserProperties properties)
    {
        if (RegistryForm)
            WriteRegistryForm(ref w, parserName, properties);
        else
            ArgumentTypeRegistry.WriteProperties(ref w, parserName, properties, TimeHasMin);
    }

    public (Identifier Provider, ImmutableArray<string>? Literals) ReadSuggestion(ref PacketReader r)
    {
        if (!RegistryForm)
            return (Identifier.Parse(r.ReadString()), null);

        int id = r.ReadVarInt();
        if (id < 0 || id >= SuggestionTypesV26_4.Length)
            throw new ProtocolViolationException($"Declare-commands references unknown suggestion type id {id} (registry has {SuggestionTypesV26_4.Length} entries).");

        string name = SuggestionTypesV26_4[id];
        ImmutableArray<string>? literals = name == LiteralProvider ? [.. r.ReadList(static (ref PacketReader lr) => lr.ReadString())] : null;
        return (Identifier.Parse(name), literals);
    }

    public void WriteSuggestion(ref PacketWriter w, CommandArgumentData argument)
    {
        if (argument.SuggestionProvider is not { } provider)
            return;

        if (!RegistryForm)
        {
            w.WriteString(provider.ToString());
            return;
        }

        string name = provider.ToString();
        int id = Array.IndexOf(SuggestionTypesV26_4, name);
        if (id < 0)
            throw new ProtocolViolationException($"Suggestion provider '{name}' is not in this version's suggestion-type table.");

        w.WriteVarInt(id);
        if (name == LiteralProvider)
            w.WriteList(argument.SuggestionLiterals ?? [], static (ref PacketWriter lw, string literal) => lw.WriteString(literal));
    }

    private static ArgumentParserProperties ReadRegistryForm(ref PacketReader r, string parserName)
    {
        switch (parserName)
        {
            case "minecraft:word":
                return new StringArgumentProperties(BrigadierStringKind.SingleWord);
            case "minecraft:quoted_string":
                return new StringArgumentProperties(BrigadierStringKind.QuotablePhrase);
            case "minecraft:greedy_string":
                return new StringArgumentProperties(BrigadierStringKind.GreedyPhrase);
            case "minecraft:integer":
                {
                    byte flags = r.ReadByte();
                    int min = (flags & HasMin) != 0 ? r.ReadInt() : int.MinValue;
                    return new IntegerArgumentProperties(min, (flags & HasMax) != 0 ? r.ReadInt() : int.MaxValue) { BoundFlags = flags };
                }

            case "minecraft:time":
                {
                    byte flags = r.ReadByte();
                    int min = (flags & HasMin) != 0 ? r.ReadInt() : int.MinValue;
                    return new TimeArgumentProperties(min) { Max = (flags & HasMax) != 0 ? r.ReadInt() : int.MaxValue, BoundFlags = flags };
                }

            case "minecraft:long":
                {
                    byte flags = r.ReadByte();
                    long min = (flags & HasMin) != 0 ? r.ReadLong() : long.MinValue;
                    return new LongArgumentProperties(min, (flags & HasMax) != 0 ? r.ReadLong() : long.MaxValue) { BoundFlags = flags };
                }

            case "minecraft:float":
                {
                    byte flags = r.ReadByte();
                    float min = (flags & HasMin) != 0 ? r.ReadFloat() : -float.MaxValue;
                    return new FloatArgumentProperties(min, (flags & HasMax) != 0 ? r.ReadFloat() : float.MaxValue) { BoundFlags = flags };
                }

            case "minecraft:double":
                {
                    byte flags = r.ReadByte();
                    double min = (flags & HasMin) != 0 ? r.ReadDouble() : -double.MaxValue;
                    return new DoubleArgumentProperties(min, (flags & HasMax) != 0 ? r.ReadDouble() : double.MaxValue) { BoundFlags = flags };
                }

            case "minecraft:entity":
                {
                    byte flags = r.ReadByte();
                    return new EntityArgumentProperties((flags & 1) != 0, (flags & 2) != 0);
                }

            case "minecraft:score_holder":
                return new ScoreHolderArgumentProperties(r.ReadBool());
            case "minecraft:vec2" or "minecraft:vec3":
                return new CoordinatesArgumentProperties(r.ReadBool());
            case "minecraft:pattern":
                {
                    string pattern = r.ReadString();
                    return new PatternArgumentProperties(pattern, r.ReadBool() ? ItemCodecPrimitives.ReadNetworkComponent(ref r, ComponentWireEra.Modern) : null);
                }

            case "minecraft:resource" or "minecraft:resource_or_tag" or "minecraft:resource_selector":
                return new RegistryArgumentProperties(Identifier.Parse(r.ReadString()));
            case "minecraft:context_float_provider" or "minecraft:context_int_provider" or "minecraft:loot_modifier"
                or "minecraft:loot_predicate" or "minecraft:loot_table" or "minecraft:slot_source":
                return new ContextKeySetArgumentProperties(r.ReadVarInt());
            default:
                return ArgumentParserProperties.Empty;
        }
    }

    private static void WriteRegistryForm(ref PacketWriter w, string parserName, ArgumentParserProperties properties)
    {
        switch (properties)
        {
            // The string kind is the parser itself from 26.4, so it has no payload.
            case EmptyArgumentProperties or StringArgumentProperties:
                break;
            case IntegerArgumentProperties i:
                {
                    byte flags = WriteFlags(ref w, i.BoundFlags, i.Min != int.MinValue, i.Max != int.MaxValue);
                    if ((flags & HasMin) != 0)
                        w.WriteInt(i.Min);

                    if ((flags & HasMax) != 0)
                        w.WriteInt(i.Max);

                    break;
                }

            case TimeArgumentProperties t:
                {
                    byte flags = WriteFlags(ref w, t.BoundFlags, t.Min != int.MinValue, t.Max != int.MaxValue);
                    if ((flags & HasMin) != 0)
                        w.WriteInt(t.Min);

                    if ((flags & HasMax) != 0)
                        w.WriteInt(t.Max);

                    break;
                }

            case LongArgumentProperties l:
                {
                    byte flags = WriteFlags(ref w, l.BoundFlags, l.Min != long.MinValue, l.Max != long.MaxValue);
                    if ((flags & HasMin) != 0)
                        w.WriteLong(l.Min);

                    if ((flags & HasMax) != 0)
                        w.WriteLong(l.Max);

                    break;
                }

            case FloatArgumentProperties f:
                {
                    byte flags = WriteFlags(ref w, f.BoundFlags, f.Min != -float.MaxValue, f.Max != float.MaxValue);
                    if ((flags & HasMin) != 0)
                        w.WriteFloat(f.Min);

                    if ((flags & HasMax) != 0)
                        w.WriteFloat(f.Max);

                    break;
                }

            case DoubleArgumentProperties d:
                {
                    byte flags = WriteFlags(ref w, d.BoundFlags, d.Min != -double.MaxValue, d.Max != double.MaxValue);
                    if ((flags & HasMin) != 0)
                        w.WriteDouble(d.Min);

                    if ((flags & HasMax) != 0)
                        w.WriteDouble(d.Max);

                    break;
                }

            case EntityArgumentProperties e:
                w.WriteByte((byte)((e.SingleTarget ? 1 : 0) | (e.PlayersOnly ? 2 : 0)));
                break;
            case ScoreHolderArgumentProperties sh:
                w.WriteBool(sh.AllowsMultiple);
                break;
            case CoordinatesArgumentProperties c:
                w.WriteBool(c.CenterCorrect);
                break;
            case PatternArgumentProperties p:
                w.WriteString(p.Pattern);
                w.WriteBool(p.ErrorMessage is not null);
                if (p.ErrorMessage is { } message)
                    ItemCodecPrimitives.WriteNetworkComponent(ref w, message, ComponentWireEra.Modern);

                break;
            case RegistryArgumentProperties registry:
                w.WriteString(registry.Registry.ToString());
                break;
            case ContextKeySetArgumentProperties keys:
                w.WriteVarInt(keys.ContextKeySetId);
                break;
            default:
                throw new ProtocolViolationException($"Unhandled argument property payload {properties.GetType().Name} for parser '{parserName}'.");
        }
    }

    private static byte WriteFlags(ref PacketWriter w, byte? received, bool hasMin, bool hasMax)
    {
        byte flags = received ?? (byte)((hasMin ? HasMin : 0) | (hasMax ? HasMax : 0));
        w.WriteByte(flags);
        return flags;
    }
}
