using Froglet.Compilation;
using Froglet.Extensions;
using Froglet.LanguageServer.Language;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Delegate the cursor to the active grammar, then to the vocabulary of a terminal it accepts.</summary>
internal static class EmbeddedCompletions
{
    internal static IReadOnlyList<CompletionEntry>? Inline(FletParseResult parse, int offset)
    {
        if (parse.ActiveSyntax.IsEmpty)
            return null;
        var tree = parse.SyntaxTree;
        foreach (var node in SyntaxNavigator.PathTo(tree.Root, offset).Reverse())
        {
            (string feature, FletSyntaxExtension definition, IReadOnlyList<FletSyntaxCapture> captures) = node switch
            {
                ExtensionDeclarationSyntax d => (d.FeatureName, d.Definition, d.Captures),
                ExtensionExpressionSyntax e => (e.FeatureName, e.Definition, e.Captures),
                _ => default
            };
            if (definition is null || parse.DisabledAt(offset).Any(d => d == feature || d == definition.Pattern[0].Text))
                continue;
            foreach (var template in definition.Lowering.Declarations)
            {
                if (template.Kind != "grammar" || template.PassthroughCapture is not { } key ||
                    captures.FirstOrDefault(c => c.Name == key) is not { Kind: FletPatternElementKind.Tokens, Span: var span } ||
                    offset <= span.Start || offset >= span.End || span.Length > WorkbenchDocumentAnalyzer.MaximumLength)
                    continue;
                try
                {
                    if (parse.ActiveSyntax.EmbeddedGrammar(feature, template) is not { } grammar)
                        continue;
                    var body = TextSpan.FromBounds(span.Start + 1, span.End - 1);
                    var lowered = WorkbenchEngine.Lower(grammar, SourceText.From(tree.Text.GetText(body), tree.Text.FilePath));
                    int local = offset - body.Start;
                    if (lowered.Tokens.Any(t => t.Kind == WorkbenchTokenKind.Froglet && t.Span.Start <= local && local <= t.Span.End))
                        return null;
                    return ForGrammar(lowered, local, parse.Manifest, parse.DisabledAt(offset))
                        .Select(c => new CompletionEntry(c.Label, c.Kind, c.Detail, c.Documentation)).ToArray();
                }
                catch (Exception ex) when (ex is IOException or FgramException or UnauthorizedAccessException or ArgumentException)
                {
                    return [];
                }
            }
        }
        return null;
    }

    internal static IReadOnlyList<LanguageCompletion> ForGrammar(LoweredDocument document, int offset,
        FletProjectManifest? project, IEnumerable<string>? disabled = null)
    {
        var normal = WorkbenchEditor.Complete(document, offset).Select(c => new LanguageCompletion(c.Label,
            c.IsName ? CompletionEntryKind.Variable : CompletionEntryKind.Keyword, c.Detail));
        if (!document.Language.TokensByName.Values.Any(t => t.CompletionLanguage is not null))
            return normal.ToArray();

        // A partial property such as "disp" lexes as an identifier. Ask the parser what it
        // accepted before this line, even when the line has no complete token yet.
        string text = document.Source.ToString();
        int start = offset;
        while (start > 0 && text[start - 1] is not ('\r' or '\n' or '{' or '}' or ';'))
            start--;
        while (start < offset && char.IsWhiteSpace(text[start]))
            start++;
        string prefix = text[start..offset];
        if (prefix.StartsWith("//", StringComparison.Ordinal))
            return [];
        var denied = new HashSet<string>(disabled ?? [], StringComparer.Ordinal);
        foreach (var setting in project?.Syntax.Denied ?? [])
            denied.Add(setting.Name);
        var providers = WorkbenchEditor.ExpectedAt(document, start)
            .Where(t => !t.IsLiteral)
            .Select(t => document.Language.TokensByName.GetValueOrDefault(t.Terminal)?.CompletionLanguage)
            .OfType<string>().Distinct(StringComparer.Ordinal);
        List<LanguageCompletion> extras = [];
        foreach (string provider in providers)
        {
            if (denied.Contains(provider))
                continue;
            if (provider == "css")
            {
                extras.AddRange(StyleCompletions.ForPrefix(prefix));
                continue;
            }
            // One level only. A mapping can point back to the current grammar.
            try
            {
                if (FletModularity.LanguageFor("fragment." + provider, project) is not { } entry || denied.Contains(entry.Id))
                    continue;
                var grammar = WorkbenchCatalog.Load(entry);
                if (denied.Contains(grammar.Id) || grammar.Rules.Count == 0)
                    continue;
                var fragment = WorkbenchEngine.Lower(grammar, SourceText.From(prefix, document.Source.FilePath));
                foreach (var item in WorkbenchEditor.Complete(fragment, prefix.Length))
                    extras.Add(new(item.Label, item.IsName ? CompletionEntryKind.Variable : CompletionEntryKind.Keyword, grammar.Id));
            }
            catch (Exception ex) when (ex is IOException or FgramException or UnauthorizedAccessException or ArgumentException)
            {
                // Invalid optional providers leave the owning grammar's completions available.
            }
        }
        if (extras.Count > 0 && prefix.Contains(':'))
            return extras.DistinctBy(c => c.Label).ToArray();
        return extras.Concat(normal).DistinctBy(c => c.Label).ToArray();
    }
}
