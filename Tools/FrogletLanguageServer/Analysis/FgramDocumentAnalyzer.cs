using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.Text;
using Froglet.Workbench;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Editing the declaration itself. The workbench reader validates the unsaved buffer.</summary>
public sealed class FgramDocumentAnalyzer : IDocumentLanguageAnalyzer
{
    public string Id => "fgram";

    private static readonly string[] Blocks = ["language", "tokens", "mode", "rules", "lower"];
    private static readonly string[] Header = ["version", "froglet", "forms", "start", "runtime"];
    private static readonly string[] Lexer = ["skip", "token", "keywords", "as", "push", "pop"];
    private static readonly string[] Annotations = ["node", "scope", "define", "ref"];
    private static readonly HashSet<string> Keywords = [.. Blocks, .. Header, .. Lexer,
        "module", "embedded", "recover", "until", "EOF", "each", "sep", "export", "fun", "return", "var", "if", "else"];

    // Continue to classify partial rules when the reader cannot build a declaration yet.
    private static readonly Regex Lexemes = new(
        """//[^\r\n]*|"{3}|"(?:\\[^\r\n]|[^"\\\r\n])*"?|/(?:\\[^\r\n]|[^/\\\r\n])+/|@?[a-zA-Z_]\w*|\d+|[=+*?:!&|%<>]""",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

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
        string block = "", previous = "";
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (Match match in Lexemes.Matches(document.Content))
        {
            string word = match.Value;
            if (previous is "token" or "skip" || word == "=" && block == "rules" && previous.Length > 0)
                names.Add(previous is "token" or "skip" ? word : previous);
            if (match.Index >= offset)
                break;
            if (match.Index + match.Length == offset && char.IsAsciiLetterOrDigit(word[^1]))
                break;
            if (Blocks.Contains(word))
                block = word;
            previous = word;
        }
        int start = offset;
        while (start > 0 && char.IsAsciiLetter(document.Content[start - 1]))
            start--;
        IEnumerable<string> options = (start > 0 && document.Content[start - 1] == '@', previous, block) switch
        {
            (true, _, _) => Annotations,
            (_, "as", _) => LanguageManifest.StandardTokenTypes,
            (_, _, "language") => [.. Header, "module", "embedded", .. Blocks],
            (_, _, "tokens" or "mode") => [.. Lexer, .. Blocks],
            (_, _, "rules") => [.. names, "EOF", "recover", "until", .. Blocks],
            (_, _, "lower") => [.. names, "each", "sep", .. Blocks],
            _ => Blocks
        };
        return options.Distinct(StringComparer.Ordinal).Select(word => new LanguageCompletion(word,
            names.Contains(word) ? CompletionEntryKind.Class : CompletionEntryKind.Keyword)).ToArray();
    }
}
