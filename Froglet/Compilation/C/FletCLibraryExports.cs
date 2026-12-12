using System.Text;
using Froglet.Bytecode;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.C;

/// <summary>
/// One function the C library exports: an <c>export fun</c> of the module, or a member of an exported class, which
/// the library calls through a generated glue function (<see cref="FletCLibraryExports.Glue"/>).
/// </summary>
/// <param name="Name">The bytecode name of the function the wrapper calls: the export's, or its glue's.</param>
/// <param name="Documentation">Its <c>///</c> comment, one line per line, or null.</param>
/// <param name="Line">The 1-based line of its declaration.</param>
/// <param name="IsGeneric">Whether it declares type parameters, which a C symbol cannot take.</param>
/// <param name="IsAsync">Whether it is <c>async</c>, whose result is a Future no C caller could await.</param>
/// <param name="IsExtern">Whether it is an <c>export extern</c>: a C function already, not Froglet to wrap.</param>
public sealed record FletCLibraryExport(
    string Name, string? Documentation, int Line, bool IsGeneric = false, bool IsAsync = false, bool IsExtern = false)
{
    /// <summary>The C symbol <c>@symbol("…")</c> gives it, or null for the generated one.</summary>
    public string? Symbol { get; init; }

    /// <summary>The line of that <c>@symbol</c>, for the diagnostics about it.</summary>
    public int SymbolLine { get; init; }

    /// <summary>
    /// For a class member: the generated symbol without the library's prefix (<c>Point_polar</c>), how the
    /// diagnostics name it (<c>the method 'Point.scale(by: Float)'</c>) and the Froglet line the header shows.
    /// </summary>
    public string? MemberSymbol { get; init; }

    /// <summary>How diagnostics name the export, or null for an <c>export fun</c>.</summary>
    public string? Description { get; init; }

    /// <summary>The Froglet declaration the header's comment shows, or null to derive it from the bytecode.</summary>
    public string? Signature { get; init; }

    /// <summary>Whether it is a class member: a member that cannot cross is left out with a warning, not an error.</summary>
    public bool IsMember => MemberSymbol is not null;
}

/// <summary>
/// What a module exports to C, read from its syntax: the bytecode keeps no trace of <c>export</c>, and the doc
/// comments and <c>@symbol</c> names the generated header carries exist only in the source.
/// </summary>
/// <param name="Functions">Every <c>export fun</c>, then every member of an exported class, in source order.</param>
/// <param name="TypeDocumentation">The <c>///</c> comment of each record, enum and class the module declares, by name.</param>
/// <param name="ModuleDocumentation">A <c>///</c> block at the top of the file, before a blank line, or null.</param>
public sealed record FletCLibraryExports(
    IReadOnlyList<FletCLibraryExport> Functions,
    IReadOnlyDictionary<string, string> TypeDocumentation,
    string? ModuleDocumentation)
{
    /// <summary>The exported classes and interfaces, which are handle types even when no function names them.</summary>
    public IReadOnlyList<string> Classes { get; init; } = [];

    /// <summary>The exported records and enums, declared in the header even when no function uses them.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>
    /// Froglet source to compile with the module: one function per member of an exported class, which is what the
    /// library's wrappers call — a constructor, a method, a static method, a field's getter or setter. Compiling it
    /// with the module makes a member an ordinary function to the mapping, the C backend and the virtual machine.
    /// </summary>
    public string Glue { get; init; } = "";

    /// <summary>What is wrong with the exports themselves: an <c>@symbol</c> without a string, or on no export.</summary>
    public IReadOnlyList<FletCFallbackReason> Problems { get; init; } = [];

    /// <summary>What is exported but left out of the C library, each named (FLETC1518).</summary>
    public IReadOnlyList<FletCFallbackReason> LeftOut { get; init; } = [];

    /// <summary>The prefix of every glue function's name, which no module function may share.</summary>
    internal const string GluePrefix = "__flet_c_";

    /// <summary>The exports of the module <paramref name="tree"/> is the syntax of.</summary>
    public static FletCLibraryExports FromSyntax(SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        // A .fletx application's start, which the compiler writes when the file declares none, is exported too.
        if (FletPage.SynthesizeStart(tree) is { } start)
            tree = SyntaxTree.Parse(tree.Text + "\n" + start, tree.Text.FilePath);
        Reader reader = new(tree.Text);
        reader.Read(tree.Root.Statements);
        return new FletCLibraryExports(reader.Functions.Concat(reader.Members).ToArray(), reader.Types,
            ModuleDocumentationOf(tree.Text))
        {
            Classes = reader.Classes,
            Types = reader.ExportedTypes,
            Glue = reader.Glue.ToString(),
            Problems = reader.Problems,
            LeftOut = reader.LeftOut
        };
    }

    private sealed class Reader(SourceText text)
    {
        internal List<FletCLibraryExport> Functions { get; } = [];
        internal List<FletCLibraryExport> Members { get; } = [];
        internal Dictionary<string, string> Types { get; } = new(StringComparer.Ordinal);
        internal List<string> Classes { get; } = [];
        internal List<string> ExportedTypes { get; } = [];
        internal StringBuilder Glue { get; } = new();
        internal List<FletCFallbackReason> Problems { get; } = [];
        internal List<FletCFallbackReason> LeftOut { get; } = [];
        private int _glue;

        private int LineOf(SyntaxNode node) => text.GetPosition(node.Span.Start).Line;

        internal void Read(IReadOnlyList<StatementSyntax> statements)
        {
            // A function declared several times is an overload set, and each member's bytecode name carries its
            // parameter types (FROGLET_SPEC.md §10): area(Circle). The export is matched by that name.
            Dictionary<string, int> declared = new(StringComparer.Ordinal);
            foreach (StatementSyntax statement in statements)
            {
                if ((statement is ExportDeclarationSyntax wrapped ? wrapped.Declaration : statement) is FunctionDeclarationSyntax counted)
                    declared[counted.Identifier.Text] = declared.GetValueOrDefault(counted.Identifier.Text) + 1;
            }

            foreach ((StatementSyntax statement, IReadOnlyList<AnnotationStatementSyntax> annotations) in Annotated(statements))
            {
                StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
                // An internal declaration stays inside the package: only export crosses to C.
                bool exported = statement is ExportDeclarationSyntax { IsInternal: false };
                int anchor = annotations.Count > 0 ? annotations[0].Span.Start : statement.Span.Start;
                string? documentation = DocumentationBefore(text, anchor);
                (string? symbol, int symbolLine) = SymbolOf(annotations);
                bool symbolUsed = false;
                switch (declaration)
                {
                    case FunctionDeclarationSyntax function when exported:
                        Functions.Add(new FletCLibraryExport(
                            declared[function.Identifier.Text] > 1 ? OverloadName(function) : function.Identifier.Text,
                            documentation,
                            LineOf(statement),
                            IsGeneric: function.TypeParameters is not null,
                            IsAsync: function.IsAsync,
                            IsExtern: function.ExternKeyword is not null)
                        { Symbol = symbol, SymbolLine = symbolLine });
                        symbolUsed = true;
                        break;
                    case ClassDeclarationSyntax type:
                        if (documentation is not null)
                            Types.TryAdd(type.Identifier.Text, documentation);
                        if (exported)
                            ReadClass(type);
                        break;
                    case InterfaceDeclarationSyntax type:
                        if (documentation is not null)
                            Types.TryAdd(type.Identifier.Text, documentation);
                        if (exported)
                            ReadInterface(type);
                        break;
                    case RecordDeclarationSyntax record:
                        if (documentation is not null)
                            Types.TryAdd(record.Identifier.Text, documentation);
                        if (exported)
                            ExportedTypes.Add(record.Identifier.Text);
                        break;
                    case EnumDeclarationSyntax enumeration:
                        if (documentation is not null)
                            Types.TryAdd(enumeration.Identifier.Text, documentation);
                        if (exported)
                            ExportedTypes.Add(enumeration.Identifier.Text);
                        break;
                    case VariableDeclarationSyntax variable when exported:
                        Leave($"The exported variable '{variable.Identifier.Text}' (line {LineOf(statement)}) is " +
                            "not in the C library: a global crosses only through a function. Export one that returns it.");
                        break;
                }
                if (symbol is not null && !symbolUsed)
                {
                    Problems.Add(new FletCFallbackReason("FLETC1516",
                        $"The @symbol(\"{symbol}\") on line {symbolLine} names nothing: it goes before an 'export fun', or a " +
                        "constructor or method of an exported class."));
                }
            }
        }

        /// <summary>Each statement with the annotations right before it.</summary>
        private static IEnumerable<(StatementSyntax Statement, IReadOnlyList<AnnotationStatementSyntax> Annotations)> Annotated(
            IReadOnlyList<StatementSyntax> statements)
        {
            List<AnnotationStatementSyntax> pending = [];
            foreach (StatementSyntax statement in statements)
            {
                if (statement is AnnotationStatementSyntax annotation)
                {
                    pending.Add(annotation);
                    continue;
                }
                yield return (statement, pending.ToArray());
                pending.Clear();
            }
        }

        /// <summary>The name an <c>@symbol</c> among <paramref name="annotations"/> gives, checked to be one string.</summary>
        private (string? Symbol, int Line) SymbolOf(IReadOnlyList<AnnotationStatementSyntax> annotations)
        {
            string? symbol = null;
            int line = 0;
            foreach (AnnotationStatementSyntax annotation in annotations)
            {
                if (annotation.QualifiedName != "symbol")
                    continue;
                int at = LineOf(annotation);
                if (symbol is not null)
                {
                    Problems.Add(new FletCFallbackReason("FLETC1516", $"A second @symbol on line {at}: a declaration has one C symbol."));
                    continue;
                }
                if (annotation.Arguments.Count != 1 || annotation.Arguments[0].Value is not LiteralExpressionSyntax { Value: string name })
                {
                    Problems.Add(new FletCFallbackReason("FLETC1516",
                        $"The @symbol on line {at} needs one string, the C symbol: @symbol(\"geo_area_of_circle\")."));
                    continue;
                }
                symbol = name;
                line = at;
            }
            return (symbol, line);
        }

        private void Leave(string message) =>
            LeftOut.Add(new FletCFallbackReason("FLETC1518", message));

        private void ReadClass(ClassDeclarationSyntax type)
        {
            string name = type.Identifier.Text;
            if (type.IsStruct)
            {
                Leave($"The exported struct '{name}' (line {LineOf(type)}) is not in the C library: a struct is copied " +
                    "on every assignment, which a handle cannot be. Export a class, or a record of scalars, instead.");
                return;
            }
            Classes.Add(name);
            List<(StatementSyntax Member, IReadOnlyList<AnnotationStatementSyntax> Annotations)> members = [.. Annotated(type.Members)];
            int unnamed = members.Count(member => member.Member is ConstructorDeclarationSyntax { NameToken: null });
            Dictionary<string, int> named = new(StringComparer.Ordinal);
            foreach ((StatementSyntax member, _) in members)
            {
                string? key = member switch
                {
                    ConstructorDeclarationSyntax { NameToken: { } token } => token.Text,
                    FunctionDeclarationSyntax function => function.Identifier.Text,
                    _ => null
                };
                if (key is not null)
                    named[key] = named.GetValueOrDefault(key) + 1;
            }

            // A class without an init is still built with Point(), which crosses as <lib>_Point_new.
            if (unnamed == 0 && !type.IsAbstract)
            {
                AddMember($"{name}_new", $"the constructor '{name}()'", $"init {name}()", null, LineOf(type), null, 0,
                    $"(): {name} {{\n    return {name}();\n}}");
            }

            foreach ((StatementSyntax member, IReadOnlyList<AnnotationStatementSyntax> annotations) in members)
            {
                int anchor = annotations.Count > 0 ? annotations[0].Span.Start : member.Span.Start;
                string? documentation = DocumentationBefore(text, anchor);
                (string? symbol, int symbolLine) = SymbolOf(annotations);
                bool symbolUsed = false;
                int line = LineOf(member);
                switch (member)
                {
                    case ConstructorDeclarationSyntax constructor when !type.IsAbstract:
                    {
                        string? constructorName = constructor.NameToken?.Text;
                        string shown = constructorName is null
                            ? $"{name}({Parameters(constructor.Parameters)})"
                            : $"{name}.{constructorName}({Parameters(constructor.Parameters)})";
                        if (constructor.Parameters.Any(parameter => parameter.IsReference))
                        {
                            Leave($"The constructor '{shown}' (line {line}) is not in the C library: a 'ref' parameter " +
                                "has no C counterpart.");
                            break;
                        }
                        bool overloaded = constructorName is null ? unnamed > 1 : named[constructorName] > 1;
                        string stem = $"{name}_{constructorName ?? "new"}";
                        string call = constructorName is null ? name : $"{name}.{constructorName}";
                        AddMember(overloaded ? $"{stem}_{Suffix(constructor.Parameters)}" : stem,
                            $"the constructor '{shown}'", $"init {shown}", documentation, line, symbol, symbolLine,
                            $"({Parameters(constructor.Parameters)}): {name} {{\n    return {call}({Arguments(constructor.Parameters)});\n}}");
                        symbolUsed = true;
                        break;
                    }
                    case FunctionDeclarationSyntax method:
                        symbolUsed = ReadMethod(name, method, named[method.Identifier.Text] > 1, documentation, line,
                            symbol, symbolLine);
                        break;
                    case VariableDeclarationSyntax field when !field.IsPrivate:
                        ReadField(name, field, documentation, line);
                        break;
                }
                if (symbol is not null && !symbolUsed)
                {
                    Problems.Add(new FletCFallbackReason("FLETC1516",
                        $"The @symbol(\"{symbol}\") on line {symbolLine} names nothing a C library exports: it goes before " +
                        "a constructor or a method."));
                }
            }
        }

        private void ReadInterface(InterfaceDeclarationSyntax type)
        {
            string name = type.Identifier.Text;
            Classes.Add(name);
            List<(StatementSyntax Member, IReadOnlyList<AnnotationStatementSyntax> Annotations)> members = [.. Annotated(type.Members)];
            Dictionary<string, int> named = new(StringComparer.Ordinal);
            foreach ((StatementSyntax member, _) in members)
            {
                if (member is FunctionDeclarationSyntax function)
                    named[function.Identifier.Text] = named.GetValueOrDefault(function.Identifier.Text) + 1;
            }
            foreach ((StatementSyntax member, IReadOnlyList<AnnotationStatementSyntax> annotations) in members)
            {
                if (member is not FunctionDeclarationSyntax method)
                    continue;
                int anchor = annotations.Count > 0 ? annotations[0].Span.Start : member.Span.Start;
                (string? symbol, int symbolLine) = SymbolOf(annotations);
                ReadMethod(name, method, named[method.Identifier.Text] > 1, DocumentationBefore(text, anchor), LineOf(member),
                    symbol, symbolLine);
            }
        }

        /// <summary>A method or a static method; true when an <c>@symbol</c> before it was consumed.</summary>
        private bool ReadMethod(string type, FunctionDeclarationSyntax method, bool overloaded, string? documentation,
            int line, string? symbol, int symbolLine)
        {
            string methodName = method.Identifier.Text;
            string shown = $"{type}.{methodName}({Parameters(method.Parameters)})";
            string kind = method.IsStatic ? "static method" : "method";
            if (method.TypeParameters is not null || method.IsAsync || method.Parameters.Any(parameter => parameter.IsReference))
            {
                string why = method.TypeParameters is not null ? "it is generic, and a C symbol has one signature"
                    : method.IsAsync ? "it is async, and its Future cannot be awaited from C"
                    : "a 'ref' parameter has no C counterpart";
                Leave($"The {kind} '{shown}' (line {line}) is not in the C library: {why}.");
                return symbol is not null;
            }
            string returns = method.ReturnType is { } returnType && returnType.Name != "Void" ? $": {returnType.Name}" : "";
            string receiver = method.Parameters.Any(parameter => parameter.Identifier.Text == "self") ? "receiver" : "self";
            string parameters = method.IsStatic
                ? Parameters(method.Parameters)
                : string.Join(", ", [$"{receiver}: {type}", .. method.Parameters.Select(Parameter)]);
            string call = $"{(method.IsStatic ? type : receiver)}.{methodName}({Arguments(method.Parameters)})";
            string body = returns.Length == 0 ? $"    {call};" : $"    return {call};";
            string stem = $"{type}_{methodName}";
            AddMember(overloaded ? $"{stem}_{Suffix(method.Parameters)}" : stem, $"the {kind} '{shown}'",
                $"{(method.IsStatic ? "static fun" : "fun")} {shown}{returns}", documentation, line, symbol, symbolLine,
                $"({parameters}){returns} {{\n{body}\n}}");
            return true;
        }

        /// <summary>A public field: a getter, and a setter unless it is readonly or const.</summary>
        private void ReadField(string type, VariableDeclarationSyntax field, string? documentation, int line)
        {
            string fieldName = field.Identifier.Text;
            string shown = $"{type}.{fieldName}";
            if (field.Type is null)
            {
                Leave($"The field '{shown}' (line {line}) is not in the C library: it has no declared type, and its " +
                    "getter needs one. Write its type: var count: Int = 0.");
                return;
            }
            string fieldType = field.Type.Name;
            string owner = field.IsStatic ? type : "self";
            string receiver = field.IsStatic ? "" : $"self: {type}";
            AddMember($"{type}_get_{fieldName}", $"the getter of the field '{shown}'",
                $"{(field.IsStatic ? "static " : "")}{shown}: {fieldType}, read", documentation, line, null, 0,
                $"({receiver}): {fieldType} {{\n    return {owner}.{fieldName};\n}}");
            bool mutable = field.Keyword?.Kind == SyntaxKind.VarKeyword && !field.IsReadonly;
            if (mutable)
            {
                string parameters = field.IsStatic ? $"value: {fieldType}" : $"self: {type}, value: {fieldType}";
                AddMember($"{type}_set_{fieldName}", $"the setter of the field '{shown}'",
                    $"{(field.IsStatic ? "static " : "")}{shown}: {fieldType}, written", null, line, null, 0,
                    $"({parameters}) {{\n    {owner}.{fieldName} = value;\n}}");
            }
        }

        private void AddMember(string memberSymbol, string description, string signature, string? documentation,
            int line, string? symbol, int symbolLine, string declaration)
        {
            string glue = $"{GluePrefix}{_glue++}";
            Glue.Append("fun ").Append(glue).Append(declaration).Append("\n\n");
            Members.Add(new FletCLibraryExport(glue, documentation, line)
            {
                Symbol = symbol,
                SymbolLine = symbolLine,
                MemberSymbol = memberSymbol,
                Description = description,
                Signature = signature
            });
        }

        private static string Parameter(ParameterSyntax parameter) =>
            parameter.Type is { } type ? $"{parameter.Identifier.Text}: {type.Name}" : parameter.Identifier.Text;

        private static string Parameters(IReadOnlyList<ParameterSyntax> parameters) =>
            string.Join(", ", parameters.Select(Parameter));

        private static string Arguments(IReadOnlyList<ParameterSyntax> parameters) =>
            string.Join(", ", parameters.Select(parameter => parameter.Identifier.Text));

        /// <summary>An overload's readable suffix, by the rule the module's own overloads follow.</summary>
        private static string Suffix(IReadOnlyList<ParameterSyntax> parameters) =>
            FletOverloadNames.ReadableSuffix("x(" + string.Join(",", parameters.Select(parameter =>
                (parameter.Type?.Name ?? "Any").Replace(" ", string.Empty, StringComparison.Ordinal))) + ")")!;
    }

    /// <summary>The bytecode name of one member of an overload set, as the compiler forms it.</summary>
    private static string OverloadName(FunctionDeclarationSyntax function) =>
        $"{function.Identifier.Text}(" + string.Join(",", function.Parameters.Select(parameter =>
            (parameter.IsReference ? "ref " : string.Empty) +
            (parameter.Type?.Name ?? "Any").Replace(" ", string.Empty, StringComparison.Ordinal))) + ")";

    /// <summary>
    /// The <c>///</c> lines directly above <paramref name="position"/>'s line, joined; a blank line or any other
    /// line ends the block, as the language server reads a <c>.fleti</c>'s.
    /// </summary>
    private static string? DocumentationBefore(SourceText text, int position)
    {
        int line = text.GetPosition(position).Line - 1;
        List<string> lines = [];
        for (int index = line - 1; index >= 0; index--)
        {
            string content = LineText(text, index).Trim();
            if (!content.StartsWith("///", StringComparison.Ordinal))
                break;
            lines.Add(content[3..].Trim());
        }
        if (lines.Count == 0)
            return null;
        lines.Reverse();
        return string.Join('\n', lines);
    }

    /// <summary>A <c>///</c> block that opens the file and is followed by a blank line: the module's own comment.</summary>
    private static string? ModuleDocumentationOf(SourceText text)
    {
        List<string> lines = [];
        int index = 0;
        for (; index < text.LineCount; index++)
        {
            string content = LineText(text, index).Trim();
            if (!content.StartsWith("///", StringComparison.Ordinal))
                break;
            lines.Add(content[3..].Trim());
        }
        if (lines.Count == 0 || index >= text.LineCount || LineText(text, index).Trim().Length != 0)
            return null;
        return string.Join('\n', lines);
    }

    private static string LineText(SourceText text, int lineIndex) =>
        text.GetText(TextSpan.FromBounds(text.GetLineStart(lineIndex), text.GetLineEnd(lineIndex)));

    /// <summary>A comment's text made safe inside a C block comment.</summary>
    internal static string ForComment(string text)
    {
        StringBuilder builder = new(text.Length);
        foreach (char character in text)
            builder.Append(character is '\r' or '\t' ? ' ' : character);
        return builder.ToString().Replace("*/", "* /", StringComparison.Ordinal);
    }
}
