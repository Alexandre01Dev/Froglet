using System.Text;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// <c>json.decode&lt;T&gt;(text)</c> (std.json): a typed value read from JSON text, or from a <c>Json</c> already
/// parsed. The decoder is ordinary Froglet the compiler writes for the module that asks for one, so that the virtual
/// machine, the typed IL tier, the C backend and the web build all run it without a case of their own.
/// </summary>
/// <remarks>
/// <para>
/// When a module's text holds <c>&lt;alias&gt;.decode&lt;T&gt;(…)</c> with <c>alias</c> the name it includes std.json
/// under, the module is parsed again with the decoders appended to its text: one function per type reached from the
/// <c>T</c>s asked for (<c>__jd_&lt;T&gt;(j: Json?, at: String): T</c>), and per <c>T</c> two entry points,
/// <c>__jdt_&lt;T&gt;(text: String)</c> and <c>__jdj_&lt;T&gt;(j: Json)</c>, which
/// <see cref="BytecodeCompiler"/> calls in place of the native.
/// </para>
/// <para>
/// The types decoded: Int (a number written as an integer that fits 64 bits), Float (any number), Bool, String,
/// Json (the value as it is), <c>List&lt;E&gt;</c> (an array), <c>Map&lt;String, E&gt;</c> (an object), <c>T?</c> (a
/// missing member or null gives null), and the non-generic records the same file declares (an object, every member
/// read by its field's name, a missing one an error unless the field is optional, other members ignored). A value of
/// another kind fails with FLET2010 and a message naming where, from <c>$</c>: <c>json.decode: at $.items[2].price:
/// expected a Float, found a String.</c> The bounds are std.json's: parse refuses a text past 32 MiB, 256 levels or a
/// million values before any decoding starts, so a decoder's recursion is bounded by the text's depth.
/// </para>
/// </remarks>
internal static class FletJsonDecodeSynthesis
{
    private const string ModuleName = "std.json";

    /// <summary>The decoder of type <paramref name="typeName"/> (as <see cref="TypeReferenceSyntax.Name"/> writes it).</summary>
    public static string DecoderName(string typeName) => "__jd_" + Mangle(typeName);

    /// <summary>The entry point the compiler calls for <c>decode&lt;T&gt;(argument)</c>.</summary>
    public static string EntryName(string typeName, bool fromJson) => (fromJson ? "__jdj_" : "__jdt_") + Mangle(typeName);

    /// <summary>The decoders a module's text needs appended, or null when it asks for none.</summary>
    public static string? Generate(SyntaxTree tree)
    {
        if (!tree.Text.ToString().Contains(".decode<", StringComparison.Ordinal))
            return null;
        if (!ReadModule(tree, out HashSet<string> aliases, out Dictionary<string, RecordDeclarationSyntax> records))
            return null;

        Generator generator = new(aliases.First(), records);
        foreach (GenericConstructionExpressionSyntax call in tree.Root.DescendantsAndSelf()
                     .OfType<GenericConstructionExpressionSyntax>())
        {
            TypeReferenceSyntax type = call.Type;
            if (type.PathSegments.Count == 2 && aliases.Contains(type.PathSegments[0].Text) &&
                type.PathSegments[1].Text == "decode" && type.TypeArguments.Count == 1 && !type.IsNullable)
            {
                generator.Entry(type.TypeArguments[0]);
            }
        }
        return generator.Text;
    }

    /// <summary>
    /// The names a module includes std.json under, and the non-generic records it declares; false when it does not
    /// include std.json.
    /// </summary>
    internal static bool ReadModule(SyntaxTree tree, out HashSet<string> aliases,
        out Dictionary<string, RecordDeclarationSyntax> records)
    {
        aliases = new HashSet<string>(StringComparer.Ordinal);
        records = new Dictionary<string, RecordDeclarationSyntax>(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is IncludeDeclarationSyntax include &&
                string.Join('.', include.PathSegments.Select(segment => segment.Text)) == ModuleName)
            {
                aliases.Add(include.Alias?.Text ?? include.PathSegments[^1].Text);
            }
            else if (declaration is RecordDeclarationSyntax record && record.TypeParameters is null)
            {
                records.TryAdd(record.Identifier.Text, record);
            }
        }
        return aliases.Count > 0;
    }

    /// <summary>
    /// Whether <paramref name="type"/> and every type it reaches are among those std.json converts: Int, Float, Bool,
    /// String, Json, <c>List&lt;E&gt;</c>, <c>Map&lt;String, E&gt;</c>, their optionals and the module's
    /// <paramref name="records"/> (a record may reach itself).
    /// </summary>
    internal static bool CanConvert(TypeReferenceSyntax type, IReadOnlyDictionary<string, RecordDeclarationSyntax> records,
        HashSet<string> visiting)
    {
        if (type.IsFunction)
            return false;
        if (type.TypeArguments.Count == 0)
        {
            if (type.BaseName is "Int" or "Float" or "Bool" or "String" or "Json")
                return true;
            if (!records.TryGetValue(type.BaseName, out RecordDeclarationSyntax? record))
                return false;
            if (!visiting.Add(type.BaseName))
                return true;
            bool all = record.Fields.All(field => CanConvert(field.Type, records, visiting));
            visiting.Remove(type.BaseName);
            return all;
        }
        return type.BaseName switch
        {
            "List" => type.TypeArguments.Count == 1 && CanConvert(type.TypeArguments[0], records, visiting),
            "Map" => type.TypeArguments.Count == 2 && type.TypeArguments[0] is { Name: "String" } &&
                CanConvert(type.TypeArguments[1], records, visiting),
            _ => false
        };
    }

    /// <summary><paramref name="type"/> without its <c>?</c>.</summary>
    internal static TypeReferenceSyntax WithoutNullable(TypeReferenceSyntax type) => new(
        type.NameToken, type.LessToken, type.TypeArguments, type.CommaTokens, type.GreaterToken, null,
        type.PathSegments, type.DotTokens);

    /// <summary>A type name as a C and JavaScript identifier's tail: one name per type, never two types per name.</summary>
    internal static string Mangle(string typeName)
    {
        StringBuilder output = new(typeName.Length + 8);
        foreach (char c in typeName)
        {
            switch (c)
            {
                case '_': output.Append("__"); break;
                case '<': output.Append("_L"); break;
                case '>': output.Append("_G"); break;
                case ',': output.Append("_C"); break;
                case '?': output.Append("_Q"); break;
                case '.': output.Append("_D"); break;
                case ' ': break;
                default:
                    if (char.IsAsciiLetterOrDigit(c))
                        output.Append(c);
                    else
                        output.Append("_U").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }
        }
        return output.ToString();
    }

    private sealed class Generator(string alias, IReadOnlyDictionary<string, RecordDeclarationSyntax> records)
    {
        private readonly StringBuilder _code = new();
        private readonly HashSet<string> _done = new(StringComparer.Ordinal);
        private readonly HashSet<string> _entries = new(StringComparer.Ordinal);
        private bool _common;

        public string? Text => _code.Length == 0 ? null : _code.ToString();

        /// <summary>The two entry points of a type asked for, when every type it reaches can be decoded.</summary>
        public void Entry(TypeReferenceSyntax type)
        {
            if (!_entries.Add(type.Name) || !CanConvert(type, records, []))
                return;
            Common();
            string decoder = Decoder(type);
            _code.Append("fun ").Append(EntryName(type.Name, fromJson: false)).Append("(text: String): ").Append(type.Name)
                .Append(" { return ").Append(decoder).Append('(').Append(alias).Append(".parse(text), \"$\"); }\n");
            _code.Append("fun ").Append(EntryName(type.Name, fromJson: true)).Append("(j: Json): ").Append(type.Name)
                .Append(" { return ").Append(decoder).Append("(j, \"$\"); }\n");
        }

        /// <summary>The decoder's name, written once with every decoder it calls.</summary>
        private string Decoder(TypeReferenceSyntax type)
        {
            string name = DecoderName(type.Name);
            if (!_done.Add(name))
                return name;
            if (type.IsNullable)
            {
                string inner = Decoder(WithoutNullable(type));
                _code.Append("fun ").Append(name).Append("(j: Json?, at: String): ").Append(type.Name).Append(" {\n")
                    .Append("    if (j == null) { return null; }\n")
                    .Append("    if (j.isNull) { return null; }\n")
                    .Append("    return ").Append(inner).Append("(j, at);\n}\n");
                return name;
            }
            if (type.TypeArguments.Count == 0 && records.TryGetValue(type.BaseName, out RecordDeclarationSyntax? record))
            {
                List<(string Field, string Decoder)> fields = record.Fields
                    .Select(field => (field.Identifier.Text, Decoder(field.Type))).ToList();
                _code.Append("fun ").Append(name).Append("(given: Json?, at: String): ").Append(type.Name).Append(" {\n")
                    .Append("    const j = __jd_object(given, at, \"an object (").Append(type.Name).Append(")\");\n")
                    .Append("    return ").Append(type.Name).Append('(');
                for (int index = 0; index < fields.Count; index++)
                {
                    if (index > 0)
                        _code.Append(", ");
                    _code.Append(fields[index].Field).Append(": ").Append(fields[index].Decoder).Append("(j.get(\"")
                        .Append(fields[index].Field).Append("\"), at + \".").Append(fields[index].Field).Append("\")");
                }
                _code.Append(");\n}\n");
                return name;
            }
            if (type.BaseName == "List")
            {
                TypeReferenceSyntax element = type.TypeArguments[0];
                string inner = Decoder(element);
                _code.Append("fun ").Append(name).Append("(given: Json?, at: String): ").Append(type.Name).Append(" {\n")
                    .Append("    const j = __jd_array(given, at);\n")
                    .Append("    var out: ").Append(type.Name).Append(" = [];\n")
                    .Append("    var index = 0;\n")
                    .Append("    for (item in j.items()) {\n")
                    .Append("        out.add(").Append(inner).Append("(item, at + \"[\" + str(index) + \"]\"));\n")
                    .Append("        index += 1;\n")
                    .Append("    }\n")
                    .Append("    return out;\n}\n");
                return name;
            }
            if (type.BaseName == "Map")
            {
                string inner = Decoder(type.TypeArguments[1]);
                _code.Append("fun ").Append(name).Append("(given: Json?, at: String): ").Append(type.Name).Append(" {\n")
                    .Append("    const j = __jd_object(given, at, \"an object\");\n")
                    .Append("    var out: ").Append(type.Name).Append(" = {};\n")
                    .Append("    for (key in j.keys()) {\n")
                    .Append("        out[key] = ").Append(inner).Append("(j.get(key), at + \"[\" + ").Append(alias)
                    .Append(".quote(key) + \"]\");\n")
                    .Append("    }\n")
                    .Append("    return out;\n}\n");
                return name;
            }
            // Int, Float, Bool, String and Json: Common() wrote them.
            return name;
        }

        /// <summary>What every decoder shares: the failure, the kinds' names, the scalars, objects and arrays.</summary>
        private void Common()
        {
            if (_common)
                return;
            _common = true;
            _done.UnionWith(["__jd_Int", "__jd_Float", "__jd_Bool", "__jd_String", "__jd_Json"]);
            _code.Append('\n').Append("// json.decode's decoders, written by the compiler (FletJsonDecodeSynthesis).\n").Append($$"""
                fun __jd_kind(j: Json): String {
                    if (j.isNull) { return "null"; }
                    if (j.isString) { return "a String"; }
                    if (j.isNumber) { return "the number " + j.text; }
                    if (j.isArray) { return "an array"; }
                    if (j.isObject) { return "an object"; }
                    return j.text;
                }
                fun __jd_fail(at: String, expected: String, j: Json?) {
                    if (j == null) { panic("json.decode: " + at + " is missing (expected " + expected + ")."); }
                    else { panic("json.decode: at " + at + ": expected " + expected + ", found " + __jd_kind(j) + "."); }
                }
                fun __jd_object(j: Json?, at: String, expected: String): Json {
                    if (j != null) { if (j.isObject) { return j; } }
                    __jd_fail(at, expected, j);
                    return {{alias}}.parse("{}");
                }
                fun __jd_array(j: Json?, at: String): Json {
                    if (j != null) { if (j.isArray) { return j; } }
                    __jd_fail(at, "an array", j);
                    return {{alias}}.parse("[]");
                }
                fun __jd_Int(j: Json?, at: String): Int {
                    if (j != null) { if (j.isNumber && str(j.int) == j.text) { return j.int; } }
                    __jd_fail(at, "an Int", j);
                    return 0;
                }
                fun __jd_Float(j: Json?, at: String): Float {
                    if (j != null) { if (j.isNumber) { return j.float; } }
                    __jd_fail(at, "a Float", j);
                    return 0.0;
                }
                fun __jd_Bool(j: Json?, at: String): Bool {
                    if (j != null) { if (!j.isString && (j.text == "true" || j.text == "false")) { return j.bool; } }
                    __jd_fail(at, "a Bool", j);
                    return false;
                }
                fun __jd_String(j: Json?, at: String): String {
                    if (j != null) { if (j.isString) { return j.text; } }
                    __jd_fail(at, "a String", j);
                    return "";
                }
                fun __jd_Json(j: Json?, at: String): Json {
                    if (j != null) { return j; }
                    __jd_fail(at, "a value", j);
                    return {{alias}}.parse("null");
                }

                """.ReplaceLineEndings("\n"));
        }
    }
}
