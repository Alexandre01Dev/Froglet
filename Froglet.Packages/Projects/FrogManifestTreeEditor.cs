using System.Text;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Packages.Projects;

/// <summary>
/// Edits of the project block that touch only what they change. Each edit parses the text with
/// <see cref="FletManifestSyntax"/> and splices the spans of the entries it changes: comments, blank lines, the order
/// of entries, alignment and line endings stay as they were written. A new entry is written on a line of its own, at
/// the indentation of its neighbours, after the last entry that comes before it in <see cref="CanonicalOrder"/>.
/// </summary>
internal static class FrogManifestTreeEditor
{
    /// <summary>The order new top-level entries are placed in: an entry goes after the last one listed before it.</summary>
    public static IReadOnlyList<string> CanonicalOrder { get; } =
    [
        "version", "froglet", "description", "license", "authors", "repository", "homepage", "keywords", "registry", "edition",
        "targets", "platforms", "startup", "include", "forbid", "capabilities", "grant", "capability", "native",
        "extensions", "features", "dependencies", "upstream", "blackbox", "app", "ios", "android", "macos", "windows",
        "linux", "mods"
    ];

    /// <summary>Reads <paramref name="text"/> as a project block; a file that is not one, or has errors, is refused.</summary>
    public static FletManifestDocument Parse(string text, string fileName)
    {
        if (!FletManifestSyntax.IsBlock(text))
        {
            throw new FrogProjectException(
                $"{fileName} is written in the old line format.",
                "Convert it first with frog migrate: it keeps every comment, then frog config can edit it.");
        }
        DiagnosticBag diagnostics = new();
        FletManifestDocument? document = FletManifestSyntax.Parse(SourceText.From(text, fileName), diagnostics);
        Diagnostic? error = diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        if (document is null || error is not null)
        {
            string where = error is null ? "" : $" (line {error.Position.Line}, {error.Code}: {error.Message})";
            throw new FrogProjectException($"{fileName} cannot be read{where}.",
                "Fix the manifest by hand first: settings are only changed in a file that reads.");
        }
        return document;
    }

    // ───────────────────────────── reading ─────────────────────────────

    public static FletManifestEntrySyntax? Property(IReadOnlyList<FletManifestEntrySyntax> entries, string key) =>
        entries.FirstOrDefault(entry => entry.Shape == FletManifestEntryShape.Property && entry.Key.Text == key);

    public static FletManifestEntrySyntax? Block(IReadOnlyList<FletManifestEntrySyntax> entries, string key) =>
        entries.FirstOrDefault(entry => entry.Shape == FletManifestEntryShape.Block && entry.Key.Text == key &&
                                        entry.Arguments.Count == 0);

    public static IEnumerable<FletManifestEntrySyntax> Statements(IReadOnlyList<FletManifestEntrySyntax> entries, string keyword) =>
        entries.Where(entry => entry.Shape == FletManifestEntryShape.Statement && entry.Key.Text == keyword);

    /// <summary>A value's words: a list's items, or the value itself.</summary>
    public static IReadOnlyList<string> Words(FletManifestValue value) =>
        value.Kind == FletManifestValueKind.List ? value.Items.Select(item => item.Text).ToList() : [value.Text];

    // ───────────────────────────── literals ─────────────────────────────

    /// <summary>A Froglet string literal: <c>"a \"b\" \$c"</c>.</summary>
    public static string Quote(string text)
    {
        StringBuilder builder = new("\"");
        foreach (char character in text)
        {
            builder.Append(character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '$' => "\\$",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => character.ToString()
            });
        }
        return builder.Append('"').ToString();
    }

    /// <summary>A list literal: <c>["a", "b"]</c>, or <c>[portrait, landscape]</c> for names.</summary>
    public static string List(IEnumerable<string> items, bool names) =>
        "[" + string.Join(", ", items.Select(item => names ? item : Quote(item))) + "]";

    // ───────────────────────────── edits ─────────────────────────────

    /// <summary>Sets the name after <c>project</c>.</summary>
    public static string SetName(string text, FletManifestDocument document, string name) =>
        document.Name is { } existing
            ? Splice(text, existing.Span, name)
            : Splice(text, new TextSpan(document.ProjectKeyword.End, 0), " " + name);

    /// <summary>
    /// Sets <c>key = value</c> at the top level (<paramref name="owner"/> null) or inside the block
    /// <paramref name="owner"/>, which is created when missing.
    /// </summary>
    public static string SetProperty(string text, FletManifestDocument document, string? owner, string key, string value)
    {
        if (owner is null)
        {
            if (Property(document.Entries, key) is { Value: { } current })
                return Splice(text, current.Span, value);
            return InsertTopLevel(text, document, key, $"{key} = {value}");
        }
        FletManifestEntrySyntax? block = Block(document.Entries, owner);
        if (block is null)
            return InsertTopLevel(text, document, owner, BlockText(text, document, owner, [$"{key} = {value}"]));
        if (Property(block.Entries, key) is { Value: { } inside })
            return Splice(text, inside.Span, value);
        return InsertInBlock(text, block, $"{key} = {value}");
    }

    /// <summary>Removes <c>key = …</c>; a block left empty (and without a comment) goes with it.</summary>
    public static string RemoveProperty(string text, FletManifestDocument document, string? owner, string key)
    {
        if (owner is null)
            return Property(document.Entries, key) is { } entry ? RemoveEntry(text, entry) : text;
        FletManifestEntrySyntax? block = Block(document.Entries, owner);
        if (block is null || Property(block.Entries, key) is not { } property)
            return text;
        if (block.Entries.Count == 1 && IsBlank(text, block, property))
            return RemoveEntry(text, block);
        return RemoveEntry(text, property);
    }

    /// <summary>
    /// Replaces the statements of <paramref name="keyword"/> that <paramref name="selected"/> accepts by one statement
    /// per element of <paramref name="arguments"/> (each the text after the keyword): the first ones are rewritten in
    /// place, the extra ones removed, the missing ones added after the last.
    /// </summary>
    public static string ReplaceStatements(string text, FletManifestDocument document, string keyword,
        Func<FletManifestEntrySyntax, bool> selected, IReadOnlyList<string> arguments)
    {
        List<FletManifestEntrySyntax> statements = Statements(document.Entries, keyword).Where(selected).ToList();
        // Edits from the end, so the spans read before stay right.
        List<(TextSpan Span, string Text)> splices = [];
        for (int index = 0; index < statements.Count; index++)
        {
            FletManifestEntrySyntax statement = statements[index];
            if (index < arguments.Count)
            {
                TextSpan span = statement.Arguments.Count == 0
                    ? new TextSpan(statement.Key.Span.End, 0)
                    : TextSpan.FromBounds(statement.Arguments[0].Span.Start, statement.Arguments[^1].Span.End);
                splices.Add((span, statement.Arguments.Count == 0 ? " " + arguments[index] : arguments[index]));
            }
            else
            {
                splices.Add((RemovalSpan(text, statement), ""));
            }
        }
        if (arguments.Count > statements.Count)
        {
            IEnumerable<string> added = arguments.Skip(statements.Count).Select(argument => $"{keyword} {argument}");
            if (statements.Count > 0)
            {
                int end = LineEnd(text, statements[^1].Span.End);
                string indent = IndentOf(text, statements[^1].Span.Start);
                string newline = NewLine(text);
                splices.Add((new TextSpan(end, 0), string.Concat(added.Select(line => newline + indent + line))));
            }
            else
            {
                // Inserted through the top-level placement, after the rest is done.
                string result = ApplySplices(text, splices);
                FletManifestDocument reparsed = Parse(result, "project.pad");
                foreach (string line in added)
                {
                    result = InsertTopLevel(result, reparsed, keyword, line);
                    reparsed = Parse(result, "project.pad");
                }
                return result;
            }
        }
        return ApplySplices(text, splices);
    }

    /// <summary>Sets <c>name = value</c> in the block <paramref name="block"/> (<c>dependencies</c>), created when missing.</summary>
    public static string SetEntry(string text, FletManifestDocument document, string block, string name, string value) =>
        SetProperty(text, document, block, name, value);

    // ───────────────────────────── splicing ─────────────────────────────

    private static string InsertTopLevel(string text, FletManifestDocument document, string key, string entryText)
    {
        int rank = Rank(key);
        FletManifestEntrySyntax? anchor = document.Entries.LastOrDefault(entry => Rank(entry.Key.Text) <= rank);
        string newline = NewLine(text);
        if (anchor is not null)
        {
            int end = LineEnd(text, anchor.Span.End);
            return Splice(text, new TextSpan(end, 0), newline + IndentOf(text, anchor.Span.Start) + entryText);
        }
        if (document.Entries.Count > 0)
        {
            FletManifestEntrySyntax first = document.Entries[0];
            int start = LineStart(text, first.Span.Start);
            return Splice(text, new TextSpan(start, 0), IndentOf(text, first.Span.Start) + entryText + newline);
        }
        return InsertIntoEmpty(text, document.OpenBrace, document.CloseBrace, LineIndent(text, document.ProjectKeyword.Start),
            entryText);
    }

    private static string InsertInBlock(string text, FletManifestEntrySyntax block, string entryText)
    {
        if (block.Entries.Count == 0)
            return InsertIntoEmpty(text, block.OpenBrace!.Value, block.CloseBrace, LineIndent(text, block.Span.Start), entryText);
        FletManifestEntrySyntax last = block.Entries[^1];
        bool inline = block.CloseBrace is { } close && LineStart(text, close.Start) == LineStart(text, block.OpenBrace!.Value.Start);
        if (inline)
            return Splice(text, new TextSpan(last.Span.End, 0), ", " + entryText);
        int end = LineEnd(text, last.Span.End);
        return Splice(text, new TextSpan(end, 0), NewLine(text) + IndentOf(text, last.Span.Start) + entryText);
    }

    /// <summary>Puts the first entry in <c>{ }</c>: on its own line, one level deeper than the line holding the brace.</summary>
    private static string InsertIntoEmpty(string text, TextSpan open, TextSpan? close, string outerIndent, string entryText)
    {
        string newline = NewLine(text);
        string indent = outerIndent + Unit(text);
        if (close is { } brace && LineStart(text, brace.Start) == LineStart(text, open.Start))
        {
            // { } on one line: open it.
            return Splice(text, TextSpan.FromBounds(open.End, brace.Start), newline + indent + entryText + newline + outerIndent);
        }
        int at = close is { } c ? LineStart(text, c.Start) : text.Length;
        return Splice(text, new TextSpan(at, 0), indent + entryText + newline);
    }

    private static string BlockText(string text, FletManifestDocument document, string owner, IReadOnlyList<string> lines)
    {
        string newline = NewLine(text);
        string outer = document.Entries.Count > 0 ? IndentOf(text, document.Entries[0].Span.Start) : Unit(text);
        StringBuilder builder = new($"{owner} {{");
        foreach (string line in lines)
            builder.Append(newline).Append(outer).Append(Unit(text)).Append(line);
        return builder.Append(newline).Append(outer).Append('}').ToString();
    }

    private static string RemoveEntry(string text, FletManifestEntrySyntax entry) => Splice(text, RemovalSpan(text, entry), "");

    /// <summary>
    /// What removing <paramref name="entry"/> takes: its whole lines when nothing else is on them (its own trailing
    /// comment goes with it), else the entry and one separator next to it.
    /// </summary>
    private static TextSpan RemovalSpan(string text, FletManifestEntrySyntax entry)
    {
        int lineStart = LineStart(text, entry.Span.Start);
        bool aloneBefore = text.AsSpan(lineStart, entry.Span.Start - lineStart).IsWhiteSpace();
        int after = SkipBlanks(text, entry.Span.End);
        bool separatorAfter = after < text.Length && text[after] is ',' or ';';
        int rest = separatorAfter ? SkipBlanks(text, after + 1) : after;
        bool aloneAfter = rest >= text.Length || text[rest] is '\r' or '\n' ||
                          (rest + 1 < text.Length && text[rest] == '/' && text[rest + 1] == '/');
        if (aloneBefore && aloneAfter)
        {
            int end = LineEnd(text, entry.Span.End);
            if (end < text.Length && text[end] == '\r')
                end++;
            if (end < text.Length && text[end] == '\n')
                end++;
            return TextSpan.FromBounds(lineStart, end);
        }
        // Among other entries on the line: the entry and the separator after it, or else the one before it.
        if (separatorAfter)
            return TextSpan.FromBounds(entry.Span.Start, rest);
        int before = entry.Span.Start;
        while (before > 0 && text[before - 1] is ' ' or '\t')
            before--;
        if (before > 0 && text[before - 1] is ',' or ';')
            return TextSpan.FromBounds(before - 1, entry.Span.End);
        return entry.Span;
    }

    private static int SkipBlanks(string text, int index)
    {
        while (index < text.Length && text[index] is ' ' or '\t')
            index++;
        return index;
    }

    private static bool IsBlank(string text, FletManifestEntrySyntax block, FletManifestEntrySyntax only)
    {
        if (block.OpenBrace is not { } open || block.CloseBrace is not { } close)
            return false;
        string inside = text[open.End..only.Span.Start] + text[only.Span.End..close.Start];
        return !inside.Contains("//", StringComparison.Ordinal) && !inside.Contains("/*", StringComparison.Ordinal);
    }

    private static int Rank(string key)
    {
        int index = -1;
        for (int i = 0; i < CanonicalOrder.Count; i++)
        {
            if (CanonicalOrder[i] == key)
                index = i;
        }
        return index < 0 ? CanonicalOrder.Count : index;
    }

    private static string Splice(string text, TextSpan span, string replacement) =>
        string.Concat(text.AsSpan(0, span.Start), replacement, text.AsSpan(span.End));

    private static string ApplySplices(string text, List<(TextSpan Span, string Text)> splices)
    {
        foreach ((TextSpan span, string replacement) in splices.OrderByDescending(splice => splice.Span.Start))
            text = Splice(text, span, replacement);
        return text;
    }

    private static int LineStart(string text, int position)
    {
        int index = position;
        while (index > 0 && text[index - 1] != '\n')
            index--;
        return index;
    }

    /// <summary>The end of the line holding <paramref name="position"/>, before its line break.</summary>
    private static int LineEnd(string text, int position)
    {
        int index = text.IndexOf('\n', position);
        if (index < 0)
            return text.Length;
        return index > 0 && text[index - 1] == '\r' ? index - 1 : index;
    }

    /// <summary>The blanks before <paramref name="position"/> on its line, when only blanks precede it; else the line's indentation.</summary>
    private static string IndentOf(string text, int position) => LineIndent(text, position);

    private static string LineIndent(string text, int position)
    {
        int start = LineStart(text, position);
        int end = start;
        while (end < text.Length && text[end] is ' ' or '\t')
            end++;
        return text[start..end];
    }

    /// <summary>One level of indentation as the file writes it: a tab, or 4 spaces.</summary>
    private static string Unit(string text) => text.Contains("\n\t", StringComparison.Ordinal) ? "\t" : "    ";

    private static string NewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}
