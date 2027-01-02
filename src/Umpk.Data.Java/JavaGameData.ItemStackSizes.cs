using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Data.Java;

public static partial class JavaGameData
{
    /// <summary>Expands a packed stack-size table (see <c>Emitter.InternItemStackSizes</c> for the layout) into one default maximum stack size per item network id.</summary>
    internal static int[] ReadItemStackSizes(ReadOnlySpan<byte> table, int itemCount)
    {
        var reader = new PacketReader(table);
        if (reader.ReadVarInt() != 1)
            throw new ProtocolViolationException("Unsupported generated item stack-size table schema.");

        int[] sizes = new int[itemCount];
        int next = 0;
        for (int runs = reader.ReadVarInt(); runs > 0; runs--)
        {
            int length = reader.ReadVarInt();
            int size = reader.ReadVarInt();
            if (length < 1 || length > itemCount - next || size < 1)
                throw new ProtocolViolationException("Invalid generated item stack-size run.");

            sizes.AsSpan(next, length).Fill(size);
            next += length;
        }

        if (next != itemCount || reader.Remaining != 0)
            throw new ProtocolViolationException("The generated item stack-size table does not cover the item table.");

        return sizes;
    }
}
