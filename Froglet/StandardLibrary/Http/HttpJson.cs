using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Http;

/// <summary>
/// Writes a Froglet value as JSON: <c>Map</c> as an object, <c>List</c> as an array, a record as an object of its
/// fields, and scalars as themselves. Escaping is done here, so a script never assembles JSON text by hand.
/// </summary>
internal static class HttpJson
{
    private const int MaxDepth = 64;

    // Every script is free to write any text, accents included; '<', '>', '&' and quotes stay escaped so the
    // document stays inert if a browser is ever tricked into reading it as HTML.
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Indented = false
    };

    public static bool TryEncode(FletValue value, out byte[] json, out string error)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, WriterOptions))
        {
            if (!TryWrite(writer, value, 0, out error))
            {
                json = [];
                return false;
            }
        }

        json = buffer.ToArray();
        return true;
    }

    private static bool TryWrite(Utf8JsonWriter writer, FletValue value, int depth, out string error)
    {
        error = string.Empty;
        if (depth > MaxDepth)
        {
            error = $"JSON values nest at most {MaxDepth} levels deep.";
            return false;
        }

        switch (value.Kind)
        {
        case FletValueKind.Null:
            writer.WriteNullValue();
            return true;
        case FletValueKind.Bool:
            writer.WriteBooleanValue(value.AsBoolean());
            return true;
        case FletValueKind.Integer:
            writer.WriteNumberValue(value.AsInteger());
            return true;
        case FletValueKind.Float:
            double number = value.AsFloat();
            if (!double.IsFinite(number))
            {
                error = "JSON cannot represent NaN or infinity.";
                return false;
            }
            writer.WriteNumberValue(number);
            return true;
        case FletValueKind.String:
            writer.WriteStringValue(value.AsString());
            return true;
        case FletValueKind.Enum when value.AsEnum().Payload.Count == 0:
            writer.WriteStringValue(value.AsEnum().VariantName);
            return true;
        case FletValueKind.List:
            writer.WriteStartArray();
            foreach (FletValue item in value.AsList())
            {
                if (!TryWrite(writer, item, depth + 1, out error))
                    return false;
            }
            writer.WriteEndArray();
            return true;
        case FletValueKind.Map:
            writer.WriteStartObject();
            foreach (KeyValuePair<FletValue, FletValue> entry in value.AsMap().Entries)
            {
                writer.WritePropertyName(entry.Key.Kind == FletValueKind.String
                    ? entry.Key.AsString()
                    : entry.Key.ToDisplayString());
                if (!TryWrite(writer, entry.Value, depth + 1, out error))
                    return false;
            }
            writer.WriteEndObject();
            return true;
        case FletValueKind.Record:
            FletRecordValue record = value.AsRecord();
            writer.WriteStartObject();
            for (int index = 0; index < record.Count; index++)
            {
                writer.WritePropertyName(record.Definition.Fields[index].Name);
                if (!TryWrite(writer, record.GetField(index), depth + 1, out error))
                    return false;
            }
            writer.WriteEndObject();
            return true;
        default:
            error = $"A {FletTypeFacts.GetTypeName(value)} value has no JSON form; use a Map, a List, a record or a scalar.";
            return false;
        }
    }
}
