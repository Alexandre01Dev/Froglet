using System.Text;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.C;

/// <summary>One <c>export fun</c> of the module a library is built from, as its source declares it.</summary>
/// <param name="Name">The function's Froglet name.</param>
/// <param name="Documentation">Its <c>///</c> comment, one line per line, or null.</param>
/// <param name="Line">The 1-based line of its <c>export</c> keyword.</param>
/// <param name="IsGeneric">Whether it declares type parameters, which a C symbol cannot take.</param>
/// <param name="IsAsync">Whether it is <c>async</c>, whose result is a Future no C caller could await.</param>
/// <param name="IsExtern">Whether it is an <c>export extern</c>: a C function already, not Froglet to wrap.</param>
public sealed record FletCLibraryExport(
    string Name, string? Documentation, int Line, bool IsGeneric = false, bool IsAsync = false, bool IsExtern = false);

/// <summary>
/// What a module exports to C, read from its syntax: the bytecode keeps no trace of <c>export</c>, and the doc
/// comments the generated header carries exist only in the source.
/// </summary>
/// <param name="Functions">Every <c>export fun</c>, in source order.</param>
/// <param name="TypeDocumentation">The <c>///</c> comment of each record and enum the module declares, by name.</param>
/// <param name="ModuleDocumentation">A <c>///</c> block at the top of the file, before a blank line, or null.</param>
public sealed record FletCLibraryExports(
    IReadOnlyList<FletCLibraryExport> Functions,
    IReadOnlyDictionary<string, string> TypeDocumentation,
    string? ModuleDocumentation)
{
    /// <summary>The exports of the module <paramref name="tree"/> is the syntax of.</summary>
    public static FletCLibraryExports FromSyntax(SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        SourceText text = tree.Text;
        List<FletCLibraryExport> functions = [];
        Dictionary<string, string> types = new(StringComparer.Ordinal);
        // A function declared several times is an overload set, and each member's bytecode name carries its
        // parameter types (FROGLET_SPEC.md §10): area(Circle). The export is matched by that name.
        Dictionary<string, int> declared = new(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            if ((statement is ExportDeclarationSyntax wrapped ? wrapped.Declaration : statement) is FunctionDeclarationSyntax counted)
                declared[counted.Identifier.Text] = declared.GetValueOrDefault(counted.Identifier.Text) + 1;
        }
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            string? documentation = DocumentationBefore(text, statement.Span.Start);
            switch (declaration)
            {
                case FunctionDeclarationSyntax function when statement is ExportDeclarationSyntax:
                    functions.Add(new FletCLibraryExport(
                        declared[function.Identifier.Text] > 1
                            ? OverloadName(function)
                            : function.Identifier.Text,
                        documentation,
                        text.GetPosition(statement.Span.Start).Line,
                        IsGeneric: function.TypeParameters is not null,
                        IsAsync: function.IsAsync,
                        IsExtern: function.ExternKeyword is not null));
                    break;
                case RecordDeclarationSyntax record when documentation is not null:
                    types.TryAdd(record.Identifier.Text, documentation);
                    break;
                case EnumDeclarationSyntax enumeration when documentation is not null:
                    types.TryAdd(enumeration.Identifier.Text, documentation);
                    break;
                case ClassDeclarationSyntax type when documentation is not null:
                    types.TryAdd(type.Identifier.Text, documentation);
                    break;
            }
        }

        return new FletCLibraryExports(functions, types, ModuleDocumentationOf(text));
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
