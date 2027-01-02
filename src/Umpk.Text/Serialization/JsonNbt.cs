using System.Text.Json;
using Umpk.Nbt;

namespace Umpk.Text.Serialization;

/// <summary>Converts the plain JSON values inside a component, such as a player profile, to and from NBT.</summary>
internal static class JsonNbt
{
    public static NbtTag Read(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return new NbtString(reader.GetString()!);

            case JsonTokenType.True:
            case JsonTokenType.False:
                return new NbtByte((sbyte)(reader.TokenType == JsonTokenType.True ? 1 : 0));

            case JsonTokenType.Number:
                if (reader.TryGetInt32(out int number))
                    return new NbtInt(number);

                return reader.TryGetInt64(out long large) ? new NbtLong(large) : new NbtDouble(reader.GetDouble());

            case JsonTokenType.StartArray:
                var list = new NbtList();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    list.Add(Read(ref reader));

                // JSON has one array form. The profile id is the array of ints that vanilla writes as an int array tag.
                return list.Count > 0 && list.All(static tag => tag is NbtInt) ? new NbtIntArray([.. list.Select(static tag => ((NbtInt)tag).Value)]) : list;

            case JsonTokenType.StartObject:
                var compound = new NbtCompound();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string name = reader.GetString()!;
                    reader.Read();
                    compound.Put(name, Read(ref reader));
                }

                return compound;

            default:
                throw new ComponentFormatException($"Unexpected JSON token {reader.TokenType} for a data value");
        }
    }

    public static void Write(Utf8JsonWriter writer, NbtTag tag)
    {
        switch (tag)
        {
            case NbtString text:
                writer.WriteStringValue(text.Value);
                break;

            case NbtFloat or NbtDouble:
                writer.WriteNumberValue(((NbtNumeric)tag).AsDouble);
                break;

            case NbtNumeric number:
                writer.WriteNumberValue(number.AsLong);
                break;

            case NbtIntArray ints:
                writer.WriteStartArray();
                foreach (int value in ints.Value)
                    writer.WriteNumberValue(value);

                writer.WriteEndArray();
                break;

            case NbtList list:
                writer.WriteStartArray();
                foreach (NbtTag item in list)
                    Write(writer, item);

                writer.WriteEndArray();
                break;

            case NbtCompound compound:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, NbtTag> member in compound)
                {
                    writer.WritePropertyName(member.Key);
                    Write(writer, member.Value);
                }

                writer.WriteEndObject();
                break;

            default:
                throw new ComponentFormatException($"An NBT tag of type {tag.Type} has no JSON form in a component");
        }
    }
}
