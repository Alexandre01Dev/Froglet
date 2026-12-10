using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;

namespace Froglet.Js.Web;

/// <summary>What the functions of one module share while they are emitted: the runtime chunks, type tests and definitions they use.</summary>
internal sealed class JsModuleContext(BytecodeModule module, FletHost host, IReadOnlyDictionary<int, TypedFunction> functions)
{
    private readonly Dictionary<string, string> _predicates = new(StringComparer.Ordinal);
    private readonly StringBuilder _predicateDefinitions = new();

    public BytecodeModule Module { get; } = module;

    public FletHost Host { get; } = host;

    public JsTypes Types { get; } = new(module);

    /// <summary>The typed functions emitted, by function id.</summary>
    public IReadOnlyDictionary<int, TypedFunction> Functions { get; } = functions;

    /// <summary>The runtime chunks (froglet-lib.js) the code names.</summary>
    public HashSet<string> Needs { get; } = new(StringComparer.Ordinal);

    public SortedSet<int> Records { get; } = [];

    public SortedSet<int> Enums { get; } = [];

    /// <summary>The definitions of the type tests in use, one constant each.</summary>
    public string PredicateDefinitions => _predicateDefinitions.ToString();

    /// <summary>A runtime helper: the chunk is linked in, its name returned.</summary>
    public string Use(string chunk)
    {
        Needs.Add(chunk);
        return "$" + chunk;
    }

    /// <summary>The constant holding the test of the written type <paramref name="typeName"/>.</summary>
    public string Predicate(string typeName)
    {
        if (_predicates.TryGetValue(typeName, out string? name))
            return name;
        string code = Types.Predicate(typeName, (kind, definition) =>
        {
            if (kind == JsKind.Record)
            {
                Records.Add(definition);
                Needs.Add("R");
            }
            else
            {
                Enums.Add(definition);
                Needs.Add("N");
            }
        });
        if (code.Contains("$J", StringComparison.Ordinal))
            Needs.Add("J");
        if (code.Contains("$F", StringComparison.Ordinal))
            Needs.Add("F");
        name = "$T" + _predicates.Count.ToString(CultureInfo.InvariantCulture);
        _predicates.Add(typeName, name);
        _predicateDefinitions.Append("const ").Append(name).Append('=').Append(code).Append(";\n");
        return name;
    }

    /// <summary>A value checked against the written type: the code of <c>$ck(value, test, code, name)</c>.</summary>
    public string Check(string value, string typeName, string code) =>
        $"{Use("ck")}({value},{Predicate(typeName)},\"{code}\",{JsText.Quote(Types.Display(typeName))})";

    /// <summary>The module globals a closure captures, each through a cell over the global's variable.</summary>
    public SortedSet<int> GlobalCells { get; } = [];

    /// <summary>The functions whose capture-less function value is made once, by id.</summary>
    public SortedSet<int> FunctionValues { get; } = [];

    /// <summary>
    /// The cell of global <paramref name="slot"/> a closure holds (<c>$G3</c>, a getter and setter over <c>g3</c>), so
    /// that the closure reads and writes the module's variable itself, as on the virtual machine.
    /// </summary>
    public string GlobalCell(int slot)
    {
        GlobalCells.Add(slot);
        return "$G" + slot.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The variable caching function <paramref name="id"/>'s value when it captures nothing.</summary>
    public string FunctionValue(int id)
    {
        FunctionValues.Add(id);
        return "$c" + id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The declarations of the global cells and of the cached function values in use.</summary>
    public string CellDeclarations()
    {
        StringBuilder output = new();
        foreach (int slot in GlobalCells)
        {
            string text = slot.ToString(CultureInfo.InvariantCulture);
            output.Append("const $G").Append(text).Append("={get v(){return g").Append(text)
                .Append("},set v(x){g").Append(text).Append("=x}};\n");
        }
        if (FunctionValues.Count > 0)
        {
            output.Append("let ")
                .Append(string.Join(',', FunctionValues.Select(id => "$c" + id.ToString(CultureInfo.InvariantCulture))))
                .Append(";\n");
        }
        return output.ToString();
    }

    public string Record(int id)
    {
        Records.Add(id);
        Needs.Add("R");
        return "R" + id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The classes whose instances the code makes, by id: each gets its definition O&lt;id&gt;.</summary>
    public SortedSet<int> Classes { get; } = [];

    public string Class(int id)
    {
        Classes.Add(id);
        Needs.Add("O");
        return "O" + id.ToString(CultureInfo.InvariantCulture);
    }

    public string Enum(int id)
    {
        Enums.Add(id);
        Needs.Add("N");
        return "N" + id.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>JavaScript literals.</summary>
internal static class JsText
{
    /// <summary>
    /// A JavaScript string literal for <paramref name="text"/>: quotes, backslashes, control characters, line and
    /// paragraph separators and lone surrogates escaped; every other character kept as it is (UTF-8 in the file).
    /// </summary>
    public static string Quote(string text)
    {
        StringBuilder output = new(text.Length + 2);
        output.Append('"');
        for (int index = 0; index < text.Length; index++)
        {
            char c = text[index];
            switch (c)
            {
                case '"': output.Append("\\\""); break;
                case '\\': output.Append("\\\\"); break;
                case '\n': output.Append("\\n"); break;
                case '\r': output.Append("\\r"); break;
                case '\t': output.Append("\\t"); break;
                default:
                    if (c < ' ' || c is '\u2028' or '\u2029' or '\u007f' ||
                        (char.IsHighSurrogate(c) && (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]))) ||
                        (char.IsLowSurrogate(c) && (index == 0 || !char.IsHighSurrogate(text[index - 1]))))
                    {
                        output.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        output.Append(c);
                    }
                    break;
            }
        }
        return output.Append('"').ToString();
    }

    /// <summary>An Int literal: a Number when it is a safe integer, else a BigInt (the module's Int representation).</summary>
    public static string Int(long value) =>
        value is >= -9007199254740991L and <= 9007199254740991L
            ? value.ToString(CultureInfo.InvariantCulture)
            : value.ToString(CultureInfo.InvariantCulture) + "n";

    /// <summary>
    /// A Float literal: the shortest decimal that reads back as the same double (JavaScript reads "1E+21" and "5E-324"
    /// as .NET writes them); NaN and the infinities by name, negative zero as <c>-0</c>. An integral value keeps a
    /// form JavaScript reads as the same number.
    /// </summary>
    public static string Float(double value)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsPositiveInfinity(value))
            return "Infinity";
        if (double.IsNegativeInfinity(value))
            return "-Infinity";
        if (value == 0)
            return double.IsNegative(value) ? "-0" : "0";
        return Froglet.Runtime.FletFloatText.Shortest(value);
    }
}
