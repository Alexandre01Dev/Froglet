using System.Text;
using Froglet.Hosting;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// What the compiler writes into a module before compiling it: json.decode's decoders
/// (<see cref="FletJsonDecodeSynthesis"/>), json.encode's encoders (<see cref="FletJsonEncodeSynthesis"/>), std.dom's
/// <c>bind</c> and <c>list</c> (<see cref="FletDomSynthesis"/>) and
/// std.trace's <c>measure</c> (<see cref="FletTraceSynthesis"/>).
/// </summary>
internal static class FletSourceSynthesis
{
    /// <summary>The text to append to the module, or null when it needs none.</summary>
    public static string? Generate(SyntaxTree tree, FletBuildTarget target = FletBuildTarget.Native)
    {
        string?[] parts =
        [
            FletReflectionSynthesis.Generate(tree),
            FletJsonDecodeSynthesis.Generate(tree),
            FletJsonEncodeSynthesis.Generate(tree),
            FletDomSynthesis.Generate(tree),
            target == FletBuildTarget.Web ? null : FletTraceSynthesis.Generate(tree),
            FletFutureSynthesis.Generate(tree),
            // Last, so that its header is the last one in the module (FletExternGlueSynthesis.GlueStart).
            FletExternGlueSynthesis.Generate(tree)
        ];
        string[] present = parts.OfType<string>().ToArray();
        return present.Length == 0 ? null : string.Join("\n", present);
    }

    /// <summary>What the entry module alone gets as well: an application's <c>start</c> (<see cref="FletPage"/>).</summary>
    public static string? GenerateForEntry(SyntaxTree tree, FletBuildTarget target = FletBuildTarget.Native)
    {
        string? shared = Generate(tree, target);
        string? start = FletPage.SynthesizeStart(tree);
        return shared is null ? start : start is null ? shared : shared + "\n" + start;
    }
}

/// <summary>
/// std.trace's <c>measure(name, body)</c> on the virtual machine, the IL and the C backends: a function the compiler
/// writes for the module that calls it, which opens the measure, defers its end and runs the body, so that the end is
/// reached on every way out of the body — its return, an early <c>return</c> in it, a failure. <see cref="BytecodeCompiler"/>
/// calls <see cref="MeasureName"/> in place of the native. The web build keeps the native, a JavaScript
/// <c>try</c>/<c>finally</c> (froglet-lib.js, chunk <c>tr</c>).
/// </summary>
internal static class FletTraceSynthesis
{
    private const string Alias = "__trace_rt";

    /// <summary>The function the compiler calls for <c>trace.measure(name, body)</c>.</summary>
    public const string MeasureName = "__trace_measure";

    /// <summary>The text measure needs appended, or null when the module does not call it.</summary>
    public static string? Generate(SyntaxTree tree)
    {
        string text = tree.Text.ToString();
        if (!text.Contains("measure", StringComparison.Ordinal))
            return null;
        HashSet<string> aliases = new(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is IncludeDeclarationSyntax include &&
                string.Join('.', include.PathSegments.Select(segment => segment.Text)) == StandardLibrary.Trace.TraceApi.ModuleName)
            {
                aliases.Add(include.Alias?.Text ?? "");
            }
        }
        if (aliases.Count == 0)
            return null;
        bool measures = tree.Root.DescendantsAndSelf().OfType<CallExpressionSyntax>().Any(call => call.Target switch
        {
            NameExpressionSyntax bare when aliases.Contains("") => bare.IdentifierToken.Text == "measure",
            MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax receiver } member
                when aliases.Contains(receiver.IdentifierToken.Text) => member.NameToken.Text == "measure",
            _ => false
        });
        if (!measures)
            return null;
        return $$"""

            // std.trace's measure, written by the compiler (FletTraceSynthesis): the end runs on every way out.
            include {{StandardLibrary.Trace.TraceApi.ModuleName}} as {{Alias}};
            fun {{MeasureName}}(name: String, body: fun(): Void) {
                {{Alias}}.{{StandardLibrary.Trace.TraceApi.BeginName}}(name);
                defer {{Alias}}.{{StandardLibrary.Trace.TraceApi.EndName}}();
                body();
            }

            """.ReplaceLineEndings("\n");
    }
}

/// <summary>
/// std.dom's <c>bind(element, value)</c> and <c>list(parent, items, key, render)</c>: ordinary Froglet the compiler
/// writes for the module that calls them, so that the C backend and the web build run the same code (the virtual
/// machine has no page). <see cref="BytecodeCompiler"/> calls <c>__db_&lt;T&gt;</c> for <c>bind</c> with a value of
/// type <c>T</c>, and <c>__dom_list</c> for <c>list</c>.
/// </summary>
/// <remarks>
/// <para>
/// bind encodes the value as JSON (<c>__je_&lt;T&gt;</c>, one encoder per type reached: the records the file declares,
/// Int, Float, Bool, String, Json, <c>T?</c>, <c>List&lt;E&gt;</c>, <c>Map&lt;String, E&gt;</c>; any other field reads
/// as null) and makes one host call, <c>__bindJson</c> (op 170 natively, <c>$fg</c> on the web), which walks the
/// element and fills its <c>data-text</c>, <c>data-show</c>, <c>data-attr-*</c> and <c>data-class-*</c> attributes,
/// every write through the checks setAttribute and textContent make.
/// </para>
/// <para>
/// list keeps, for each parent (named by <c>__nodeKey</c>, no host call), the keys in their order, each key's node and
/// each item's <c>str</c>: an item whose key is new is rendered and put; one whose <c>str</c> changed is rendered again
/// and replaces its node; one whose key is gone is removed; the others keep their nodes, and only those outside the
/// longest run already in order are moved. Each rendered node carries <c>data-key</c>, which bind does not descend
/// past.
/// </para>
/// </remarks>
internal static class FletDomSynthesis
{
    private const string DomModule = "std.dom";
    private const string JsonAlias = "__jdom";

    /// <summary>The function the compiler calls for <c>bind(element, value)</c> with a value of type <paramref name="typeName"/>.</summary>
    public static string BindName(string typeName) => "__db_" + FletJsonDecodeSynthesis.Mangle(typeName);

    /// <summary>The function the compiler calls for <c>list(parent, items, key, render)</c> with items of type <paramref name="elementType"/>.</summary>
    public static string ListName(string elementType) => "__dl_" + FletJsonDecodeSynthesis.Mangle(elementType);

    /// <summary>The text bind and list need appended, or null when the module calls neither.</summary>
    public static string? Generate(SyntaxTree tree)
    {
        string text = tree.Text.ToString();
        if (!text.Contains("bind(", StringComparison.Ordinal) && !text.Contains("list(", StringComparison.Ordinal))
            return null;
        HashSet<string> aliases = new(StringComparer.Ordinal);
        Dictionary<string, RecordDeclarationSyntax> records = new(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is IncludeDeclarationSyntax include &&
                string.Join('.', include.PathSegments.Select(segment => segment.Text)) == DomModule)
            {
                aliases.Add(include.Alias?.Text ?? "");
            }
            else if (declaration is RecordDeclarationSyntax record && record.TypeParameters is null)
            {
                records.TryAdd(record.Identifier.Text, record);
            }
        }
        if (aliases.Count == 0)
            return null;

        bool binds = false, lists = false;
        foreach (CallExpressionSyntax call in tree.Root.DescendantsAndSelf().OfType<CallExpressionSyntax>())
        {
            string? name = call.Target switch
            {
                NameExpressionSyntax bare when aliases.Contains("") => bare.IdentifierToken.Text,
                MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax receiver } member
                    when aliases.Contains(receiver.IdentifierToken.Text) => member.NameToken.Text,
                _ => null
            };
            binds |= name == "bind";
            lists |= name == "list";
        }
        if (!binds && !lists)
            return null;

        // std.dom's own names, as the module reaches them: bare, or through the alias it includes std.dom under.
        string dom = aliases.Contains("") ? "" : aliases.First() + ".";
        StringBuilder code = new();
        code.Append("\n// std.dom's bind and list, written by the compiler (FletDomSynthesis).\n");
        if (lists)
        {
            code.Append(ListCode.Replace("__NODE_KEY__", dom + DomApiNames.NodeKey, StringComparison.Ordinal));
            // One small entry per type of item (the file's records, Json, String, Int): the shared part works on keys
            // and str()s, and renders an item by its index.
            foreach (string type in records.Keys.Concat(["Json", "String", "Int"]))
            {
                code.Append("fun ").Append(ListName(type)).Append("(parent: Element, items: List<").Append(type)
                    .Append(">, key: fun(").Append(type).Append("): String, render: fun(").Append(type)
                    .Append("): Element) {\n")
                    .Append("    var keys: List<String> = [];\n    var sigs: List<String> = [];\n")
                    .Append("    for (item in items) {\n        const k: String = key(item);\n        keys.add(k);\n        sigs.add(str(item));\n    }\n")
                    .Append("    __dom_list(parent, keys, sigs, fun(index: Int): Element { return render(items[index]); });\n}\n");
            }
        }
        if (binds)
        {
            code.Append("include std.json as ").Append(JsonAlias).Append(";\n");
            Encoders encoders = new(records, code);
            encoders.Common();
            foreach (RecordDeclarationSyntax record in records.Values)
            {
                string type = record.Identifier.Text;
                string encoder = encoders.Encoder(type);
                code.Append("fun ").Append(BindName(type)).Append("(element: Element, value: ").Append(type)
                    .Append(") { ").Append(dom).Append(DomApiNames.BindJson).Append("(element, ").Append(encoder)
                    .Append("(value)); }\n");
            }
            code.Append("fun ").Append(BindName("Json")).Append("(element: Element, value: Json) { ")
                .Append(dom).Append(DomApiNames.BindJson).Append("(element, __je_Json(value)); }\n");
        }
        return code.ToString();
    }

    /// <summary>std.dom's internal names, as DomApi declares them.</summary>
    private static class DomApiNames
    {
        public const string BindJson = StandardLibrary.Dom.DomApi.BindJsonName;
        public const string NodeKey = StandardLibrary.Dom.DomApi.NodeKeyName;
    }

    private static readonly string ListCode = """
        var __dom_keys: Map<String, List<String>> = {};
        var __dom_nodes: Map<String, Element> = {};
        var __dom_sigs: Map<String, String> = {};
        fun __dom_stay(at: List<Int>): List<Bool> {
            var stay: List<Bool> = [];
            var tails: List<Int> = [];
            var previous: List<Int> = [];
            for (value in at) {
                stay.add(false);
                previous.add(-1);
            }
            var i = 0;
            while (i < at.length) {
                const value = at[i];
                if (value >= 0) {
                    var low = 0;
                    var high = tails.length;
                    while (low < high) {
                        const middle = (low + high) / 2;
                        if (at[tails[middle]] < value) { low = middle + 1; } else { high = middle; }
                    }
                    if (low > 0) { previous[i] = tails[low - 1]; }
                    if (low == tails.length) { tails.add(i); } else { tails[low] = i; }
                }
                i += 1;
            }
            if (tails.length > 0) {
                var j = tails[tails.length - 1];
                while (j >= 0) {
                    stay[j] = true;
                    j = previous[j];
                }
            }
            return stay;
        }
        fun __dom_list(parent: Element, given: List<String>, given_sigs: List<String>, render: fun(Int): Element) {
            const id = __NODE_KEY__(parent) + ":";
            const none: List<String> = [];
            var old: List<String> = none;
            const found = __dom_keys.get(id);
            if (found != null) { old = found; }
            var oldAt: Map<String, Int> = {};
            var index = 0;
            for (k in old) {
                oldAt[k] = index;
                index += 1;
            }
            var seen: Map<String, Bool> = {};
            var at: List<Int> = [];
            var position = 0;
            while (position < given.length) {
                const k = given[position];
                if (seen.containsKey(k)) { throw Error("FLET3305", "dom.list: two items have the key '" + k + "'."); }
                seen[k] = true;
                const sig = given_sigs[position];
                var kept = false;
                if (oldAt.containsKey(k)) {
                    const before = __dom_nodes.get(id + k);
                    if (before != null) {
                        kept = true;
                        const node: Element = before;
                        if (__dom_sigs.get(id + k) != sig) {
                            const fresh: Element = render(position);
                            fresh.setAttribute("data-key", k);
                            node.replaceWith(fresh);
                            __dom_nodes[id + k] = fresh;
                            __dom_sigs[id + k] = sig;
                        }
                        const was: Int = oldAt.get(k) ?? -1;
                        at.add(was);
                    }
                }
                if (!kept) {
                    const fresh: Element = render(position);
                    fresh.setAttribute("data-key", k);
                    __dom_nodes[id + k] = fresh;
                    __dom_sigs[id + k] = sig;
                    at.add(-1);
                }
                position += 1;
            }
            for (k in old) {
                if (!seen.containsKey(k)) {
                    const gone = __dom_nodes.get(id + k);
                    if (gone != null) {
                        const node: Element = gone;
                        node.remove();
                    }
                    __dom_nodes.remove(id + k);
                    __dom_sigs.remove(id + k);
                }
            }
            const stay = __dom_stay(at);
            var i = given.length - 1;
            while (i >= 0) {
                if (!stay[i]) {
                    const moving = __dom_nodes.get(id + given[i]);
                    if (moving != null) {
                        const node: Element = moving;
                        if (i + 1 < given.length) {
                            parent.insertBefore(node, __dom_nodes.get(id + given[i + 1]));
                        } else {
                            parent.insertBefore(node, null);
                        }
                    }
                }
                i -= 1;
            }
            __dom_keys[id] = given;
        }

        """.ReplaceLineEndings("\n");

    /// <summary>The JSON encoders bind needs: one per type reached from the file's records.</summary>
    private sealed class Encoders(IReadOnlyDictionary<string, RecordDeclarationSyntax> records, StringBuilder code)
    {
        private readonly HashSet<string> _done = new(StringComparer.Ordinal);

        private static string Name(string typeName) => "__je_" + FletJsonDecodeSynthesis.Mangle(typeName);

        public void Common()
        {
            _done.UnionWith([Name("Int"), Name("Float"), Name("Bool"), Name("String"), Name("Json")]);
            code.Append($$"""
                fun __je_Int(v: Int): String { return str(v); }
                fun __je_Float(v: Float): String {
                    const s = str(v);
                    if (s == "NaN" || s == "Infinity" || s == "-Infinity") { return "null"; }
                    return s;
                }
                fun __je_Bool(v: Bool): String {
                    if (v) { return "true"; }
                    return "false";
                }
                fun __je_String(v: String): String { return {{JsonAlias}}.quote(v); }
                fun __je_Json(j: Json): String {
                    if (j.isNull) { return "null"; }
                    if (j.isString) { return {{JsonAlias}}.quote(j.text); }
                    if (j.isArray) {
                        var out = "[";
                        var first = true;
                        for (item in j.items()) {
                            if (!first) { out = out + ","; }
                            out = out + __je_Json(item);
                            first = false;
                        }
                        return out + "]";
                    }
                    if (j.isObject) {
                        var out = "{";
                        var first = true;
                        for (k in j.keys()) {
                            const member = j.get(k);
                            if (member != null) {
                                const m: Json = member;
                                if (!first) { out = out + ","; }
                                out = out + {{JsonAlias}}.quote(k) + ":" + __je_Json(m);
                                first = false;
                            }
                        }
                        return out + "}";
                    }
                    return j.text;
                }

                """.ReplaceLineEndings("\n"));
        }

        /// <summary>The encoder of one of the file's records, written once with the encoders it calls.</summary>
        public string Encoder(string recordName)
        {
            string name = Name(recordName);
            if (_done.Add(name))
                WriteRecord(name, recordName, records[recordName]);
            return name;
        }

        private void WriteRecord(string name, string typeName, RecordDeclarationSyntax record)
        {
            // (The fields' encoders first: each is written whole before this one starts.)
            List<(string Field, string Encoder)> fields = record.Fields
                .Select(field => (field.Identifier.Text, Encoder(field.Type))).ToList();
            code.Append("fun ").Append(name).Append("(v: ").Append(typeName).Append("): String {\n")
                .Append("    return \"{\"");
            for (int index = 0; index < fields.Count; index++)
            {
                code.Append(" + \"").Append(index > 0 ? "," : "").Append("\\\"").Append(fields[index].Field)
                    .Append("\\\":\" + ").Append(fields[index].Encoder).Append("(v.").Append(fields[index].Field)
                    .Append(')');
            }
            code.Append(" + \"}\";\n}\n");
        }

        private string Encoder(TypeReferenceSyntax type)
        {
            string name = Name(type.Name);
            if (!_done.Add(name))
                return name;
            if (type.IsFunction)
            {
                code.Append("fun ").Append(name).Append("(v: Any?): String { return \"null\"; }\n");
                return name;
            }
            if (type.IsNullable)
            {
                TypeReferenceSyntax inner = WithoutNullable(type);
                string innerName = Encoder(inner);
                code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append("): String {\n")
                    .Append("    if (v == null) { return \"null\"; }\n")
                    .Append("    const x: ").Append(inner.Name).Append(" = v;\n")
                    .Append("    return ").Append(innerName).Append("(x);\n}\n");
                return name;
            }
            if (type.TypeArguments.Count == 0 && records.TryGetValue(type.BaseName, out RecordDeclarationSyntax? record))
            {
                WriteRecord(name, type.Name, record);
                return name;
            }
            if (type.BaseName == "List" && type.TypeArguments.Count == 1)
            {
                string inner = Encoder(type.TypeArguments[0]);
                code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append("): String {\n")
                    .Append("    var out = \"[\";\n    var first = true;\n")
                    .Append("    for (x in v) {\n")
                    .Append("        if (!first) { out = out + \",\"; }\n")
                    .Append("        out = out + ").Append(inner).Append("(x);\n")
                    .Append("        first = false;\n    }\n")
                    .Append("    return out + \"]\";\n}\n");
                return name;
            }
            if (type.BaseName == "Map" && type.TypeArguments.Count == 2 && type.TypeArguments[0].Name == "String")
            {
                string inner = Encoder(type.TypeArguments[1]);
                code.Append("fun ").Append(name).Append("(v: ").Append(type.Name).Append("): String {\n")
                    .Append("    var out = \"{\";\n    var first = true;\n")
                    .Append("    for (k in v) {\n")
                    .Append("        if (!first) { out = out + \",\"; }\n")
                    .Append("        out = out + ").Append(JsonAlias).Append(".quote(k) + \":\" + ").Append(inner).Append("(v[k]);\n")
                    .Append("        first = false;\n    }\n")
                    .Append("    return out + \"}\";\n}\n");
                return name;
            }
            // Any other type (an enum, a generic record, a page value, a Set…) reads as null.
            code.Append("fun ").Append(name).Append("(v: Any?): String { return \"null\"; }\n");
            return name;
        }

        private static TypeReferenceSyntax WithoutNullable(TypeReferenceSyntax type) => new(
            type.NameToken, type.LessToken, type.TypeArguments, type.CommaTokens, type.GreaterToken, null,
            type.PathSegments, type.DotTokens);
    }
}
