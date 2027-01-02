using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Game.Scoreboard;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.UiCodecShared;

namespace Umpk.Protocol.Java.Codecs;

public static partial class UiMiscCodecs
{
    // Each of the four sign lines has a 384-character wire limit.
    private const int SignLineMaxLength = 384;

    private static void WriteSignLines(ref PacketWriter w, ServerboundSignUpdatePacket p)
    {
        w.WriteString(p.Line1, SignLineMaxLength);
        w.WriteString(p.Line2, SignLineMaxLength);
        w.WriteString(p.Line3, SignLineMaxLength);
        w.WriteString(p.Line4, SignLineMaxLength);
    }

    /// <summary>Sign update (1.8): pre-1.14 block position followed by four lines, each the JSON form of a text component. A line that is not plain text is read as its plain text.</summary>
    public static readonly PacketCodec<ServerboundSignUpdatePacket> SignUpdateV1_8 =
        PacketCodec<ServerboundSignUpdatePacket>.Of(
            static (ref PacketWriter w, ServerboundSignUpdatePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Pos, BlockPosLayout.PrePacked114);
                w.WriteString(LegacyTextJson.FromPlain(p.Line1), SignLineMaxLength);
                w.WriteString(LegacyTextJson.FromPlain(p.Line2), SignLineMaxLength);
                w.WriteString(LegacyTextJson.FromPlain(p.Line3), SignLineMaxLength);
                w.WriteString(LegacyTextJson.FromPlain(p.Line4), SignLineMaxLength);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos pos = r.ReadBlockPos(BlockPosLayout.PrePacked114);
                return new ServerboundSignUpdatePacket(
                    pos, IsFrontText: true,
                    LegacyTextJson.ToPlain(r.ReadString(SignLineMaxLength)), LegacyTextJson.ToPlain(r.ReadString(SignLineMaxLength)),
                    LegacyTextJson.ToPlain(r.ReadString(SignLineMaxLength)), LegacyTextJson.ToPlain(r.ReadString(SignLineMaxLength)));
            },
            WireShape.Of("pos,json,json,json,json"));

    /// <summary>Sign update (1.9-1.13.2): pre-1.14 block position (y in the middle 12 bits) followed by four line strings. No front/back flag.</summary>
    public static readonly PacketCodec<ServerboundSignUpdatePacket> SignUpdateV1_9 =
        PacketCodec<ServerboundSignUpdatePacket>.Of(
            static (ref PacketWriter w, ServerboundSignUpdatePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Pos, BlockPosLayout.PrePacked114);
                WriteSignLines(ref w, p);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos pos = r.ReadBlockPos(BlockPosLayout.PrePacked114);
                return new ServerboundSignUpdatePacket(
                    pos, IsFrontText: true,
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength),
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength));
            });

    /// <summary>Sign update (1.14-1.19.4): 1.14 block position (y in the low 12 bits) followed by four line strings. No front/back flag.</summary>
    public static readonly PacketCodec<ServerboundSignUpdatePacket> SignUpdateV1_14 =
        PacketCodec<ServerboundSignUpdatePacket>.Of(
            static (ref PacketWriter w, ServerboundSignUpdatePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Pos, BlockPosLayout.Packed114);
                WriteSignLines(ref w, p);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos pos = r.ReadBlockPos(BlockPosLayout.Packed114);
                return new ServerboundSignUpdatePacket(
                    pos, IsFrontText: true,
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength),
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength));
            });

    /// <summary>Sign update (1.20+): 1.14 block position, a front/back boolean, then four line strings.</summary>
    public static readonly PacketCodec<ServerboundSignUpdatePacket> SignUpdateV1_20 =
        PacketCodec<ServerboundSignUpdatePacket>.Of(
            static (ref PacketWriter w, ServerboundSignUpdatePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Pos, BlockPosLayout.Packed114);
                w.WriteBool(p.IsFrontText);
                WriteSignLines(ref w, p);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos pos = r.ReadBlockPos(BlockPosLayout.Packed114);
                bool isFront = r.ReadBool();
                return new ServerboundSignUpdatePacket(
                    pos, isFront,
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength),
                    r.ReadString(SignLineMaxLength), r.ReadString(SignLineMaxLength));
            });

    /// <summary>Sign update (26.3+): 1.14 block position, four line strings, then the edited side as a <c>SignTextSlot</c> VarInt (back 0, front 1).</summary>
    public static readonly PacketCodec<ServerboundSignUpdatePacket> SignUpdateV26_3 =
        PacketCodec<ServerboundSignUpdatePacket>.Of(
            static (ref PacketWriter w, ServerboundSignUpdatePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Pos, BlockPosLayout.Packed114);
                WriteSignLines(ref w, p);
                w.WriteVarInt(p.IsFrontText ? 1 : 0);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                BlockPos pos = r.ReadBlockPos(BlockPosLayout.Packed114);
                string line1 = r.ReadString(SignLineMaxLength);
                string line2 = r.ReadString(SignLineMaxLength);
                string line3 = r.ReadString(SignLineMaxLength);
                string line4 = r.ReadString(SignLineMaxLength);

                // Vanilla maps an out-of-range slot id to the first constant, which is the back.
                return new ServerboundSignUpdatePacket(pos, IsFrontText: r.ReadVarInt() == 1, line1, line2, line3, line4);
            });

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSignUpdate(PacketBindings bindings)
    {
        // 1.8 carries a block position and four strings, the same framing as 1.9, but each string is component JSON rather than a plain line. 1.9-1.13.2 uses the pre-1.14 block-pos packing; 1.14+ uses the 1.14 packing; 1.20+ adds the front/back text flag; 26.3 moves it behind the lines and types it as a sign text slot id.
        bindings.Packet(UiPackets.Serverbound.SignUpdate)
            .From(JavaProtocols.V1_8, UiMiscCodecs.SignUpdateV1_8)
            .From(JavaProtocols.V1_9, UiMiscCodecs.SignUpdateV1_9)
            .From(JavaProtocols.V1_14, UiMiscCodecs.SignUpdateV1_14)
            .From(JavaProtocols.V1_20, UiMiscCodecs.SignUpdateV1_20)
            .From(JavaProtocols.V26_3, UiMiscCodecs.SignUpdateV26_3);
    }
}
