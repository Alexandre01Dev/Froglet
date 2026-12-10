using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Js.Web;

/// <summary>What the web backend knows of a value's type when it emits an operation on it.</summary>
internal enum JsKind
{
    /// <summary>Anything, or null: decided at run time.</summary>
    Unknown,
    Int,
    /// <summary>A Float the lowering proves: a raw JavaScript number (elsewhere a Float is a boxed $F).</summary>
    Float,
    String,
    Bool,
    Null,
    List,
    Map,
    Record,
    Enum,
    /// <summary>An instance of a class (Definition: the class's id): a $O, compared by identity.</summary>
    Object
}

/// <summary>
/// The static types the typed lowering proves (the C backend's, <see cref="IlValueType"/>), as the web backend uses
/// them, and the JavaScript tests of written Froglet types (CheckType, TypeIs, CastType, argument contracts).
/// </summary>
internal sealed class JsTypes(BytecodeModule module)
{
    /// <summary>The kind of a value the lowering typed <paramref name="type"/>; the sized numbers are refused.</summary>
    public (JsKind Kind, int Definition) KindOf(IlValueType type)
    {
        if (type.IsReference)
            return (JsKind.Unknown, -1);
        if (type.IsNumeric)
        {
            return type.NumericType!.CanonicalName switch
            {
                FletTypeFacts.Int or FletTypeFacts.Int64 => (JsKind.Int, -1),
                FletTypeFacts.Float or "Float64" => (JsKind.Float, -1),
                _ => throw new JsUnsupportedException("FLETJS003",
                    $"{type.NumericType.CanonicalName} values are not in the web build yet: only Int and Float numbers are.")
            };
        }
        if (type.IsString)
            return (JsKind.String, -1);
        if (type.IsBoolean)
            return (JsKind.Bool, -1);
        if (type.IsNull)
            return (JsKind.Null, -1);
        if (type.IsDynamic)
            return KindOfName(type.DynamicTypeName ?? FletTypeFacts.Any);
        return (JsKind.Unknown, -1);
    }

    /// <summary>The kind every value of the written type <paramref name="name"/> has (nullable types: Unknown).</summary>
    public (JsKind Kind, int Definition) KindOfName(string name)
    {
        if (name.EndsWith('?'))
            return (JsKind.Unknown, -1);
        if (name is FletTypeFacts.Int or FletTypeFacts.Int64)
            return (JsKind.Int, -1);
        if (name is FletTypeFacts.String)
            return (JsKind.String, -1);
        if (name is FletTypeFacts.Bool)
            return (JsKind.Bool, -1);
        if (name is FletTypeFacts.Null or FletTypeFacts.Void)
            return (JsKind.Null, -1);
        if (name is FletTypeFacts.Float or "Float64" or FletTypeFacts.Duration or FletTypeFacts.Angle)
            return (JsKind.Float, -1);
        if (FletTypeFacts.TryGetNumericType(name, out _))
            throw new JsUnsupportedException("FLETJS003", $"{name} values are not in the web build yet: only Int and Float numbers are.");
        if (FletTypeFacts.IsListType(name) || FletTypeFacts.IsReadOnlyListType(name))
            return (JsKind.List, -1);
        if (FletTypeFacts.IsMapType(name) || FletTypeFacts.IsReadOnlyMapType(name))
            return (JsKind.Map, -1);
        if (module.TryGetRecordDefinition(name, out FletRecordDefinition? record))
            return (JsKind.Record, record!.Id);
        for (int index = 0; index < module.Enums.Count; index++)
        {
            if (module.Enums[index].Name == name)
                return (JsKind.Enum, index);
        }
        if (ClassNamed(name) is { IsInterface: false } definition)
            return (JsKind.Object, definition.Id);
        return (JsKind.Unknown, -1);
    }

    /// <summary>The class or interface declared with the name <paramref name="name"/>, or null.</summary>
    public FletClass? ClassNamed(string name)
    {
        foreach (FletClass definition in module.Classes)
        {
            if (string.Equals(definition.Name, name, StringComparison.Ordinal))
                return definition;
        }
        return null;
    }

    /// <summary>Whether <paramref name="name"/> names a class or an interface some class of the module implements.</summary>
    public bool IsObjectTypeName(string name)
    {
        foreach (FletClass definition in module.Classes)
        {
            if (definition.IsAssignableTo(name))
                return true;
        }
        return false;
    }

    /// <summary>Whether a value of static type <paramref name="type"/> always passes the test of <paramref name="name"/>.</summary>
    public bool Satisfies(IlValueType type, string name)
    {
        string inner = name.EndsWith('?') ? name[..^1] : name;
        if (inner is FletTypeFacts.Any && name.EndsWith('?'))
            return true;
        (JsKind kind, int definition) = KindOf(type);
        if (kind == JsKind.Null)
            return name.EndsWith('?') || inner is FletTypeFacts.Null or FletTypeFacts.Void;
        if (kind == JsKind.Unknown)
            return false;
        if (inner is FletTypeFacts.Any)
            return true;
        // An instance passes the test of its class, of a base class and of an interface it implements.
        if (kind == JsKind.Object)
            return module.Classes[definition].IsAssignableTo(inner);
        if (inner is FletTypeFacts.Number)
            return kind is JsKind.Int or JsKind.Float;
        (JsKind expected, int expectedDefinition) = KindOfName(inner);
        return expected == kind && expectedDefinition == definition &&
            // A List<Int> contract keeps only the collection's kind at run time, as the virtual machine's does.
            expected != JsKind.Unknown;
    }

    /// <summary>
    /// The JavaScript test, a function of <c>v</c>, of the written type <paramref name="name"/>; definitions it names
    /// are reported through <paramref name="useDefinition"/>. Types the web build has no values of are refused.
    /// </summary>
    public string Predicate(string name, Action<JsKind, int> useDefinition)
    {
        if (name.EndsWith('?'))
        {
            string inner = name[..^1];
            return inner == FletTypeFacts.Any ? "v=>true" : $"v=>v===null||({Predicate(inner, useDefinition)[3..]})";
        }
        switch (name)
        {
            case FletTypeFacts.Any:
                return "v=>v!==null";
            case FletTypeFacts.Int or FletTypeFacts.Int64:
                return "v=>typeof v==\"number\"||typeof v==\"bigint\"";
            // An Int is a Float at run time (3 is Float), as on the virtual machine; a raw Float is a number too.
            case FletTypeFacts.Number or FletTypeFacts.Float or "Float64" or FletTypeFacts.Duration or FletTypeFacts.Angle:
                return "v=>typeof v==\"number\"||typeof v==\"bigint\"||v instanceof $F";
            case FletTypeFacts.String:
                return "v=>typeof v==\"string\"";
            case FletTypeFacts.Bool:
                return "v=>typeof v==\"boolean\"";
            case FletTypeFacts.Null or FletTypeFacts.Void:
                return "v=>v===null";
            // std.dom's handles are the browser's own objects, std.json's values the fj chunk's $J.
            case "Element":
                return "v=>v instanceof Element";
            case "Text":
                return "v=>v instanceof Text";
            case "DocumentFragment":
                return "v=>v instanceof DocumentFragment";
            case "Node":
                return "v=>v instanceof Node";
            // (dataset is its element on the web: froglet-lib.js's dget, dset…)
            case "DOMStringMap":
                return "v=>v instanceof Element";
            case "Document":
                return "v=>v instanceof Document";
            case "Event":
                return "v=>v instanceof Event";
            case "DOMTokenList":
                return "v=>v instanceof DOMTokenList";
            case "DOMRect":
                return "v=>v!=null&&typeof v.left==\"number\"&&typeof v.width==\"number\"";
            case "CSSStyleDeclaration":
                return "v=>v instanceof CSSStyleDeclaration";
            case "Window":
                return "v=>v===window";
            case "Console":
                return "v=>v===console";
            case "History":
                return "v=>v===history";
            case "Location":
                return "v=>v===location";
            case "Json":
                return "v=>v instanceof $J";
        }
        if (FletTypeFacts.IsFunctionType(name))
            return "v=>typeof v==\"function\"";
        (JsKind kind, int definition) = KindOfName(name);
        switch (kind)
        {
            case JsKind.List:
                return "v=>Array.isArray(v)";
            case JsKind.Map:
                return "v=>v instanceof Map";
            case JsKind.Record:
                useDefinition(JsKind.Record, definition);
                return $"v=>v instanceof $R&&v.d===R{definition}";
            case JsKind.Enum:
                useDefinition(JsKind.Enum, definition);
                return $"v=>v instanceof $N&&v.d===N{definition}";
            case JsKind.Object:
                return ObjectPredicate(name);
            default:
                if (IsObjectTypeName(name))
                    return ObjectPredicate(name);
                throw new JsUnsupportedException("FLETJS006",
                    $"A run-time check of the type '{Display(name)}' is not in the web build yet.");
        }
    }

    /// <summary>
    /// The test of a class or interface type: an instance ($O, whose class definition c lists in c.a the names it is
    /// assignable to, its own, its base classes' and its interfaces').
    /// </summary>
    private static string ObjectPredicate(string name) =>
        $"v=>v!==null&&typeof v==\"object\"&&v.c!==undefined&&v.c.a.has({JsText.Quote(name)})";

    /// <summary>A type's name as messages show it (a record's runtime key is shown by its name).</summary>
    public string Display(string name) => module.GetDisplayTypeName(name);
}

/// <summary>A construct the web backend refuses, with its diagnostic code.</summary>
internal sealed class JsUnsupportedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>The instruction it was found at, when known.</summary>
    public Instruction? Instruction { get; set; }
}
