using Umpk.Game.Registries;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    private const int MaxGameRuleChanges = 256;

    private const int MaxGameRuleValueLength = 64;

    private static readonly Identifier GameRuleRegistry = Identifier.Minecraft("game_rule");

    /// <summary>Game rule request (26.3-26.4): a counted list of rule id and value text.</summary>
    internal static readonly PacketCodec<ServerboundSetGameRulePacket> SetGameRuleV26_3 =
        PacketCodec<ServerboundSetGameRulePacket>.Of(
            static (ref PacketWriter w, ServerboundSetGameRulePacket p, PacketCodecContext _) =>
            {
                w.WriteList(p.Values, static (ref PacketWriter vw, KeyValuePair<Identifier, string> value) =>
                {
                    vw.WriteString(value.Key.ToString());
                    vw.WriteString(value.Value);
                });
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                return new ServerboundSetGameRulePacket(r.ReadList(static (ref PacketReader vr) =>
                    new KeyValuePair<Identifier, string>(Identifier.Parse(vr.ReadString()), vr.ReadString())));
            },
            WireShape.Of("varint*(identifier,string)"));

    /// <summary>Game rule request (26.4.1+): at most 256 entries, each the <c>minecraft:game_rule</c> registry id and a value text of at most 64 characters.</summary>
    internal static readonly PacketCodec<ServerboundSetGameRulePacket> SetGameRuleV26_4_1 =
        PacketCodec<ServerboundSetGameRulePacket>.Of(
            static (ref PacketWriter w, ServerboundSetGameRulePacket p, PacketCodecContext context) =>
            {
                CheckGameRuleCount(p.Values.Count);
                IRegistry rules = GameRules(context);
                w.WriteVarInt(p.Values.Count);
                foreach ((Identifier rule, string value) in p.Values)
                {
                    if (!rules.TryGetNetworkId(rule, out int id))
                        throw new ProtocolViolationException($"Game rule '{rule}' is not in the game rule registry.");

                    w.WriteVarInt(id);
                    w.WriteString(value, MaxGameRuleValueLength);
                }
            },
            static (ref PacketReader r, PacketCodecContext context) =>
            {
                int count = r.ReadVarInt();
                CheckGameRuleCount(count);
                IRegistry rules = GameRules(context);
                var values = new KeyValuePair<Identifier, string>[count];
                for (int i = 0; i < count; i++)
                {
                    int id = r.ReadVarInt();
                    if (!rules.TryGetKey(id, out Identifier rule))
                        throw new ProtocolViolationException($"Game rule id {id} is not in the game rule registry.");

                    values[i] = new(rule, r.ReadString(MaxGameRuleValueLength));
                }

                return new ServerboundSetGameRulePacket(values);
            },
            WireShape.Of("varint*(varint,string)", "max=256,64"));

    private static void CheckGameRuleCount(int count)
    {
        if (count is < 0 or > MaxGameRuleChanges)
            throw new ProtocolViolationException($"A game rule request of {count} entries is outside the 0-{MaxGameRuleChanges} range.");
    }

    private static IRegistry GameRules(PacketCodecContext context) =>
        context.Registries.TryGetRegistry(GameRuleRegistry, out IRegistry rules)
            ? rules
            : throw new ProtocolViolationException("The session has no game rule registry.");

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetGameRule(PacketBindings bindings)
    {
        // 26.4.1 replaced the rule name with its registry id and added both limits.
        bindings.Packet(WorldPackets.Serverbound.SetGameRule)
            .From(JavaProtocols.V26_3, WorldStateCodecs.SetGameRuleV26_3)
            .From(JavaProtocols.V26_4_1, WorldStateCodecs.SetGameRuleV26_4_1);
    }
}
