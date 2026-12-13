using System.Text;
using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;

namespace Froglet.Extensions;

/// <summary>One platform pass. Only project source enters Prepare, never dependencies or host-generated code.</summary>
internal sealed partial class FletModulePolicy(FletProjectManifest? project)
{
    private readonly FletModularity _options = project?.Modularity ?? new();
    public Dictionary<string, FletSourceMap> Maps { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FletSyntaxSettings> _settings = new(StringComparer.Ordinal);

    public IReadOnlyList<Diagnostic> Remap(IReadOnlyList<Diagnostic> diagnostics) => FletSourceMap.RemapAll(diagnostics, Maps);

    public FletSyntaxSettings Settings(SourceText source) =>
        _settings.GetValueOrDefault(source.FilePath) ?? project?.Syntax ?? FletSyntaxSettings.None;

    public SourceText Prepare(SourceText source, DiagnosticBag errors, bool forEditor = false)
    {
        if (_options.Maps(source.FilePath))
            return forEditor ? source : LowerFile(source, errors, project!, out _);
        if (_options.Keywords.Count == 0 && _options.Replacements.Count == 0 &&
            project?.Syntax.Denied.Any() != true && !source.ToString().Contains("disable", StringComparison.Ordinal) &&
            !source.ToString().Contains("with", StringComparison.Ordinal) &&
            !source.ToString().Contains("from", StringComparison.Ordinal) && !source.ToString().Contains("use", StringComparison.Ordinal))
            return source;

        var edits = new List<Edit>();
        List<FletSyntaxSetting> entries = [.. project?.Syntax.Entries ?? []];
        SyntaxToken[] tokens = new Lexer(source).LexAll().Where(t => t.Kind != SyntaxKind.NewLineToken).ToArray();
        int i = 0;
        Dictionary<string, string> file = new(StringComparer.Ordinal);
        while (i + 1 < tokens.Length)
        {
            if (tokens[i].Text == "use" && i + 2 < tokens.Length &&
                tokens[i + 1].Kind == SyntaxKind.IdentifierToken && tokens[i + 2].Kind == SyntaxKind.IdentifierToken &&
                !EndsDirective(source, tokens, i + 1) && !EndsDirective(source, tokens, i + 2))
            {
                int first = i;
                string role = tokens[i + 1].Text;
                i += 2;
                string provider = ModuleName(tokens, ref i);
                if (!EndsDirective(source, tokens, i) || !FletPackageNames.IsModuleName(provider) || !file.TryAdd(role, provider))
                {
                    errors.Report("FLET1763", $"Invalid or duplicate provider for '{role}'.", source, tokens[first].Span);
                    return source;
                }
                if (tokens[i].Text == ";")
                    i++;
                edits.Add(new Edit(TextSpan.FromBounds(tokens[first].Position, tokens[i - 1].Span.End), ""));
                continue;
            }
            if (tokens[i].Text != "disable" || tokens[i + 1].Text is "(" or "=" or ".")
                break;
            int start = i++;
            string name = tokens[i++].Text;
            while (i + 1 < tokens.Length && tokens[i].Text == ".")
            {
                name += "." + tokens[i + 1].Text;
                i += 2;
            }
            if (!FletSyntaxSettings.IsValidName(name) || !EndsDirective(source, tokens, i))
            {
                errors.Report("FLET1763", "Write disable followed by a feature or keyword.", source, tokens[start].Span);
                return source;
            }
            if (i < tokens.Length && tokens[i].Text == ";")
                i++;
            TextSpan span = TextSpan.FromBounds(tokens[start].Position, tokens[i - 1].Span.End);
            entries.Add(new FletSyntaxSetting(name, true, source.GetPosition(span.Start).Line, source.GetText(span), span)
                { FileName = Path.GetFileName(source.FilePath) });
            edits.Add(new Edit(span, ""));
        }
        var denied = entries.Where(d => d.Deny).GroupBy(d => d.Name).ToDictionary(g => g.Key, g => g.First());
        int firstToken = i;
        ApplyScopes(source, errors, edits, tokens, firstToken, file, denied, forEditor, entries);
        _settings[source.FilePath] = new FletSyntaxSettings(entries, project?.Syntax.Source);
        var removed = edits.Where(e => e.Text.Length == 0).ToDictionary(e => e.Span.Start, e => e.Span.End);
        for (; i < tokens.Length; i++)
        {
            SyntaxToken token = tokens[i];
            if (removed.TryGetValue(token.Position, out int end))
            {
                while (i + 1 < tokens.Length && tokens[i + 1].Position < end)
                    i++;
                continue;
            }
            string word = token.Text;
            if (token.Kind == SyntaxKind.IdentifierToken && _options.Keywords.TryGetValue(word, out string? keyword) &&
                (i == 0 || tokens[i - 1].Text != "."))
            {
                edits.Add(new Edit(token.Span, keyword));
                word = keyword;
            }
            if (FletCoreKeywords.IsKeyword(word) &&
                (denied.TryGetValue(word, out var deny) || denied.TryGetValue(token.Text, out deny) ||
                 word == "await" && denied.TryGetValue("async", out deny)))
                errors.Report("FLET1759", $"'{word}' is disabled by {deny.Origin}.", source, token.Span);
            else if (FletCoreKeywords.IsKeyword(word) && _blocks.Count != 0 &&
                     DisabledAt(source.FilePath, token.Position).Any(n => n == word || n == token.Text || n == "async" && word == "await"))
                errors.Report("FLET1759", $"'{word}' is disabled in this block.", source, token.Span);
        }
        return forEditor || errors.Count == 0 ? Rewrite(source, edits) : source;
    }

    private static bool EndsDirective(SourceText source, SyntaxToken[] tokens, int i) =>
        i >= tokens.Length || tokens[i].Text is ";" or "" ||
        source.GetPosition(tokens[i].Position).Line != source.GetPosition(tokens[i - 1].Position).Line;

    internal SourceText LowerFile(SourceText source, DiagnosticBag errors, FletProjectManifest? owner,
        out IReadOnlyList<Hosting.FletConstantExport> objects, string? reader = null)
    {
        objects = [];
        try
        {
            WorkbenchLanguageEntry entry = FletModularity.LanguageFor(source.FilePath, owner, reader)
                ?? throw new IOException($"Unknown data language '{reader}'.");
            LanguageDeclaration language = WorkbenchCatalog.Load(entry);
            if (!language.Module)
                throw new IOException("The grammar must declare the module form.");
            if (owner?.Syntax.Denied.Any(d => d.Name == language.Id || d.Name == entry.Extensions[0].TrimStart('.')) == true)
            {
                errors.Report("FLET1759", $"Language '{language.Id}' is disabled by the project.", source, default);
                return source;
            }
            LoweredDocument result = WorkbenchEngine.Lower(language, source);
            foreach (var problem in result.Diagnostics)
                errors.Report(problem.Code, problem.Message, source, problem.Span);
            if (!result.IsClean)
                return source;
            objects = result.DataObjects;
            Maps[source.FilePath] = new FletSourceMap(source.FilePath, source, result.Map!.Segments);
            return SourceText.From(result.Froglet!, source.FilePath);
        }
        catch (Exception ex) when (ex is IOException or FgramException or UnauthorizedAccessException or ArgumentException)
        {
            errors.Report(WorkbenchCodes.Declaration, ex.Message, source, default);
            return source;
        }
    }

    private sealed record Edit(TextSpan Span, string Text, string? Contract = null);

    private SourceText Rewrite(SourceText source, List<Edit> edits)
    {
        if (edits.Count == 0)
            return source;
        StringBuilder output = new();
        List<FletSourceMapSegment> segments = [];
        int cursor = 0;
        foreach (Edit edit in edits.OrderBy(e => e.Span.Start))
        {
            if (edit.Span.Start < cursor)
                continue;
            CopyUntil(edit.Span.Start);
            if (edit.Contract is not null)
                _contracts[(source.FilePath, output.Length)] = edit.Contract;
            if (edit.Text.Length > 0)
            {
                segments.Add(new(new TextSpan(output.Length, edit.Text.Length), edit.Span, false));
                output.Append(edit.Text);
            }
            cursor = edit.Span.End;
        }
        CopyUntil(source.Length);
        Maps[source.FilePath] = new FletSourceMap(source.FilePath, source, segments);
        return SourceText.From(output.ToString(), source.FilePath);

        void CopyUntil(int end)
        {
            if (end <= cursor)
                return;
            TextSpan span = TextSpan.FromBounds(cursor, end);
            segments.Add(new(new TextSpan(output.Length, span.Length), span, true));
            output.Append(source.GetText(span));
        }
    }
}
