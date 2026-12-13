using System.Text;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// <c>json.encode&lt;T&gt;(value)</c> (std.json): a typed value written as JSON text, the mirror of
/// <c>json.decode&lt;T&gt;</c> (<see cref="FletJsonDecodeSynthesis"/>). The encoder is ordinary Froglet the compiler
/// writes for the module that asks for one, so that the virtual machine, the typed IL tier, the C backend and the web
/// build all run it without a case of their own.
/// </summary>
/// <remarks>
/// <para>
/// When a module's text holds <c>&lt;alias&gt;.encode</c> with <c>alias</c> the name it includes std.json under, the
/// module is parsed again with the encoders appended: one function per type reached
/// (<c>__jw_&lt;T&gt;(v: T, depth: Int): String</c>) and one entry point per type, <c>__jwe_&lt;T&gt;(value: T)</c>,
/// which <see cref="BytecodeCompiler"/> calls in place of the native. <c>encode&lt;T&gt;(value)</c> asks for
/// <c>T</c>; <c>encode(value)</c> without its type asks for every record the file declares and the scalars, and the
/// compiler picks the entry of the argument's static type.
/// </para>
/// <para>
/// The types written: Int, Float (NaN and the infinities as <c>null</c>, any other value as the shortest decimal
/// that reads back as it), Bool, String (<c>quote</c>), Json (the value as it is, a number by its text), <c>T?</c>
/// (<c>null</c> when null), <c>List&lt;E&gt;</c> (an array), <c>Map&lt;String, E&gt;</c> (an object, in the map's
/// order) and the non-generic records the same file declares (an object, every field by its name in declaration
/// order, an optional one that is null written as <c>null</c>). Levels are counted as std.json's readers count them
/// natively and on the web, every value one: the root is level 1, a member or an element one more than its container,
/// so that 255 nested containers may hold a scalar and the 256th must be empty. A value that would put anything
/// past level 256 (a cycle of lists and records included) fails with FLET2010, <c>json.encode: the value is nested
/// deeper than 256 levels.</c>, so whatever encode writes, <c>parse</c> reads on every runtime.
/// </para>
/// </remarks>
internal static class FletJsonEncodeSynthesis
{
    /// <summary>The deepest level written, the root being level 1: std.json's parse bound (StandardJsonModule.MaxDepth).</summary>
    public const int MaxDepth = 256;

    /// <summary>The encoder of type <paramref name="typeName"/> (as <see cref="TypeReferenceSyntax.Name"/> writes it).</summary>
    public static string EncoderName(string typeName) => "__jw_" + FletJsonDecodeSynthesis.Mangle(typeName);

    /// <summary>The entry point the compiler calls for <c>encode&lt;T&gt;(value)</c>.</summary>
    public static string EntryName(string typeName) => "__jwe_" + FletJsonDecodeSynthesis.Mangle(typeName);

    /// <summary>The encoders a module's text needs appended, or null when it asks for none.</summary>
    public static string? Generate(SyntaxTree tree)
    {
        if (!tree.Text.ToString().Contains(".encode", StringComparison.Ordinal))
            return null;
        if (!FletJsonDecodeSynthesis.ReadModule(tree, out HashSet<string> aliases,
                out Dictionary<string, RecordDeclarationSyntax> records))
        {
            return null;
        }

        Generator generator = new(aliases.First(), records);
        bool untyped = false;
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            if (node is GenericConstructionExpressionSyntax { Type: var type } &&
                type.PathSegments.Count == 2 && aliases.Contains(type.PathSegments[0].Text) &&
                type.PathSegments[1].Text == "encode" && type.TypeArguments.Count == 1 && !type.IsNullable)
            {
                generator.Entry(type.TypeArguments[0]);
            }
            else if (node is CallExpressionSyntax
                     {
                         Target: MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax receiver } member
                     } && aliases.Contains(receiver.IdentifierToken.Text) && member.NameToken.Text == "encode")
            {
                untyped = true;
            }
        }
        if (untyped)
        {
            foreach (string name in (string[])["Int", "Float", "Bool", "String", "Json", .. records.Keys])
                generator.Entry(new TypeReferenceSyntax(new SyntaxToken(SyntaxKind.IdentifierToken, 0, name)));
        }
        return generator.Text;
    }

    private sealed class Generator(string alias, IReadOnlyDictionary<string, RecordDeclarationSyntax> records)
    {
        private readonly StringBuilder _code = new();
        private readonly HashSet<string> _done = new(StringComparer.Ordinal);
        private readonly HashSet<string> _entries = new(StringComparer.Ordinal);
        private bool _common;

        public string? Text => _code.Length == 0 ? null : _code.ToString();

        /// <summary>The entry point of a type asked for, when every type it reaches can be encoded.</summary>
        public void Entry(TypeReferenceSyntax type)
        {
            if (!_entries.Add(type.Name) || !FletJsonDecodeSynthesis.CanConvert(type, records, []))
                return;
            Common();
            string encoder = Encoder(type);
            _code.Append("fun ").Append(EntryName(type.Name)).Append("(value: ").Append(type.Name)
                .Append("): String { return ").Append(encoder).Append("(value, 1); }\n");
        }

        /// <summary>The encoder's name, written once with every encoder it calls.</summary>
        private string Encoder(TypeReferenceSyntax type)
        {
            string name = EncoderName(type.Name);
            if (!_done.Add(name))
                return name;
            if (type.IsNullable)
            {
                TypeReferenceSyntax inner = FletJsonDecodeSynthesis.WithoutNullable(type);
                string innerName = Encoder(inner);
                _code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append(", depth: Int): String {\n")
                    .Append("    if (v == null) { return \"null\"; }\n")
                    .Append("    const x: ").Append(inner.Name).Append(" = v;\n")
                    .Append("    return ").Append(innerName).Append("(x, depth);\n}\n");
                return name;
            }
            if (type.TypeArguments.Count == 0 && records.TryGetValue(type.BaseName, out RecordDeclarationSyntax? record))
            {
                List<(string Field, string Encoder)> fields = record.Fields
                    .Select(field => (field.Identifier.Text, Encoder(field.Type))).ToList();
                _code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append(", depth: Int): String {\n");
                if (fields.Count > 0)
                    _code.Append("    if (depth >= ").Append(MaxDepth).Append(") { __jwx_deep(); }\n");
                _code.Append("    var parts: List<String> = [];\n");
                foreach ((string field, string encoder) in fields)
                {
                    // A field's name is an identifier: it needs no escape inside a JSON string.
                    _code.Append("    parts.add(\"\\\"").Append(field).Append("\\\":\" + ").Append(encoder)
                        .Append("(v.").Append(field).Append(", depth + 1));\n");
                }
                _code.Append("    return __jwx_join(parts, \"{\", \"}\");\n}\n");
                return name;
            }
            if (type.BaseName == "List")
            {
                string inner = Encoder(type.TypeArguments[0]);
                _code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append(", depth: Int): String {\n")
                    .Append("    var parts: List<String> = [];\n")
                    .Append("    for (x in v) {\n")
                    .Append("        if (depth >= ").Append(MaxDepth).Append(") { __jwx_deep(); }\n")
                    .Append("        parts.add(").Append(inner).Append("(x, depth + 1));\n")
                    .Append("    }\n")
                    .Append("    return __jwx_join(parts, \"[\", \"]\");\n}\n");
                return name;
            }
            if (type.BaseName == "Map")
            {
                string inner = Encoder(type.TypeArguments[1]);
                _code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append(", depth: Int): String {\n")
                    .Append("    var parts: List<String> = [];\n")
                    .Append("    for (k in v) {\n")
                    .Append("        if (depth >= ").Append(MaxDepth).Append(") { __jwx_deep(); }\n")
                    .Append("        parts.add(").Append(alias).Append(".quote(k) + \":\" + ").Append(inner)
                    .Append("(v[k], depth + 1));\n")
                    .Append("    }\n")
                    .Append("    return __jwx_join(parts, \"{\", \"}\");\n}\n");
                return name;
            }
            // Int, Float, Bool, String and Json: Common() wrote them.
            return name;
        }

        /// <summary>What every encoder shares: the depth failure, the join, the scalars and Json.</summary>
        private void Common()
        {
            if (_common)
                return;
            _common = true;
            _done.UnionWith(["__jw_Int", "__jw_Float", "__jw_Bool", "__jw_String", "__jw_Json"]);
            // The join pairs neighbours level by level, so that a list of n parts copies its text log n times, not n.
            // A Float is str's shortest decimal that reads back ("G": "1E+20", "-0", "5E-324", all JSON numbers),
            // except two powers of two, 2^-25 and 2^-958, which .NET's "G" (and the C and web runtimes, which write as
            // it does) writes with a 16th digit that reads back as the double below: those are written whole.
            _code.Append('\n').Append("// json.encode's encoders, written by the compiler (FletJsonEncodeSynthesis).\n").Append($$"""
                fun __jwx_deep() {
                    panic("json.encode: the value is nested deeper than {{MaxDepth}} levels.");
                }
                fun __jwx_join(parts: List<String>, open: String, close: String): String {
                    if (parts.length == 0) { return open + close; }
                    var level = parts;
                    while (level.length > 1) {
                        var next: List<String> = [];
                        var i = 0;
                        while (i + 1 < level.length) {
                            next.add(level[i] + "," + level[i + 1]);
                            i += 2;
                        }
                        if (i < level.length) { next.add(level[i]); }
                        level = next;
                    }
                    return open + level[0] + close;
                }
                fun __jw_Int(v: Int, depth: Int): String { return str(v); }
                fun __jw_Float(v: Float, depth: Int): String {
                    if (v - v != 0.0) { return "null"; }
                    const s = str(v);
                    if (s == "2.980232238769531E-08") { return "2.9802322387695312E-08"; }
                    if (s == "-2.980232238769531E-08") { return "-2.9802322387695312E-08"; }
                    if (s == "4.104536801298376E-289") { return "4.1045368012983762E-289"; }
                    if (s == "-4.104536801298376E-289") { return "-4.1045368012983762E-289"; }
                    return s;
                }
                fun __jw_Bool(v: Bool, depth: Int): String {
                    if (v) { return "true"; }
                    return "false";
                }
                fun __jw_String(v: String, depth: Int): String { return {{alias}}.quote(v); }
                fun __jw_Json(j: Json, depth: Int): String {
                    if (j.isString) { return {{alias}}.quote(j.text); }
                    if (j.isArray) {
                        var parts: List<String> = [];
                        for (item in j.items()) {
                            if (depth >= {{MaxDepth}}) { __jwx_deep(); }
                            parts.add(__jw_Json(item, depth + 1));
                        }
                        return __jwx_join(parts, "[", "]");
                    }
                    if (j.isObject) {
                        var parts: List<String> = [];
                        for (k in j.keys()) {
                            if (depth >= {{MaxDepth}}) { __jwx_deep(); }
                            const member = j.get(k);
                            if (member != null) {
                                const m: Json = member;
                                parts.add({{alias}}.quote(k) + ":" + __jw_Json(m, depth + 1));
                            }
                        }
                        return __jwx_join(parts, "{", "}");
                    }
                    // A number by its text, exact as it was read; true, false and null as JSON writes them.
                    return j.text;
                }

                """.ReplaceLineEndings("\n"));
        }
    }
}
