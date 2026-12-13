using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.Text;
using Froglet.Syntax;
using Froglet.Workbench;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Editing the declaration itself. The workbench reader validates the unsaved buffer.</summary>
public sealed class FgramDocumentAnalyzer(FrogletAnalyzer froglet) : IDocumentLanguageAnalyzer
{
    public string Id => "fgram";

    private static readonly string[] Blocks = ["language", "tokens", "mode", "rules", "lower"];
    private static readonly string[] Header = ["version", "froglet", "forms", "start", "runtime"];
    private static readonly string[] Lexer = ["skip", "token", "keywords", "as", "complete", "push", "pop"];
    private static readonly string[] Annotations = ["node", "scope", "define", "ref"];
    private static readonly HashSet<string> Keywords = [.. Blocks, .. Header, .. Lexer,
        "module", "embedded", "recover", "until", "EOF", "each", "sep", "export", "fun", "return", "var", "if", "else"];

    // Continue to classify partial rules when the reader cannot build a declaration yet.
    private static readonly Regex Lexemes = new(
        """//[^\r\n]*|"{3}|"(?:\\[^\r\n]|[^"\\\r\n])*"?|/(?:\\[^\r\n]|[^/\\\r\n])+/|@?[a-zA-Z_]\w*|\d+|[=+*?:!&|%<>]""",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static readonly Regex SplicePrefix = new(@"^(each[ \t]+)?[\w.:]*\z", RegexOptions.NonBacktracking);
    private static readonly Regex Splice = new(@"\{[a-zA-Z_][^{}\r\n]*\}", RegexOptions.NonBacktracking);

    public IReadOnlyList<Diagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language, CancellationToken cancellationToken)
    {
        try
        {
            FgramReader.Read(document.Content, document.FilePath, Path.GetDirectoryName(document.FilePath) ?? ".", []);
            return [];
        }
        catch (FgramException error)
        {
            return error.Problems.Select(problem =>
            {
                int line = Math.Clamp(problem.Line - 1, 0, document.Text.LineCount - 1);
                int start = Math.Min(document.Text.GetLineStart(line) + Math.Max(0, problem.Column - 1), document.Text.GetLineEnd(line));
                return new Diagnostic(WorkbenchCodes.Declaration, problem.Message, document.FilePath,
                    new TextSpan(start, start < document.Content.Length ? 1 : 0), document.Text.GetPosition(start));
            }).ToArray();
        }
    }

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language)
    {
        if (document.Content.Length > FgramReader.MaximumBytes)
            return [];
        List<LanguageToken> tokens = [];
        foreach (Match match in Lexemes.Matches(document.Content))
        {
            string type = match.Value[0] switch
            {
                '/' => match.Value.StartsWith("//", StringComparison.Ordinal) ? "comment" : "regexp",
                '"' => "string",
                '@' => "decorator",
                >= '0' and <= '9' => "number",
                _ when Keywords.Contains(match.Value) => "keyword",
                >= 'A' and <= 'Z' => "type",
                _ when char.IsAsciiLetter(match.Value[0]) || match.Value[0] == '_' => "variable",
                _ => "operator",
            };
            tokens.Add(new(new TextSpan(match.Index, match.Length), type));
        }
        return tokens;
    }

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset) => null;

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        if (document.Content.Length > FgramReader.MaximumBytes)
            return [];
        // Index the whole buffer so a cursor inside a label can see the rest of its declaration.
        // Keep working while a template or a rule is incomplete.
        string block = "", previous = "", section = "", owner = "", rule = "", last = "", before = "";
        bool annotation = false, template = false;
        int templateStart = -1;
        HashSet<string> names = new(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, string>> captures = new(StringComparer.Ordinal);
        foreach (Match match in Lexemes.Matches(document.Content))
        {
            string word = match.Value;
            if (word.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (word == "\"\"\"")
            {
                template = !template;
                if (match.Index < offset && section == "lower")
                    templateStart = template ? match.Index + 3 : -1;
            }
            else if (!template && section == "lower" && word[0] == '"' && match.Index < offset && offset < match.Index + match.Length)
                templateStart = match.Index + 1;
            if (!template && Blocks.Contains(word) && last != ":")
            {
                section = word;
                rule = "";
            }
            if (!template && last is "token" or "skip")
                names.Add(word);
            if (!template && word == "=" && section is "rules" or "lower" && last.Length > 0 && char.IsAsciiLetterUpper(last[0]))
            {
                rule = last;
                annotation = false;
                names.Add(rule);
            }
            if (section == "rules" && rule.Length > 0)
            {
                if (word[0] == '@')
                    annotation = true;
                if (!annotation && last == ":" && before.Length > 0 && char.IsAsciiLetter(before[0]))
                {
                    if (!captures.TryGetValue(rule, out var fields))
                        captures[rule] = fields = new(StringComparer.Ordinal);
                    fields[before] = word;
                }
            }
            if (match.Index < offset)
            {
                block = section;
                owner = rule;
                if (match.Index + match.Length < offset || !char.IsAsciiLetterOrDigit(word[^1]))
                    previous = word;
            }
            before = last;
            last = word;
        }
        int start = offset;
        while (start > 0 && char.IsAsciiLetter(document.Content[start - 1]))
            start--;
        if (block == "lower" && templateStart >= 0 && templateStart <= offset)
        {
            string body = document.Content[templateStart..offset];
            // A splice starts immediately after a brace. A statement block has whitespace or a newline.
            int brace = body.LastIndexOf('{');
            if (brace < 0 || !SplicePrefix.IsMatch(body[(brace + 1)..]))
            {
                string code = Splice.Replace(body, match => new string('_', match.Length));
                var tree = SyntaxTree.Parse(SourceText.From(code, document.FilePath));
                var features = new LanguageFeatures(froglet.LibraryFor(document.FilePath));
                return features.Complete(tree, code.Length)
                    .Where(entry => !entry.Label.All(c => c == '_'))
                    .Select(entry => new LanguageCompletion(entry.Label, entry.Kind, entry.Detail, entry.Documentation))
                    .ToArray();
            }
        }
        IEnumerable<string> options = (start > 0 && document.Content[start - 1] == '@', previous, block) switch
        {
            (true, _, _) => Annotations,
            (_, "as", _) => LanguageManifest.StandardTokenTypes,
            (_, "complete", _) => ["css"],
            (_, _, "language") => [.. Header, "module", "embedded", .. Blocks],
            (_, _, "tokens" or "mode") => [.. Lexer, .. Blocks],
            (_, _, "rules") => [.. names, "EOF", "recover", "until", .. Blocks],
            (_, _, "lower") => [.. names, "each", "sep", .. Blocks],
            _ => Blocks
        };
        var labels = captures.GetValueOrDefault(owner);
        var suggestions = labels?.Select(field => new LanguageCompletion(
            field.Key, CompletionEntryKind.Field, $"{owner} · {field.Key}:{field.Value}")) ?? [];
        if (previous == "as" || start > 0 && document.Content[start - 1] == '@')
            suggestions = [];
        return suggestions.Concat(options.Select(word => new LanguageCompletion(word,
            names.Contains(word) ? CompletionEntryKind.Class : CompletionEntryKind.Keyword)))
            .DistinctBy(item => item.Label, StringComparer.Ordinal).ToArray();
    }
}
