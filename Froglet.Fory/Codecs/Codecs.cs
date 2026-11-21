using System.Globalization;
using System.Text;
using System.Text.Json;
using Froglet.Fory.Schema;
using Froglet.Fory.Xlang;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Http;

namespace Froglet.Fory.Codecs;

/// <summary><c>codec: Binary</c> — Apache Fory XLang, with the wire names <c>fory.register</c> set.</summary>
public sealed class BinaryCodec(ForyFletModule fory) : IFletCodec
{
    public string Name => "Binary";

    /// <summary>No media type is registered for Fory; this one says what the bytes are.</summary>
    public string ContentType => "application/vnd.apache.fory.xlang";

    public byte[] Encode(in FletCallContext context, string runtimeType, FletValue value)
    {
        ForySchema schema = CodecSupport.SchemaOf(fory, context);
        ForyWriter writer = new();
        try
        {
            schema.Encode(writer, runtimeType, value);
        }
        catch (Exception exception) when (exception is ForyEncodeException or InvalidOperationException
            or OverflowException)
        {
            throw new FletCodecException(ForyFletModule.EncodeFailed, $"Binary codec: {exception.Message}", false);
        }
        return writer.ToArray();
    }

    public FletValue Decode(in FletCallContext context, string runtimeType, ReadOnlySpan<byte> bytes)
    {
        ForySchema schema = CodecSupport.SchemaOf(fory, context);
        try
        {
            return schema.Decode(bytes, runtimeType, context.Runtime);
        }
        catch (ForyEncodeException exception)
        {
            throw new FletCodecException(ForyFletModule.EncodeFailed, $"Binary codec: {exception.Message}", false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new FletCodecException(ForyFletModule.DecodeFailed, exception.Message, true);
        }
    }
}

/// <summary>
/// <c>codec: Raw</c> — the bytes themselves: a <c>List&lt;UInt8&gt;</c> as is, a <c>String</c> as its UTF-8. No
/// other type has a raw form.
/// </summary>
public sealed class RawCodec : IFletCodec
{
    public string Name => "Raw";

    public string ContentType => "application/octet-stream";

    public byte[] Encode(in FletCallContext context, string runtimeType, FletValue value)
    {
        if (value.Kind == FletValueKind.String)
            return Encoding.UTF8.GetBytes(value.AsString());
        if (value.Kind != FletValueKind.List)
            throw new FletCodecException(ForyFletModule.EncodeFailed,
                $"Raw codec: only a List<UInt8> or a String has a raw form, not {ForyTypeText.Display(runtimeType)}.",
                false);
        FletList list = value.AsList();
        byte[] bytes = new byte[list.Count];
        try
        {
            ForyBytes.CopyToBytes(list, bytes);
        }
        catch (ForyEncodeException exception)
        {
            throw new FletCodecException(ForyFletModule.EncodeFailed, $"Raw codec: {exception.Message}", false);
        }
        return bytes;
    }

    public FletValue Decode(in FletCallContext context, string runtimeType, ReadOnlySpan<byte> bytes)
    {
        string visible = ForyTypeText.Display(runtimeType);
        switch (visible)
        {
        case "String" or "String?":
            try
            {
                return FletValue.FromString(new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes));
            }
            catch (DecoderFallbackException)
            {
                throw new FletCodecException(ForyFletModule.DecodeFailed, "Raw codec: the bytes are not valid UTF-8.", true);
            }
        case "List<UInt8>" or "List<Byte>" or "List<Int>" or "List" or "Any" or "Any?":
            return ForyFletModule.ToByteList(CodecSupport.RuntimeOf(context), bytes);
        default:
            throw new FletCodecException(ForyFletModule.EncodeFailed,
                $"Raw codec: decode into List<UInt8> or String, not {visible}.", false);
        }
    }
}

/// <summary>
/// <c>codec: Json</c> — the JSON the HTTP module already writes (<c>response.json</c>), and its typed inverse: a
/// decoder that follows the same plans the Binary codec uses, so <c>codec.fromBytes&lt;Point&gt;("Json", bytes)</c>
/// builds a real <c>Point</c> or reports which property is wrong.
/// </summary>
public sealed class JsonCodec(ForyFletModule fory) : IFletCodec
{
    private const int MaxDepth = 64;

    public string Name => "Json";

    public string ContentType => "application/json";

    public byte[] Encode(in FletCallContext context, string runtimeType, FletValue value)
    {
        if (!HttpJson.TryEncode(value, out byte[] json, out string error))
            throw new FletCodecException(ForyFletModule.EncodeFailed, $"Json codec: {error}", false);
        return json;
    }

    public FletValue Decode(in FletCallContext context, string runtimeType, ReadOnlySpan<byte> bytes)
    {
        ForySchema schema = CodecSupport.SchemaOf(fory, context);
        ForySlot slot;
        try
        {
            slot = schema.Resolve(runtimeType);
        }
        catch (ForyEncodeException exception)
        {
            throw new FletCodecException(ForyFletModule.EncodeFailed, $"Json codec: {exception.Message}", false);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes.ToArray(),
                new JsonDocumentOptions { MaxDepth = MaxDepth, AllowTrailingCommas = false });
            return new JsonReader(CodecSupport.RuntimeOf(context)).Read(document.RootElement, slot, "$");
        }
        catch (JsonException exception)
        {
            throw new FletCodecException(ForyFletModule.DecodeFailed, $"Invalid JSON: {exception.Message}", true);
        }
        catch (JsonShapeException exception)
        {
            throw new FletCodecException(ForyFletModule.DecodeFailed, exception.Message, true);
        }
    }

    private sealed class JsonShapeException(string message) : Exception(message);

    private sealed class JsonReader(IFletObjectRuntime runtime)
    {
        public FletValue Read(JsonElement element, ForySlot slot, string path)
        {
            if (element.ValueKind == JsonValueKind.Null)
            {
                if (slot.Nullable)
                    return FletValue.Null;
                throw Shape(path, $"null where a {slot.Type.FletName} is required");
            }

            switch (slot.Type)
            {
            case ForyAny:
                return ReadAny(element, path);
            case ForyScalar scalar:
                return ReadScalar(element, scalar, path);
            case ForyString:
                return element.ValueKind == JsonValueKind.String
                    ? FletValue.FromString(element.GetString()!)
                    : throw Shape(path, "expected a string");
            case ForyDuration:
                return element.ValueKind == JsonValueKind.Number
                    ? FletValue.FromFloat(element.GetDouble())
                    : throw Shape(path, "expected a Duration in seconds");
            case ForyBinary:
                return ReadArray(element, new ForySlot(ForyScalar.UInt8, false), path, isSet: false, integers: true);
            case ForyArray array:
                return ReadArray(element, new ForySlot(array.Element, false), path, isSet: false,
                    integers: array.Element.IsInteger);
            case ForyList list:
                return ReadArray(element, list.Element, path, list.IsSet, integers: false);
            case ForyMap map:
                return ReadMap(element, map, path);
            case ForyStruct record:
                return ReadRecord(element, record, path);
            case ForyEnum plain:
                return ReadPlainEnum(element, plain, path);
            case ForyUnion union:
                return ReadUnion(element, union, path);
            default:
                throw Shape(path, $"{slot.Type.FletName} has no JSON form");
            }
        }

        private FletValue ReadAny(JsonElement element, string path)
        {
            switch (element.ValueKind)
            {
            case JsonValueKind.True:
                return FletValue.True;
            case JsonValueKind.False:
                return FletValue.False;
            case JsonValueKind.String:
                return FletValue.FromString(element.GetString()!);
            case JsonValueKind.Number:
                return element.TryGetInt64(out long integer)
                    ? FletValue.FromInteger(integer)
                    : FletValue.FromFloat(element.GetDouble());
            case JsonValueKind.Array:
                return ReadArray(element, new ForySlot(ForyAny.Instance, true), path, isSet: false, integers: false);
            case JsonValueKind.Object:
            {
                FletValue result = runtime.CreateDefaultMap();
                FletMap map = result.AsMap();
                foreach (JsonProperty property in element.EnumerateObject())
                    map.Set(FletValue.FromString(property.Name), ReadAny(property.Value, path + "." + property.Name));
                return result;
            }
            default:
                return FletValue.Null;
            }
        }

        private static FletValue ReadScalar(JsonElement element, ForyScalar scalar, string path)
        {
            if (scalar.Kind == ForyScalarKind.Bool)
            {
                return element.ValueKind switch
                {
                    JsonValueKind.True => FletValue.True,
                    JsonValueKind.False => FletValue.False,
                    _ => throw Shape(path, "expected true or false")
                };
            }
            if (element.ValueKind != JsonValueKind.Number)
                throw Shape(path, $"expected a number for {scalar.FletName}");
            if (scalar.IsFloat)
                return FletValue.FromFloat(scalar.Kind == ForyScalarKind.Float32
                    ? (float)element.GetDouble()
                    : element.GetDouble());
            if (!element.TryGetInt64(out long value))
                throw Shape(path, $"{element.GetRawText()} is not an integer that fits in {scalar.FletName}");
            bool fits = scalar.Kind switch
            {
                ForyScalarKind.Int8 => value is >= sbyte.MinValue and <= sbyte.MaxValue,
                ForyScalarKind.Int16 => value is >= short.MinValue and <= short.MaxValue,
                ForyScalarKind.Int32 => value is >= int.MinValue and <= int.MaxValue,
                ForyScalarKind.UInt8 => value is >= 0 and <= byte.MaxValue,
                ForyScalarKind.UInt16 => value is >= 0 and <= ushort.MaxValue,
                ForyScalarKind.UInt32 => value is >= 0 and <= uint.MaxValue,
                ForyScalarKind.UInt64 => value >= 0,
                _ => true
            };
            return fits ? FletValue.FromInteger(value) : throw Shape(path, $"{value} does not fit in {scalar.FletName}");
        }

        private FletValue ReadArray(JsonElement element, ForySlot item, string path, bool isSet, bool integers)
        {
            if (element.ValueKind != JsonValueKind.Array)
                throw Shape(path, "expected an array");
            int count = element.GetArrayLength();
            if (integers)
            {
                long[] values = new long[count];
                int index = 0;
                foreach (JsonElement entry in element.EnumerateArray())
                {
                    values[index] = Read(entry, item, $"{path}[{index}]").AsInteger();
                    index++;
                }
                return runtime.AdoptIntegerList(values);
            }

            FletValue[] items = new FletValue[count];
            int position = 0;
            foreach (JsonElement entry in element.EnumerateArray())
            {
                items[position] = Read(entry, item, $"{path}[{position}]");
                position++;
            }
            if (!isSet)
                return runtime.AdoptList(items);
            FletValue set = runtime.CreateEmptyCollection(FletValueKind.Set);
            foreach (FletValue value in items)
                set.AsSet().Add(value);
            return set;
        }

        private FletValue ReadMap(JsonElement element, ForyMap map, string path)
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw Shape(path, "expected an object");
            FletValue result = runtime.CreateDefaultMap();
            FletMap entries = result.AsMap();
            foreach (JsonProperty property in element.EnumerateObject())
            {
                FletValue key = map.Key.Type switch
                {
                    ForyString or ForyAny => FletValue.FromString(property.Name),
                    ForyScalar { IsInteger: true } => long.TryParse(property.Name, NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out long number)
                        ? FletValue.FromInteger(number)
                        : throw Shape(path, $"the key \"{property.Name}\" is not an integer"),
                    ForyEnum plain => VariantNamed(plain, property.Name, path),
                    _ => throw Shape(path, $"JSON object keys cannot be read as {map.Key.Type.FletName}")
                };
                entries.Set(key, Read(property.Value, map.Value, $"{path}.{property.Name}"));
            }
            return result;
        }

        private FletValue ReadRecord(JsonElement element, ForyStruct record, string path)
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw Shape(path, $"expected a {record.FletName} object");
            FletValue[] fields = new FletValue[record.Definition.Fields.Count];
            foreach (ForyField field in record.Fields)
            {
                fields[field.Index] = element.TryGetProperty(field.Name, out JsonElement property)
                    ? Read(property, field.Slot, $"{path}.{field.Name}")
                    : field.Slot.Nullable
                        ? FletValue.Null
                        : throw Shape(path, $"{record.FletName} needs the property \"{field.Name}\"");
            }
            return FletValue.FromRecordOwning(record.Definition, fields);
        }

        private static FletValue ReadPlainEnum(JsonElement element, ForyEnum plain, string path) =>
            element.ValueKind == JsonValueKind.String
                ? VariantNamed(plain, element.GetString()!, path)
                : throw Shape(path, $"expected a {plain.FletName} variant name");

        private static FletValue VariantNamed(ForyEnum plain, string name, string path)
        {
            foreach (var variant in plain.Definition.Variants)
            {
                if (variant.Name == name)
                    return FletValue.FromEnumOwning(plain.Definition.Name, name, []);
            }
            throw Shape(path, $"{plain.FletName} has no variant \"{name}\"");
        }

        private FletValue ReadUnion(JsonElement element, ForyUnion union, string path)
        {
            string name;
            JsonElement payload = default;
            if (element.ValueKind == JsonValueKind.String)
            {
                name = element.GetString()!;
            }
            else if (element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Count() == 1)
            {
                JsonProperty only = element.EnumerateObject().First();
                name = only.Name;
                payload = only.Value;
            }
            else
            {
                throw Shape(path, $"expected a {union.FletName} as a variant name or {{\"Variant\": payload}}");
            }

            for (int variant = 0; variant < union.Definition.Variants.Count; variant++)
            {
                if (union.Definition.Variants[variant].Name != name)
                    continue;
                ForySlot[] slots = union.Payloads[variant];
                string where = $"{path}.{name}";
                if (slots.Length == 0)
                {
                    if (payload.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
                        throw Shape(where, $"{name} carries no payload");
                    return FletValue.FromEnumOwning(union.Definition.Name, name, []);
                }
                if (payload.ValueKind == JsonValueKind.Undefined)
                    throw Shape(where, $"{name} needs its payload");
                if (slots.Length == 1)
                    return FletValue.FromEnumOwning(union.Definition.Name, name, [Read(payload, slots[0], where)]);
                if (payload.ValueKind != JsonValueKind.Array || payload.GetArrayLength() != slots.Length)
                    throw Shape(where, $"{name} needs an array of {slots.Length} values");
                FletValue[] values = new FletValue[slots.Length];
                int index = 0;
                foreach (JsonElement entry in payload.EnumerateArray())
                {
                    values[index] = Read(entry, slots[index], $"{where}[{index}]");
                    index++;
                }
                return FletValue.FromEnumOwning(union.Definition.Name, name, values);
            }
            throw Shape(path, $"{union.FletName} has no variant \"{name}\"");
        }

        private static JsonShapeException Shape(string path, string message) => new($"JSON at {path}: {message}.");
    }
}

internal static class CodecSupport
{
    public static ForySchema SchemaOf(ForyFletModule fory, in FletCallContext context) =>
        context.Runtime is { } runtime
            ? fory.SchemaFor(runtime.Module)
            : throw new FletCodecException(ForyFletModule.EncodeFailed,
                "Codecs need the running program's definitions; this host called one outside a Froglet runtime.", false);

    public static IFletObjectRuntime RuntimeOf(in FletCallContext context) =>
        context.Runtime ?? throw new FletCodecException(ForyFletModule.EncodeFailed,
            "Codecs need a Froglet runtime to build values.", false);
}
