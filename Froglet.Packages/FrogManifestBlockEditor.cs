using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Packages;

/// <summary>
/// The edits of <see cref="FrogManifestEditor"/> on a project block (Docs/MANIFEST.md): each one replaces, inserts or
/// removes a span of the text, so comments, order, blank lines and line endings stay as the user wrote them.
/// </summary>
internal static class FrogManifestBlockEditor
{
    private const string Indent = "    ";

    private static FletManifestDocument Parse(string text)
    {
        DiagnosticBag diagnostics = new();
        FletManifestDocument? document = FletManifestSyntax.Parse(SourceText.From(text, FletProjectManifest.DefaultFileName), diagnostics);
        if (document is null || document.CloseBrace is null || diagnostics.Count > 0)
        {
            throw new FrogPackageException($"{FletProjectManifest.DefaultFileName} cannot be edited while its project block has errors: " +
                string.Join(" ; ", diagnostics.Select(diagnostic => $"line {diagnostic.Position.Line}: {diagnostic.Message}")));
        }
        return document;
    }

    /// <summary>The block that lists what the project uses: <c>dependencies</c>, or a pack's <c>packages</c> (Docs/DESIGN-PACKS.md).</summary>
    private static string DependencyKey(FletManifestDocument document) =>
        document.IsPack ? FletPackManifest.PackagesKey : "dependencies";

    private static IEnumerable<FletManifestEntrySyntax> DependencyBlocks(FletManifestDocument document) =>
        document.Entries.Where(entry => entry.Key.Text == DependencyKey(document) && entry.Shape == FletManifestEntryShape.Block);

    public static string SetDependency(string text, string name, string range) =>
        SetEntry(text, name, null, FletManifestMigration.Quote(range));

    /// <summary>
    /// Writes <c>name { version = "…", registry = work }</c>, or <c>name { path = "…" }</c> when <paramref name="path"/>
    /// is given, replacing whatever entry the name had.
    /// </summary>
    public static string SetDependencyBlock(string text, string name, string? range, string? registry, string? path)
    {
        List<string> keys = [];
        if (path is not null)
            keys.Add($"path = {FletManifestMigration.Quote(path)}");
        if (range is not null)
            keys.Add($"version = {FletManifestMigration.Quote(range)}");
        if (registry is not null)
            keys.Add($"registry = {registry}");
        return SetEntry(text, name, "{ " + string.Join(", ", keys) + " }", null);
    }

    private static string SetEntry(string text, string name, string? block, string? value)
    {
        FletManifestDocument document = Parse(text);
        string entry = block is not null ? $"{Key(name)} {block}" : $"{Key(name)} = {value}";
        foreach (FletManifestEntrySyntax dependencies in DependencyBlocks(document))
        {
            foreach (FletManifestEntrySyntax child in dependencies.Entries)
            {
                if (child.Key.Text != name)
                    continue;
                // A scalar keeps its key and comments: only the value changes. Any other change rewrites the entry.
                if (block is null && child.Value is not null)
                    return Replace(text, child.Value.Span, value!);
                return Replace(text, child.Span, entry);
            }
        }

        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        FletManifestEntrySyntax? last = DependencyBlocks(document).LastOrDefault();
        if (last is { CloseBrace: { } close })
        {
            if (SameLine(text, last.OpenBrace!.Value.Start, close.Start))
            {
                // dependencies { json = "^1.2.0" }  ->  dependencies { json = "^1.2.0", text = "1.0.0" }
                int insertAt = TrimBackwards(text, close.Start);
                string separator = last.Entries.Count == 0 ? " " : ", ";
                return text.Insert(insertAt, separator + entry + (insertAt == close.Start ? " " : ""));
            }
            // A block over several lines: a new line before the closing brace, indented like the entry above it.
            string indent = last.Entries.Count > 0
                ? IndentOf(text, last.Entries[^1].Span.Start)
                : IndentOf(text, last.Span.Start) + Indent;
            int lineStart = LineStart(text, close.Start);
            if (IsBlank(text, lineStart, close.Start))
                return text.Insert(lineStart, indent + entry + newline);
            return text.Insert(close.Start, newline + indent + entry + newline + IndentOf(text, last.Span.Start));
        }

        // No dependencies yet: a one-line block at the end of the project.
        int projectClose = document.CloseBrace!.Value.Start;
        int closeLine = LineStart(text, projectClose);
        string added = $"{DependencyKey(document)} {{ {entry} }}";
        if (IsBlank(text, closeLine, projectClose) && closeLine > 0)
            return text.Insert(closeLine, Indent + added + newline);
        int end = TrimBackwards(text, projectClose);
        return text[..end] + newline + Indent + added + newline + text[projectClose..];
    }

    /// <summary>
    /// Adds <paramref name="name"/> to the top-level list <paramref name="key"/> (<c>syntax = [pool]</c> →
    /// <c>syntax = [pool, acme.units]</c>), writing <c>key = [name]</c> before the project's closing brace when there is
    /// none. A name already listed leaves the text as it is.
    /// </summary>
    public static string AddToList(string text, string key, string name)
    {
        FletManifestDocument document = Parse(text);
        FletManifestEntrySyntax? entry = document.Entries.LastOrDefault(candidate =>
            candidate.Key.Text == key && candidate.Shape == FletManifestEntryShape.Property);
        if (entry?.Value is { Kind: FletManifestValueKind.List } list)
        {
            if (list.Items.Any(item => item.Text == name))
                return text;
            int close = list.Span.End - 1;
            int insertAt = TrimBackwards(text, close);
            return text.Insert(insertAt, (list.Items.Count == 0 ? "" : ", ") + Key(name));
        }
        if (entry?.Value is { } single)
            return single.Text == name ? text : Replace(text, single.Span, $"[{single.Text}, {Key(name)}]");

        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int projectClose = document.CloseBrace!.Value.Start;
        int closeLine = LineStart(text, projectClose);
        string added = $"{key} = [{Key(name)}]";
        if (IsBlank(text, closeLine, projectClose) && closeLine > 0)
            return text.Insert(closeLine, Indent + added + newline);
        int end = TrimBackwards(text, projectClose);
        return text[..end] + newline + Indent + added + newline + text[projectClose..];
    }

    public static string RemoveDependency(string text, string name, out bool removed)
    {
        removed = false;
        FletManifestDocument document = Parse(text);
        foreach (FletManifestEntrySyntax block in DependencyBlocks(document))
        {
            for (int index = 0; index < block.Entries.Count; index++)
            {
                FletManifestEntrySyntax child = block.Entries[index];
                if (child.Key.Text != name)
                    continue;
                removed = true;
                int open = block.OpenBrace!.Value.End, close = block.CloseBrace!.Value.Start;
                if (block.Entries.Count == 1 && SameLine(text, open, close) && !HasComment(text, open, close))
                {
                    // dependencies { json = "^1.2.0" }  ->  dependencies { }: the block stays, as frog new writes it.
                    return text[..open] + " " + text[close..];
                }
                return RemoveSpan(text, child.Span);
            }
        }
        return text;
    }

    /// <summary>
    /// Renames a dependency in every <c>dependencies</c> block (<c>paged_map = "^0.1"</c> →
    /// <c>frogengine.paged_map = "^0.1"</c>): only the key's span changes, so its value, comment and place stay.
    /// </summary>
    public static string RenameDependency(string text, string from, string to, out bool renamed)
    {
        renamed = false;
        FletManifestDocument document = Parse(text);
        List<TextSpan> keys = [];
        foreach (FletManifestEntrySyntax block in DependencyBlocks(document))
            keys.AddRange(block.Entries.Where(child => child.Key.Text == from).Select(child => child.Key.Span));
        // From the end, so that each span is still where the parse found it.
        foreach (TextSpan span in keys.OrderByDescending(span => span.Start))
        {
            text = Replace(text, span, Key(to));
            renamed = true;
        }
        return text;
    }

    /// <summary>The project's name (<c>project paged_list {</c> → <c>project frogengine.paged_list {</c>).</summary>
    public static string SetName(string text, string name, out bool changed)
    {
        FletManifestDocument document = Parse(text);
        changed = document.Name is { } current && current.Text != name;
        return changed ? Replace(text, document.Name!.Span, Key(name)) : text;
    }

    /// <summary>Removes an entry: its whole line (with its trailing comment) when it is alone on it, else the entry
    /// and one separator beside it.</summary>
    private static string RemoveSpan(string text, TextSpan span)
    {
        int lineStart = LineStart(text, span.Start);
        int lineEnd = LineEnd(text, span.End);
        string after = text[span.End..lineEnd].Trim();
        if (IsBlank(text, lineStart, span.Start) && (after.Length == 0 || after.StartsWith("//", StringComparison.Ordinal)))
        {
            int next = lineEnd;
            if (next < text.Length && text[next] == '\r')
                next++;
            if (next < text.Length && text[next] == '\n')
                next++;
            return text.Remove(lineStart, next - lineStart);
        }

        int end = span.End;
        int skip = end;
        while (skip < text.Length && text[skip] is ' ' or '\t')
            skip++;
        if (skip < text.Length && text[skip] is ',' or ';')
        {
            end = skip + 1;
            while (end < text.Length && text[end] is ' ' or '\t')
                end++;
            return text.Remove(span.Start, end - span.Start);
        }
        int start = span.Start;
        int back = TrimBackwards(text, start);
        if (back > 0 && text[back - 1] is ',' or ';')
            start = back - 1;
        return text.Remove(start, span.End - start);
    }

    private static string Key(string name) =>
        FletManifestMigration.IsBareName(name) ? name : FletManifestMigration.Quote(name);

    private static string Replace(string text, TextSpan span, string value) =>
        text[..span.Start] + value + text[span.End..];

    private static bool SameLine(string text, int first, int second) =>
        text.IndexOfAny(['\r', '\n'], first, second - first) < 0;

    private static int LineStart(string text, int position)
    {
        int index = position;
        while (index > 0 && text[index - 1] is not '\n' and not '\r')
            index--;
        return index;
    }

    private static int LineEnd(string text, int position)
    {
        int index = text.IndexOfAny(['\r', '\n'], position);
        return index < 0 ? text.Length : index;
    }

    private static bool IsBlank(string text, int start, int end) =>
        text.AsSpan(start, end - start).IsWhiteSpace();

    private static string IndentOf(string text, int position)
    {
        int start = LineStart(text, position);
        int end = start;
        while (end < text.Length && text[end] is ' ' or '\t')
            end++;
        return text[start..end];
    }

    private static int TrimBackwards(string text, int position)
    {
        while (position > 0 && text[position - 1] is ' ' or '\t')
            position--;
        return position;
    }

    private static bool HasComment(string text, int start, int end)
    {
        string inner = text[start..end];
        return inner.Contains("//", StringComparison.Ordinal) || inner.Contains("/*", StringComparison.Ordinal);
    }
}
