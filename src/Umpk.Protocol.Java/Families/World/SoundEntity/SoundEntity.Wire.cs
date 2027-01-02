using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.WorldCodecShared;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldEffectCodecs
{
    /// <summary>1.14 to 1.18.2: plain sound id, source enum, VarInt entity id, volume and pitch.</summary>
    public static readonly PacketCodec<ClientboundSoundEntityPacket> SoundEntityV1_14 =
        PacketCodec<ClientboundSoundEntityPacket>.Of(
            static (ref PacketWriter w, ClientboundSoundEntityPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.Sound.SoundId);
                w.WriteVarInt(p.Source);
                w.WriteVarInt(p.EntityId);
                w.WriteFloat(p.Volume);
                w.WriteFloat(p.Pitch);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundSoundEntityPacket(
                new SoundEventHolder(r.ReadVarInt(), InlineName: null, FixedRange: null), r.ReadVarInt(), r.ReadVarInt(), r.ReadFloat(), r.ReadFloat(), Seed: 0L));

    /// <summary>1.19 to 1.19.2: the earlier form and a seed.</summary>
    internal static readonly PacketCodec<ClientboundSoundEntityPacket> SoundEntityV1_19 =
        PacketCodec<ClientboundSoundEntityPacket>.Of(
            static (ref PacketWriter w, ClientboundSoundEntityPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.Sound.SoundId);
                w.WriteVarInt(p.Source);
                w.WriteVarInt(p.EntityId);
                w.WriteFloat(p.Volume);
                w.WriteFloat(p.Pitch);
                w.WriteLong(p.Seed);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundSoundEntityPacket(
                new SoundEventHolder(r.ReadVarInt(), InlineName: null, FixedRange: null), r.ReadVarInt(), r.ReadVarInt(), r.ReadFloat(), r.ReadFloat(), r.ReadLong()));

    /// <summary>1.19.3+: holder-or-inline sound, source enum, VarInt entity id, volume, pitch, seed.</summary>
    internal static readonly PacketCodec<ClientboundSoundEntityPacket> SoundEntityV1_19_3 =
        PacketCodec<ClientboundSoundEntityPacket>.Of(
            static (ref PacketWriter w, ClientboundSoundEntityPacket p, PacketCodecContext _) =>
            {
                SoundCodec.WriteHolder(ref w, p.Sound);
                w.WriteVarInt(p.Source);
                w.WriteVarInt(p.EntityId);
                w.WriteFloat(p.Volume);
                w.WriteFloat(p.Pitch);
                w.WriteLong(p.Seed);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundSoundEntityPacket(
                SoundCodec.ReadHolder(ref r), r.ReadVarInt(), r.ReadVarInt(), r.ReadFloat(), r.ReadFloat(), r.ReadLong()));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSoundEntity(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.SoundEntity)
            .From(JavaEras.Palettes, WorldEffectCodecs.SoundEntityV1_14)
            .From(JavaProtocols.V1_19, WorldEffectCodecs.SoundEntityV1_19)
            .From(JavaProtocols.V1_19_3, WorldEffectCodecs.SoundEntityV1_19_3);
    }
}
