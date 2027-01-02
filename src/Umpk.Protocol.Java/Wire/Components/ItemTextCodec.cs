using System.Buffers;
using System.Runtime.CompilerServices;
using Umpk.Nbt;
using Umpk.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>Reads, writes and hashes the text inside item components.</summary>
/// <remarks>The text model has no member for some native values, such as <c>shadow_color</c>, an <c>object</c> content or a numeric <c>with</c> argument. A received text that the model cannot rebuild byte for byte therefore keeps its received NBT. That NBT is used as long as the model still encodes to what it encoded to on receipt, so an edited text always follows the model.</remarks>
internal static class ItemTextCodec
{
    private static readonly ConditionalWeakTable<Component, ReceivedText> Received = new();

    public static Component Read(ref PacketReader reader, ComponentWireEra era)
    {
        PacketReader original = reader;
        NbtTag tag = reader.ReadNbt(ItemCodecPrimitives.NetworkNbt);
        Component text = ComponentNbt.From(tag, era);
        if (tag is NbtString)
            return text;

        ReadOnlySpan<byte> raw = original.ReadBytes(reader.Position - original.Position);
        byte[] canonical = Canonical(text, era);
        if (!raw.SequenceEqual(canonical))
            Received.AddOrUpdate(text, new ReceivedText(era, raw.ToArray(), canonical, tag));

        return text;
    }

    public static void Write(ref PacketWriter writer, Component text, ComponentWireEra era)
    {
        if (TryGetReceived(text, era, out ReceivedText? received))
            writer.WriteBytes(received.Raw);
        else
            ItemCodecPrimitives.WriteNetworkComponent(ref writer, text, era);
    }

    /// <summary>Hashes the text's data form.</summary>
    public static int Hash(in HashOps ops, Component text, ComponentWireEra era)
    {
        // A list is shorthand for its first element with the rest as siblings. Vanilla writes the long form, which is what the model encodes to.
        NbtTag tag = TryGetReceived(text, era, out ReceivedText? received) && received.Tag is not NbtList
            ? received.Tag
            : ComponentNbt.To(text, era);
        return PersistentNbtHash.Hash(ops, tag);
    }

    private static bool TryGetReceived(Component text, ComponentWireEra era, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ReceivedText? received) =>
        Received.TryGetValue(text, out received)
        && received.Era == era
        && Canonical(text, era).AsSpan().SequenceEqual(received.Canonical);

    private static byte[] Canonical(Component text, ComponentWireEra era)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(output);
        ItemCodecPrimitives.WriteNetworkComponent(ref writer, text, era);
        return output.WrittenSpan.ToArray();
    }

    private sealed record ReceivedText(ComponentWireEra Era, byte[] Raw, byte[] Canonical, NbtTag Tag);
}
