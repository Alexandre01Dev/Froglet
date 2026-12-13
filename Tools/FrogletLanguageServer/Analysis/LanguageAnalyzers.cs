using System.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.Syntax;
using Froglet.Text;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>One classified region of a document of a language other than Froglet.</summary>
/// <param name="Type">A type of the server's legend: a standard one or one a registered language declares.</param>
public readonly record struct LanguageToken(TextSpan Span, string Type, bool IsDeclaration = false);

/// <summary>A hover of a language other than Froglet: the span it is about and its Markdown.</summary>
public sealed record LanguageHover(TextSpan Span, string Markdown);

/// <summary>A completion of a language other than Froglet.</summary>
public sealed record LanguageCompletion(string Label, CompletionEntryKind Kind, string? Detail = null,
    string? Documentation = null, string? InsertText = null);

/// <summary>
/// An analyzer compiled into the server for one kind of language (<c>language.json</c>'s <c>analyzer</c>). Froglet's
/// is <see cref="FrogletAnalyzer"/> and its features, which the protocol handlers call directly; the others implement
/// this.
/// </summary>
public interface IDocumentLanguageAnalyzer
{
    /// <summary>The id manifests name it by.</summary>
    string Id { get; }

    /// <summary>The document's diagnostics.</summary>
    IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language, CancellationToken cancellationToken);

    /// <summary>Its semantic tokens, in source order.</summary>
    IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language);

    /// <summary>What to show at <paramref name="offset"/>, or null.</summary>
    LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset);

    /// <summary>What may be written at <paramref name="offset"/>.</summary>
    IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset);
}

/// <summary>
/// Chooses the analyzer of each document from the language registry (LILYFRAME_FLETX_MOSS_PLAN.md §4.2): Froglet files
/// go to <see cref="FrogletAnalyzer"/> with their variant's options, MOSS to the MOSS analyzer, a language package to
/// the declarative one.
/// </summary>
public sealed class LanguageAnalyzers
{
    private readonly Func<LanguageRegistry> _registry;
    private readonly Dictionary<string, IDocumentLanguageAnalyzer> _analyzers;

    public LanguageAnalyzers(FrogletAnalyzer froglet, Func<LanguageRegistry>? registry = null,
        IEnumerable<IDocumentLanguageAnalyzer>? analyzers = null)
    {
        Froglet = froglet;
        _registry = registry ?? (() => ServedLanguages.Registry);
        _analyzers = (analyzers ?? DefaultAnalyzers(froglet)).ToDictionary(analyzer => analyzer.Id, StringComparer.Ordinal);
    }

    /// <summary>The Froglet analyzer.</summary>
    public FrogletAnalyzer Froglet { get; }

    /// <summary>The registry in force.</summary>
    public LanguageRegistry Registry => _registry();

    /// <summary>The analyzers of the server other than Froglet's.</summary>
    public static IEnumerable<IDocumentLanguageAnalyzer> DefaultAnalyzers(FrogletAnalyzer froglet) =>
        [new MossDocumentAnalyzer(), new DeclarativeDocumentAnalyzer(), new ManifestDocumentAnalyzer(),
         new FgramDocumentAnalyzer(froglet), new WorkbenchDocumentAnalyzer(froglet)];

    /// <summary>What a file is, from the registry; null when the registry does not know it.</summary>
    public ResolvedLanguage? Resolve(string filePath, string? clientLanguageId = null) =>
        Registry.Resolve(filePath, clientLanguageId);

    /// <summary>
    /// Whether a document goes to the Froglet analyzer. With an empty registry (a host that links the analysis
    /// without the registry) every document does, as before the registry existed.
    /// </summary>
    public bool IsFroglet(TextDocumentState document) => IsFroglet(document.FilePath, document.LanguageId);

    public bool IsFroglet(string filePath, string? clientLanguageId = null)
    {
        if (Registry.Entries.Count == 0)
            return true;
        return Resolve(filePath, clientLanguageId)?.AnalyzerId == "froglet";
    }

    /// <summary>The analyzer of a document that is not Froglet, with what the registry says it is.</summary>
    public bool TryGetOther(TextDocumentState document, out IDocumentLanguageAnalyzer analyzer, out ResolvedLanguage language)
    {
        analyzer = null!;
        language = null!;
        if (Registry.Entries.Count == 0)
            return false;

        ResolvedLanguage? resolved = Resolve(document.FilePath, document.LanguageId);
        if (resolved is null || !_analyzers.TryGetValue(resolved.AnalyzerId, out IDocumentLanguageAnalyzer? found))
            return false;

        analyzer = found;
        language = resolved;
        return true;
    }

    /// <summary>The Froglet options of a file: its target, form and markup, from every variant its name matches.</summary>
    public FrogletAnalysisOptions FrogletOptionsFor(string filePath)
    {
        ResolvedLanguage? language = Registry.Entries.Count == 0 ? null : Resolve(filePath);
        if (language is null)
            return FrogletAnalysisOptions.Default;
        return new FrogletAnalysisOptions(
            language.Option("target") == "web" ? FletBuildTarget.Web : FletBuildTarget.Native,
            language.Option("formFactor"),
            language.Flag("markup"));
    }

    /// <summary>Analyses a document with the analyzer its language names.</summary>
    public AnalysisResult Analyze(TextDocumentState document, CancellationToken cancellationToken)
    {
        if (IsFroglet(document))
            return Froglet.Analyze(document, cancellationToken);

        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<FrogletDiagnostic> diagnostics = [];
        if (TryGetOther(document, out IDocumentLanguageAnalyzer analyzer, out ResolvedLanguage language))
        {
            try
            {
                diagnostics = analyzer.Diagnose(document, language, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                ServerLog.Warning($"the {analyzer.Id} analyzer threw on {document.FilePath}: " +
                                  $"{exception.GetType().Name}: {exception.Message}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new AnalysisResult(
            document,
            new Dictionary<string, IReadOnlyList<FrogletDiagnostic>>(StringComparer.Ordinal)
            {
                [document.FilePath] = diagnostics,
            },
            SyntaxTree.Parse(SourceText.From(string.Empty, document.FilePath)),
            Stopwatch.GetElapsedTime(start));
    }
}

/// <summary>
/// The analyzer of language packages that bring no code (<c>"analyzer": "declarative"</c>): it colours keywords,
/// types, constants, comments, strings, numbers and operators from the manifest's <c>lexical</c> rules, so that a
/// language installed in a workspace is coloured in an editor that has no grammar for it.
/// </summary>
public sealed class DeclarativeDocumentAnalyzer : IDocumentLanguageAnalyzer
{
    /// <summary>Documents longer than this are not coloured: the scan is linear but has no reason to be unbounded.</summary>
    public const int MaximumLength = 2 * 1024 * 1024;

    public string Id => "declarative";

    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken) => [];

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset) => null;

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        LexicalRules rules = RulesOf(language);
        return rules.Keywords.Select(word => new LanguageCompletion(word, CompletionEntryKind.Keyword))
            .Concat(rules.Types.Select(word => new LanguageCompletion(word, CompletionEntryKind.Class)))
            .Concat(rules.Constants.Select(word => new LanguageCompletion(word, CompletionEntryKind.Constant)))
            .ToArray();
    }

    /// <summary>The rules of the most specific entry of the chain that has some.</summary>
    private static LexicalRules RulesOf(ResolvedLanguage language) =>
        language.Entry.Lexical != LexicalRules.Empty ? language.Entry.Lexical : language.Root.Lexical;

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language)
    {
        string text = document.Content;
        if (text.Length > MaximumLength)
            return [];

        LexicalRules rules = RulesOf(language);
        StringComparer comparer = rules.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        HashSet<string> keywords = new(rules.Keywords, comparer);
        HashSet<string> types = new(rules.Types, comparer);
        HashSet<string> constants = new(rules.Constants, comparer);
        List<LanguageToken> tokens = [];

        int position = 0;
        while (position < text.Length)
        {
            char current = text[position];

            if (rules.LineComment is { } line && text.AsSpan(position).StartsWith(line, StringComparison.Ordinal))
            {
                int end = text.IndexOf('\n', position);
                end = end < 0 ? text.Length : end;
                tokens.Add(new LanguageToken(TextSpan.FromBounds(position, end), "comment"));
                position = end;
                continue;
            }

            if (rules.BlockComment is { } block && text.AsSpan(position).StartsWith(block.Open, StringComparison.Ordinal))
            {
                int close = text.IndexOf(block.Close, position + block.Open.Length, StringComparison.Ordinal);
                int end = close < 0 ? text.Length : close + block.Close.Length;
                AddByLine(tokens, text, position, end, "comment");
                position = end;
                continue;
            }

            string? quote = rules.Strings.FirstOrDefault(delimiter =>
                text.AsSpan(position).StartsWith(delimiter, StringComparison.Ordinal));
            if (quote is not null)
            {
                int end = position + quote.Length;
                while (end < text.Length && text[end] != '\n' &&
                       !text.AsSpan(end).StartsWith(quote, StringComparison.Ordinal))
                {
                    end += text[end] == '\\' && end + 1 < text.Length && text[end + 1] != '\n' ? 2 : 1;
                }
                if (end < text.Length && text.AsSpan(end).StartsWith(quote, StringComparison.Ordinal))
                    end += quote.Length;
                tokens.Add(new LanguageToken(TextSpan.FromBounds(position, end), "string"));
                position = end;
                continue;
            }

            if (rules.Numbers && char.IsAsciiDigit(current))
            {
                int end = position + 1;
                while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '.' or '_'))
                    end++;
                tokens.Add(new LanguageToken(TextSpan.FromBounds(position, end), "number"));
                position = end;
                continue;
            }

            if (char.IsLetter(current) || current == '_')
            {
                int end = position + 1;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '-'))
                    end++;
                string word = text[position..end];
                string? type = keywords.Contains(word) ? "keyword"
                    : types.Contains(word) ? "type"
                    : constants.Contains(word) ? "enumMember"
                    : null;
                if (type is not null)
                    tokens.Add(new LanguageToken(TextSpan.FromBounds(position, end), type));
                position = end;
                continue;
            }

            if (rules.Operators.Contains(current) && !char.IsWhiteSpace(current))
            {
                int end = position + 1;
                while (end < text.Length && rules.Operators.Contains(text[end]) && !char.IsWhiteSpace(text[end]))
                    end++;
                tokens.Add(new LanguageToken(TextSpan.FromBounds(position, end), "operator"));
                position = end;
                continue;
            }

            position++;
        }

        return tokens;
    }

    /// <summary>A token that spans lines becomes one per line: the protocol cannot carry a line break inside one.</summary>
    internal static void AddByLine(List<LanguageToken> tokens, string text, int start, int end, string type)
    {
        int lineStart = start;
        for (int index = start; index < end; index++)
        {
            if (text[index] != '\n')
                continue;
            int lineEnd = index > lineStart && text[index - 1] == '\r' ? index - 1 : index;
            if (lineEnd > lineStart)
                tokens.Add(new LanguageToken(TextSpan.FromBounds(lineStart, lineEnd), type));
            lineStart = index + 1;
        }
        if (end > lineStart)
            tokens.Add(new LanguageToken(TextSpan.FromBounds(lineStart, end), type));
    }
}
