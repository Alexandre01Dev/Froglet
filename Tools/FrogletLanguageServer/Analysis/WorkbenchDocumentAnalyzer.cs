using System.Runtime.CompilerServices;
using Froglet.Hosting;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>An outline entry of a language other than Froglet.</summary>
public sealed record LanguageSymbol(string Name, string Kind, string? Detail, TextSpan Span, TextSpan NameSpan,
    IReadOnlyList<LanguageSymbol> Children);

/// <summary>
/// The navigation an analyzer other than Froglet's may offer besides <see cref="IDocumentLanguageAnalyzer"/>: outline,
/// folding, definition, references and rename, inside the one document.
/// </summary>
public interface IDocumentLanguageNavigation
{
    IReadOnlyList<LanguageSymbol> Symbols(TextDocumentState document, ResolvedLanguage language);

    /// <summary>Folding ranges, in zero-based lines.</summary>
    IReadOnlyList<(int StartLine, int EndLine)> Folding(TextDocumentState document, ResolvedLanguage language);

    TextSpan? Definition(TextDocumentState document, ResolvedLanguage language, int offset);

    IReadOnlyList<TextSpan> References(TextDocumentState document, ResolvedLanguage language, int offset, bool includeDeclaration);

    /// <summary>The spans a rename rewrites, or why it is refused.</summary>
    (IReadOnlyList<TextSpan> Edits, string? Problem) Rename(TextDocumentState document, ResolvedLanguage language, int offset, string newName);
}

/// <summary>
/// The analyzer of languages declared as data (<c>"analyzer": "workbench"</c>, Docs/DESIGN-LANG-WORKBENCH.md §6). The
/// language's .fgram declaration gives the syntax, names and outline; the holes are Froglet, answered by Froglet's
/// own features on the lowered module through its source map; the lowered module is compiled as frog compiles it, and
/// its diagnostics are moved back into the document.
/// </summary>
public sealed class WorkbenchDocumentAnalyzer(FrogletAnalyzer froglet) : IDocumentLanguageAnalyzer, IDocumentLanguageNavigation
{
    /// <summary>Documents longer than this are not analysed (the lowering is linear, but has no reason to be unbounded).</summary>
    public const int MaximumLength = 2 * 1024 * 1024;

    private readonly ConditionalWeakTable<TextDocumentState, LoweredHolder> _lowered = new();

    public string Id => "workbench";

    private sealed class LoweredHolder(LoweredDocument document, LanguageDeclaration declaration)
    {
        public LoweredDocument Document { get; } = document;

        public LanguageDeclaration Declaration { get; } = declaration;
    }

    /// <summary>The workbench entry a registry entry stands for: its id, folder, declaration and extensions.</summary>
    public static WorkbenchLanguageEntry? EntryOf(LanguageManifest manifest)
    {
        if (manifest.WorkbenchGrammar is null || manifest.ManifestPath is null)
            return null;
        string folder = Path.GetDirectoryName(Path.GetFullPath(manifest.ManifestPath))!;
        return new WorkbenchLanguageEntry(manifest.Id, folder, Path.Combine(folder, manifest.WorkbenchGrammar), manifest.Extensions);
    }

    /// <summary>
    /// Lets the Froglet files of the workspace include the files of the registry's workbench languages
    /// (<c>include "tavern.dlg" as tavern;</c>), as frog does.
    /// </summary>
    public static void Configure(FletHostBuilder builder, LanguageRegistry registry)
    {
        WorkbenchLanguageEntry[] entries = registry.Entries
            .Where(entry => entry.Analyzer == "workbench" && entry.Project is null)
            .Select(EntryOf)
            .OfType<WorkbenchLanguageEntry>()
            .ToArray();
        WorkbenchSourceModuleProvider provider = new(entries);
        if (provider.Extensions.Count > 0)
            builder.AddSourceModuleProvider(provider);
    }

    private (LoweredDocument? Document, string? Problem) Lower(TextDocumentState document, ResolvedLanguage language)
    {
        if (document.Content.Length > MaximumLength)
            return (null, null);
        WorkbenchLanguageEntry? entry = EntryOf(language.Entry) ?? EntryOf(language.Root);
        if (entry is null)
            return (null, $"the '{language.Entry.Id}' language names no workbench declaration");
        LanguageDeclaration declaration;
        try
        {
            // Cheap when the declaration has not changed: the catalog keeps it by its file's size and time.
            declaration = WorkbenchCatalog.Load(entry);
        }
        catch (FgramException refused)
        {
            return (null, $"The declaration of the '{entry.Id}' language is refused: {string.Join("; ", refused.Problems)}");
        }

        if (language.Entry.Project is { } project && !declaration.Module)
            return (null, "The grammar must declare the module form.");

        // Lowered once per version of the text and of the declaration: an edit to the .fgram while the file stays
        // open gives a new declaration, and the file is lowered again.
        if (_lowered.TryGetValue(document, out LoweredHolder? holder) && ReferenceEquals(holder.Declaration, declaration))
            return (holder.Document, null);
        LoweredDocument lowered = WorkbenchEngine.Lower(declaration, SourceText.From(document.Content, document.FilePath));
        _lowered.AddOrUpdate(document, new LoweredHolder(lowered, declaration));
        return (lowered, null);
    }

    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken)
    {
        (LoweredDocument? lowered, string? problem) = Lower(document, language);
        if (problem is not null)
            return [new FrogletDiagnostic(WorkbenchCodes.Declaration, problem, document.FilePath, new TextSpan(0, 0), document.Text.GetPosition(0))];
        if (lowered is null)
            return [];
        if (language.Entry.Project is { } project && _lowered.TryGetValue(document, out var holder) &&
            project.Syntax.Denied.Any(d => d.Name == holder.Declaration.Id || d.Name == language.Entry.Extensions[0][1..]))
            return [new FrogletDiagnostic("FLET1759", $"Language '{holder.Declaration.Id}' is disabled by the project.",
                document.FilePath, default, document.Text.GetPosition(0))];
        if (!lowered.IsClean)
        {
            return lowered.Diagnostics
                .Select(diagnostic => new FrogletDiagnostic(diagnostic.Code, diagnostic.Message, document.FilePath,
                    diagnostic.Span, document.Text.GetPosition(Math.Clamp(diagnostic.Span.Start, 0, document.Text.Length))))
                .ToArray();
        }

        // The lowered module, compiled as frog compiles it (beside the language's runtime), its diagnostics moved back.
        TextDocumentState generated = new(
            new Uri(lowered.GeneratedPath).AbsoluteUri, lowered.GeneratedPath, "froglet", document.Version, lowered.Froglet!,
            PositionEncoding.Utf16);
        AnalysisResult analysis = froglet.Analyze(generated, cancellationToken);
        IReadOnlyList<FrogletDiagnostic> found = analysis.DiagnosticsByFile.TryGetValue(lowered.GeneratedPath, out IReadOnlyList<FrogletDiagnostic>? list)
            ? list
            : [];
        return found
            .Select(diagnostic => lowered.Map!.Remap(diagnostic) with { FilePath = document.FilePath })
            .ToArray();
    }

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        if (lowered is null)
            return [];
        List<LanguageToken> tokens = WorkbenchEditor.Colours(lowered)
            .Select(colour => new LanguageToken(colour.Span, colour.Type, colour.IsDeclaration))
            .ToList();

        // The holes: Froglet's own colours on the lowered module, moved back.
        if (lowered.Froglet is not null && lowered.Map is not null)
        {
            SourceText generatedText = SourceText.From(lowered.Froglet, lowered.GeneratedPath);
            SyntaxTree tree = SyntaxTree.Parse(generatedText);
            SemanticToken[] frogletTokens = SemanticTokenBuilder.Build(generatedText, tree)
                .OrderBy(token => token.Span.Start)
                .ToArray();
            foreach (WorkbenchToken hole in lowered.Tokens.Where(token => token.Kind == WorkbenchTokenKind.Froglet && token.Span.Length > 0))
            {
                if (!lowered.Map.TryMapToGenerated(hole.Span.Start, out int start))
                    continue;
                int delta = hole.Span.Start - start;
                int end = start + hole.Span.Length;
                // The first token at or after the hole's start, then the tokens up to its end: no scan of the whole module per hole.
                for (int index = FirstStartingAtOrAfter(frogletTokens, start);
                     index < frogletTokens.Length && frogletTokens[index].Span.Start < end;
                     index++)
                {
                    SemanticToken token = frogletTokens[index];
                    if (token.Span.End <= end)
                    {
                        tokens.Add(new LanguageToken(new TextSpan(token.Span.Start + delta, token.Span.Length),
                            SemanticTokenBuilder.TokenTypeLegend[(int)token.Type], token.IsDeclaration));
                    }
                }
            }
        }
        return tokens.OrderBy(token => token.Span.Start).ToArray();
    }

    private static int FirstStartingAtOrAfter(SemanticToken[] tokens, int offset)
    {
        int low = 0;
        int high = tokens.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (tokens[middle].Span.Start < offset)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    /// <summary>The hole an offset is in (its end included), mapped into the lowered module, with the module's tree.</summary>
    private (int GeneratedOffset, int Delta, SyntaxTree Tree)? Hole(LoweredDocument lowered, int offset)
    {
        if (lowered.Froglet is null || lowered.Map is null)
            return null;
        WorkbenchToken? hole = lowered.Tokens.FirstOrDefault(token =>
            token.Kind == WorkbenchTokenKind.Froglet && offset >= token.Span.Start && offset <= token.Span.End);
        if (hole is null || !lowered.Map.TryMapToGenerated(hole.Span.Start, out int start))
            return null;
        SyntaxTree tree = SyntaxTree.Parse(SourceText.From(lowered.Froglet, lowered.GeneratedPath));
        return (start + (offset - hole.Span.Start), hole.Span.Start - start, tree);
    }

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        if (lowered is null)
            return null;
        if (Hole(lowered, offset) is { } hole)
        {
            LanguageFeatures features = new(froglet.LibraryFor(lowered.GeneratedPath));
            HoverInfo? info = features.Hover(hole.Tree, hole.GeneratedOffset);
            if (info is null)
                return null;
            string markdown = $"```froglet\n{info.Signature}\n```";
            if (!string.IsNullOrWhiteSpace(info.Documentation))
                markdown += $"\n\n{info.Documentation}";
            return new LanguageHover(new TextSpan(info.Span.Start + hole.Delta, info.Span.Length), markdown);
        }
        return WorkbenchEditor.Hover(lowered, offset) is { } hover ? new LanguageHover(hover.Span, hover.Markdown) : null;
    }

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        if (lowered is null)
            return [];
        if (Hole(lowered, offset) is { } hole)
        {
            LanguageFeatures features = new(froglet.LibraryFor(lowered.GeneratedPath));
            return features.Complete(hole.Tree, hole.GeneratedOffset)
                // The lowering's own names are not the user's to write.
                .Where(entry => !entry.Label.StartsWith("__", StringComparison.Ordinal))
                .Select(entry => new LanguageCompletion(entry.Label, entry.Kind, entry.Detail, entry.Documentation))
                .ToArray();
        }
        return WorkbenchEditor.Complete(lowered, offset)
            .Select(completion => new LanguageCompletion(completion.Label,
                completion.IsName ? CompletionEntryKind.Variable : CompletionEntryKind.Keyword, completion.Detail))
            .ToArray();
    }

    public IReadOnlyList<LanguageSymbol> Symbols(TextDocumentState document, ResolvedLanguage language)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        return lowered is null ? [] : WorkbenchEditor.Symbols(lowered).Select(Convert).ToArray();

        static LanguageSymbol Convert(WorkbenchSymbol symbol) =>
            new(symbol.Name, symbol.Kind, symbol.Detail, symbol.Span, symbol.NameSpan, symbol.Children.Select(Convert).ToArray());
    }

    public IReadOnlyList<(int StartLine, int EndLine)> Folding(TextDocumentState document, ResolvedLanguage language)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        return lowered is null ? [] : WorkbenchEditor.Folding(lowered);
    }

    public TextSpan? Definition(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        return lowered is null ? null : WorkbenchEditor.DefinitionAt(lowered, offset)?.Span;
    }

    public IReadOnlyList<TextSpan> References(TextDocumentState document, ResolvedLanguage language, int offset, bool includeDeclaration)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        return lowered is null ? [] : WorkbenchEditor.ReferencesAt(lowered, offset, includeDeclaration);
    }

    public (IReadOnlyList<TextSpan> Edits, string? Problem) Rename(TextDocumentState document, ResolvedLanguage language,
        int offset, string newName)
    {
        (LoweredDocument? lowered, _) = Lower(document, language);
        return lowered is null ? ([], "the document cannot be read") : WorkbenchEditor.Rename(lowered, offset, newName);
    }
}
