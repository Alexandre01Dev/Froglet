using System.Text;
using System.Text.Json;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Dom;

/// <summary>One member of std.json: the flat native it is, its C function natively and its JavaScript on the web.</summary>
public sealed record JsonMember(string Type, string Name, DomMemberKind Kind, string Return, DomParameter[] Parameters,
    string CFunction, string Js, string Summary)
{
    /// <summary>The flat native the compiler calls (see <see cref="DomMember.FlatName"/>).</summary>
    public string FlatName => Kind switch
    {
        DomMemberKind.Function => Name,
        _ => "$" + Type + "." + Name
    };
}

/// <summary>
/// <c>std.json</c>: JSON text read into a <c>Json</c> value a program walks (<c>get</c>, <c>at</c>, <c>text</c>,
/// <c>int</c>…), and Froglet text written as a JSON string (<c>quote</c>), so that a page receives model objects as
/// JavaScript does with <c>JSON.parse</c> (Docs/froglet/dom.md). Bounded: 32 MiB of text, 256 levels, a million
/// values; past a bound <c>parse</c> fails (FLET3303), it never answers part of a document.
/// </summary>
/// <remarks>
/// Natively a <c>Json</c> is a handle into the document the runtime parsed, valid until the call from the host
/// that parsed it returns (a handle kept longer fails with FLET3302); keep what you need as Froglet values. On the
/// web and on the virtual machine it is an object that lives as long as it is referenced.
/// </remarks>
public sealed class StandardJsonModule : IFletModule
{
    /// <summary>The module's name: <c>include std.json as json;</c>.</summary>
    public const string ModuleName = "std.json";

    /// <summary>The largest text <c>parse</c> reads, in UTF-8 bytes.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>The deepest nesting <c>parse</c> reads.</summary>
    public const int MaxDepth = 256;

    /// <summary>The most values one document may hold.</summary>
    public const int MaxValues = 1_000_000;

    /// <summary>A native Json value read after the host call that parsed it returned.</summary>
    public const string StaleCode = "FLET3302";

    /// <summary>A text that is not JSON, or past a bound.</summary>
    public const string ParseErrorCode = "FLET3303";

    private static DomParameter P(string name, string type) => new(name, type);

    /// <summary>Every member, the source of the module, the C backend's entries and the web build's JavaScript.</summary>
    public static readonly IReadOnlyList<JsonMember> Members =
    [
        new("", "parse", DomMemberKind.Function, "Json", [P("text", "String")], "froglet_json_parse",
            "$fj.parse($1)", "Reads JSON text (FLET3303 when it is not JSON or is past the bounds)."),
        new("", "tryParse", DomMemberKind.Function, "Json?", [P("text", "String")], "froglet_json_try_parse",
            "$fj.tryParse($1)", "Reads JSON text, or null when it is not JSON or is past the bounds (where parse fails with FLET3303)."),
        new("", "quote", DomMemberKind.Function, "String", [P("text", "String")], "froglet_json_quote",
            "JSON.stringify($1)", "The text as a JSON string, quotes included."),
        new("Json", "get", DomMemberKind.Method, "Json?", [P("key", "String")], "froglet_json_get",
            "$fj.get($0,$1)", "An object's member, or null when it has none or is not an object."),
        new("Json", "at", DomMemberKind.Method, "Json?", [P("index", "Int")], "froglet_json_at",
            "$fj.at($0,$1)", "An array's element, or null when out of range or not an array."),
        new("Json", "has", DomMemberKind.Method, "Bool", [P("key", "String")], "froglet_json_has",
            "$fj.has($0,$1)", "Whether an object has the member."),
        new("Json", "keys", DomMemberKind.Method, "List<String>", [], "froglet_json_keys",
            "$fj.keys($0)", "An object's member names, in the text's order; empty for anything else."),
        new("Json", "items", DomMemberKind.Method, "List<Json>", [], "froglet_json_items",
            "$fj.items($0)", "An array's elements; empty for anything else."),
        new("Json", "length", DomMemberKind.Get, "Int", [], "froglet_json_length",
            "$fj.length($0)", "An array's or an object's count, a string's length in UTF-16 units, else 0."),
        new("Json", "text", DomMemberKind.Get, "String", [], "froglet_json_text",
            "$fj.text($0)", "A string's text; a number, true, false or null as JSON writes it; \"\" for an array or an object."),
        new("Json", "int", DomMemberKind.Get, "Int", [], "froglet_json_int",
            "$fj.int($0)", "A number's integer part (0 for anything else, or out of the Int range)."),
        new("Json", "float", DomMemberKind.Get, "Float", [], "froglet_json_float",
            "$fj.float($0)", "A number's value as a Float, the double nearest its text (an infinity past the range); 0 for anything else."),
        new("Json", "bool", DomMemberKind.Get, "Bool", [], "froglet_json_bool",
            "$fj.bool($0)", "Whether the value is true."),
        new("Json", "isNull", DomMemberKind.Get, "Bool", [], "froglet_json_is_null",
            "$fj.kind($0)===0", "Whether the value is null."),
        new("Json", "isString", DomMemberKind.Get, "Bool", [], "froglet_json_is_string",
            "$fj.kind($0)===3", "Whether the value is a string."),
        new("Json", "isNumber", DomMemberKind.Get, "Bool", [], "froglet_json_is_number",
            "$fj.kind($0)===2", "Whether the value is a number."),
        new("Json", "isArray", DomMemberKind.Get, "Bool", [], "froglet_json_is_array",
            "$fj.kind($0)===4", "Whether the value is an array."),
        new("Json", "isObject", DomMemberKind.Get, "Bool", [], "froglet_json_is_object",
            "$fj.kind($0)===5", "Whether the value is an object.")
    ];

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(ModuleName, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeObjectType<JsonElementBox>("Json", "A JSON value read by std.json.parse.");
        RegisterDecode(module);
        RegisterEncode(module);
        foreach (JsonMember member in Members)
        {
            FletNativeParameterInfo[] parameters = member.Parameters
                .Select(parameter => new FletNativeParameterInfo(parameter.Name, parameter.Type)).ToArray();
            FletNativeFunction implementation = Implementation(member);
            switch (member.Kind)
            {
                case DomMemberKind.Function:
                    module.NativeFunction(member.Name, parameters.Length, parameters.Length, implementation, false, true,
                        new FletNativeFunctionInterface(member.Summary, member.Return, parameters));
                    continue;
                case DomMemberKind.Get:
                    module.NativeProperty(member.Type, member.Name, implementation, false, true,
                        new FletNativeMemberInterface(member.Summary, member.Return));
                    break;
                default:
                    module.NativeMethod(member.Type, member.Name, parameters.Length, parameters.Length, implementation,
                        false, true, new FletNativeMemberInterface(member.Summary, member.Return, parameters));
                    break;
            }
            FletNativeParameterInfo[] flat = [new FletNativeParameterInfo("receiver", member.Type), .. parameters];
            module.NativeFunction(member.FlatName, flat.Length, flat.Length, implementation, false, true,
                new FletNativeFunctionInterface(member.Summary, member.Return, flat));
        }
    }

    /// <summary>
    /// <c>decode&lt;T&gt;(text)</c>: declared here for the compiler and the language tools; every call is compiled to the
    /// decoder the compiler writes for <c>T</c> (FletJsonDecodeSynthesis), so this body only answers a call made
    /// without one (FLET3306).
    /// </summary>
    public static void RegisterDecode(FletModuleBuilder module) =>
        module.NativeFunction("decode", 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Failure("FLET3306",
                "json.decode<T> is compiled to a decoder for T; write the type: json.decode<Order>(text)."),
            false, true,
            new FletNativeFunctionInterface(
                "Reads JSON text, or a Json, into a value of type T: records of the same file, List, Map<String, …>, " +
                "optional types, Int, Float, Bool, String, Json. A value of another kind fails, naming where ($.items[2].price).",
                "T", [new FletNativeParameterInfo("text", "Any")], typeParameters: ["T"]));

    /// <summary>
    /// <c>encode&lt;T&gt;(value)</c>: declared here for the compiler and the language tools; every call is compiled to the
    /// encoder the compiler writes for <c>T</c> (FletJsonEncodeSynthesis), so this body only answers a call made
    /// without one (FLET3306).
    /// </summary>
    public static void RegisterEncode(FletModuleBuilder module) =>
        module.NativeFunction("encode", 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Failure("FLET3306",
                "json.encode<T> is compiled to an encoder for T; write the type: json.encode<Order>(order)."),
            false, true,
            new FletNativeFunctionInterface(
                "Writes a value of type T as JSON text, which json.decode<T> reads back: records of the same file, List, " +
                "Map<String, …>, optional types, Int, Float (NaN and the infinities as null), Bool, String, Json. " +
                "Deeper than 256 levels fails (FLET2010).",
                "String", [new FletNativeParameterInfo("value", "T")], typeParameters: ["T"]));

    private static long s_identity = long.MaxValue / 2;

    // Lists made here are not the virtual machine's: their identities count from far above its own.
    private static long NextIdentity() => System.Threading.Interlocked.Increment(ref s_identity);

    /// <summary>A parsed value on the virtual machine.</summary>
    internal sealed class JsonElementBox(JsonElement element)
    {
        public JsonElement Element { get; } = element;
    }

    private static FletNativeFunction Implementation(JsonMember member) => member.Name switch
    {
        "parse" => Parse,
        "tryParse" => TryParse,
        "quote" => (ref FletCallContext _, ReadOnlySpan<FletValue> a) =>
            FletCallResult.Success(FletValue.FromString(Quote(a[0].AsString()))),
        _ => (ref FletCallContext context, ReadOnlySpan<FletValue> a) => Member(ref context, member.Name, a)
    };

    private static FletCallResult Parse(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        string text = arguments[0].AsString();
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
            return FletCallResult.Failure(ParseErrorCode, $"The JSON text is longer than {MaxBytes} bytes.");
        try
        {
            using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
            int count = 0;
            if (!CountValues(document.RootElement, ref count))
                return FletCallResult.Failure(ParseErrorCode, $"The JSON text holds more than {MaxValues} values.");
            return FletCallResult.Success(context.RegisterNativeObject("Json", new JsonElementBox(document.RootElement.Clone())));
        }
        catch (JsonException exception)
        {
            return FletCallResult.Failure(ParseErrorCode, "Not JSON: " + exception.Message);
        }
    }

    // parse, its FLET3303 answered as null; any other failure stays one.
    private static FletCallResult TryParse(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletCallResult result = Parse(ref context, arguments);
        return result.Error?.Code == ParseErrorCode ? FletCallResult.Success(FletValue.Null) : result;
    }

    private static bool CountValues(JsonElement element, ref int count)
    {
        if (++count > MaxValues)
            return false;
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
                if (!CountValues(item, ref count))
                    return false;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
                if (!CountValues(property.Value, ref count))
                    return false;
        }
        return true;
    }

    private static FletCallResult Member(ref FletCallContext context, string name, ReadOnlySpan<FletValue> arguments)
    {
        JsonElement element = context.ResolveNativeObject<JsonElementBox>("Json", arguments[0]).Element;
        FletValue Wrap(JsonElement value, ref FletCallContext c) => c.RegisterNativeObject("Json", new JsonElementBox(value));
        switch (name)
        {
            case "get":
            {
                string key = arguments[1].AsString();
                if (element.ValueKind == JsonValueKind.Object)
                {
                    // The last member of a name wins, as JSON.parse keeps it.
                    JsonElement? found = null;
                    foreach (JsonProperty property in element.EnumerateObject())
                        if (property.NameEquals(key))
                            found = property.Value;
                    if (found is { } value)
                        return FletCallResult.Success(Wrap(value, ref context));
                }
                return FletCallResult.Success(FletValue.Null);
            }
            case "at":
            {
                long index = arguments[1].AsInteger();
                if (element.ValueKind == JsonValueKind.Array && index >= 0 && index < element.GetArrayLength())
                    return FletCallResult.Success(Wrap(element[(int)index], ref context));
                return FletCallResult.Success(FletValue.Null);
            }
            case "has":
            {
                string key = arguments[1].AsString();
                bool has = element.ValueKind == JsonValueKind.Object &&
                    element.EnumerateObject().Any(property => property.NameEquals(key));
                return FletCallResult.Success(FletValue.FromBoolean(has));
            }
            case "keys":
            {
                List<FletValue> keys = [];
                if (element.ValueKind == JsonValueKind.Object)
                {
                    HashSet<string> seen = new(StringComparer.Ordinal);
                    foreach (JsonProperty property in element.EnumerateObject())
                        if (seen.Add(property.Name))
                            keys.Add(FletValue.FromString(property.Name));
                }
                return FletCallResult.Success(FletValue.FromList(new FletList(NextIdentity(), keys)));
            }
            case "items":
            {
                List<FletValue> items = [];
                if (element.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement item in element.EnumerateArray())
                        items.Add(Wrap(item, ref context));
                return FletCallResult.Success(FletValue.FromList(new FletList(NextIdentity(), items)));
            }
            case "length":
                return FletCallResult.Success(FletValue.FromInteger(element.ValueKind switch
                {
                    JsonValueKind.Array => element.GetArrayLength(),
                    JsonValueKind.Object => element.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count(),
                    JsonValueKind.String => element.GetString()!.Length,
                    _ => 0
                }));
            case "text":
                return FletCallResult.Success(FletValue.FromString(element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString()!,
                    JsonValueKind.Number => element.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => "null",
                    _ => ""
                }));
            case "int":
            {
                long value = 0;
                if (element.ValueKind == JsonValueKind.Number)
                {
                    if (!element.TryGetInt64(out value))
                    {
                        double number = element.GetDouble();
                        value = double.IsFinite(number) && Math.Abs(number) < 9.2e18 ? (long)Math.Truncate(number) : 0;
                    }
                }
                return FletCallResult.Success(FletValue.FromInteger(value));
            }
            case "float":
                return FletCallResult.Success(FletValue.FromFloat(element.ValueKind == JsonValueKind.Number
                    ? double.Parse(element.GetRawText(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture)
                    : 0.0));
            case "bool":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.True));
            case "isNull":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.Null));
            case "isString":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.String));
            case "isNumber":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.Number));
            case "isArray":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.Array));
            case "isObject":
                return FletCallResult.Success(FletValue.FromBoolean(element.ValueKind == JsonValueKind.Object));
            default:
                return FletCallResult.Failure("FLET9001", "Unknown std.json member " + name + ".");
        }
    }

    /// <summary>A JSON string literal for <paramref name="text"/>, as JSON.stringify writes one.</summary>
    public static string Quote(string text)
    {
        StringBuilder builder = new(text.Length + 2);
        builder.Append('"');
        for (int index = 0; index < text.Length; index++)
        {
            char c = text[index];
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                {
                    // JSON.stringify writes a lone surrogate as \uXXXX, and a pair as it is.
                    bool lone = char.IsHighSurrogate(c)
                        ? index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])
                        : char.IsLowSurrogate(c) && (index == 0 || !char.IsHighSurrogate(text[index - 1]));
                    if (c < 0x20 || lone)
                        builder.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else
                        builder.Append(c);
                    break;
                }
            }
        }
        return builder.Append('"').ToString();
    }
}
