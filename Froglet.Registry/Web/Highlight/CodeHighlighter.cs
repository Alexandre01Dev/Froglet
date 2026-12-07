using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Froglet.Registry.Web.Highlight;

/// <summary>How a language is coloured: Froglet's own lexer, a TextMate grammar, or not at all.</summary>
public enum CodeEngine { Froglet, TextMate, None }

/// <summary>A language the site knows: how files and Markdown code blocks are matched to it, and how it is coloured.</summary>
public sealed record CodeLanguage(string Id, string DisplayName, IReadOnlyList<string> Aliases, IReadOnlyList<string> Extensions,
    IReadOnlyList<string> FileNames, IReadOnlyList<string> FilePatterns, CodeEngine Engine, string? ScopeName);

/// <summary>
/// Code coloured on the server, whatever its language. The languages are Froglet's own, read from
/// Editors/Languages/*/language.json (Froglet and its variants by the compiler's lexer, <see cref="FrogletHighlighter"/>;
/// the others by their TextMate grammar from Editors/VSCode/syntaxes, or from their comments and quotes when they have
/// none), and those of Web/Grammars/languages.json (JSON, TOML, Markdown, C, Rust, shell...), by the grammars beside it.
/// All are built into frogpkg.dll. The pieces have the kinds of <see cref="TokenKind"/>, which the site colours for
/// the light and the dark theme (site.moss, style tok).
/// </summary>
public static class CodeHighlighter
{
    /// <summary>Past this, code is one plain piece (as <see cref="FrogletHighlighter.MaxChars"/>).</summary>
    public const int MaxChars = FrogletHighlighter.MaxChars;

    /// <summary>The time one text may take to colour; the rest of it is plain.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(400);

    private const string GrammarPrefix = "frogpkg.grammars.";
    private const string LanguagePrefix = "frogpkg.languages.";

    private static readonly Lazy<Catalog> Known = new(Load);
    private static readonly ConcurrentDictionary<string, Lazy<Grammar?>> Grammars = new(StringComparer.Ordinal);

    private sealed record Catalog(IReadOnlyList<CodeLanguage> Languages, IReadOnlyDictionary<string, string> GrammarResources,
        IReadOnlyDictionary<string, string> Synthetic);

    public static IReadOnlyList<CodeLanguage> Languages => Known.Value.Languages;

    /// <summary>The language of a file, by its name (project.pad), a pattern (*.web.flet), then its extension.</summary>
    public static CodeLanguage? ForFile(string path)
    {
        string name = Path.GetFileName(path);
        IReadOnlyList<CodeLanguage> languages = Known.Value.Languages;
        foreach (CodeLanguage language in languages)
            if (language.FileNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                return language;
        foreach (CodeLanguage language in languages)
            foreach (string pattern in language.FilePatterns)
                if (pattern.StartsWith('*') && name.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase))
                    return language;
        string extension = Path.GetExtension(name);
        if (extension.Length == 0)
            return null;
        return languages.FirstOrDefault(language => language.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The language of a Markdown code block, by its info string's first word: an id, an alias, or an extension.</summary>
    public static CodeLanguage? ForFence(string? info)
    {
        string word = (info ?? "").Trim().Split([' ', '\t', ','], 2)[0].Trim('{', '}', '.');
        if (word.Length == 0 || word.Length > 40)
            return null;
        IReadOnlyList<CodeLanguage> languages = Known.Value.Languages;
        return languages.FirstOrDefault(language => string.Equals(language.Id, word, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(language => language.Aliases.Contains(word, StringComparer.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(language => language.Extensions.Contains("." + word, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The code cut into pieces of a kind ("" for plain); one plain piece when it cannot be coloured.</summary>
    public static IReadOnlyList<SiteModels.Token> Tokens(CodeLanguage? language, string code)
    {
        if (language is null || language.Engine == CodeEngine.None || code.Length > MaxChars)
            return [new SiteModels.Token("", code)];
        if (language.Engine == CodeEngine.Froglet)
            return FrogletHighlighter.Tokens(code);
        Grammar? grammar = GrammarOf(language.ScopeName!);
        if (grammar is null)
            return [new SiteModels.Token("", code)];
        TokenKind[] kinds = new Tokenizer(grammar, GrammarOf, Budget).Run(code);
        return Pieces(code, kinds);
    }

    /// <summary>Characters of the same kind joined into one piece.</summary>
    internal static IReadOnlyList<SiteModels.Token> Pieces(string code, TokenKind[] kinds)
    {
        List<SiteModels.Token> pieces = [];
        int start = 0;
        for (int index = 1; index <= code.Length; index++)
        {
            if (index < code.Length && kinds[index] == kinds[start])
                continue;
            pieces.Add(new SiteModels.Token(Scopes.NameOf(kinds[start]), code[start..index]));
            start = index;
        }
        return pieces;
    }

    /// <summary>A grammar by its scope name, read the first time it is asked for; null when there is none.</summary>
    internal static Grammar? GrammarOf(string scopeName) => Grammars.GetOrAdd(scopeName, scope => new Lazy<Grammar?>(() =>
    {
        Catalog catalog = Known.Value;
        if (catalog.Synthetic.TryGetValue(scope, out string? synthetic))
            return Grammar.Read(synthetic);
        return catalog.GrammarResources.TryGetValue(scope, out string? resource) ? Grammar.Read(ReadResource(resource)) : null;
    })).Value;

    private static string ReadResource(string name)
    {
        using Stream stream = typeof(CodeHighlighter).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("frogpkg is missing its resource " + name);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static Catalog Load()
    {
        Assembly assembly = typeof(CodeHighlighter).Assembly;
        Dictionary<string, string> grammars = new(StringComparer.Ordinal);
        Dictionary<string, string> synthetic = new(StringComparer.Ordinal);
        List<CodeLanguage> languages = [];
        foreach (string resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!resource.StartsWith(GrammarPrefix, StringComparison.Ordinal) || !resource.EndsWith(".tmLanguage.json", StringComparison.Ordinal))
                continue;
            using JsonDocument document = JsonDocument.Parse(ReadResource(resource), Lenient);
            if (document.RootElement.TryGetProperty("scopeName", out JsonElement scope) && scope.GetString() is { } scopeName)
                grammars.TryAdd(scopeName, resource);
        }
        // Froglet's own languages first: their extensions win.
        foreach (string resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!resource.StartsWith(LanguagePrefix, StringComparison.Ordinal) || !resource.EndsWith("language.json", StringComparison.Ordinal))
                continue;
            if (FromEditors(JsonNode.Parse(ReadResource(resource), documentOptions: Lenient)!.AsObject(), grammars, synthetic) is { } language)
                languages.Add(language);
        }
        JsonArray others = JsonNode.Parse(ReadResource(GrammarPrefix + "languages.json"), documentOptions: Lenient)!["languages"]!.AsArray();
        foreach (JsonNode? entry in others)
        {
            JsonObject item = entry!.AsObject();
            string scopeName = (string)item["scopeName"]!;
            languages.Add(new CodeLanguage((string)item["id"]!, (string)item["displayName"]!, Strings(item["aliases"]), Strings(item["extensions"]),
                Strings(item["filenames"]), [], grammars.ContainsKey(scopeName) ? CodeEngine.TextMate : CodeEngine.None, scopeName));
        }
        return new Catalog(languages, grammars, synthetic);
    }

    /// <summary>A language of Editors/Languages: Froglet and its variants by the lexer, the others by their grammar.</summary>
    private static CodeLanguage? FromEditors(JsonObject item, Dictionary<string, string> grammars, Dictionary<string, string> synthetic)
    {
        if (item["id"] is not JsonValue idValue || idValue.GetValue<string>() is not { Length: > 0 } id)
            return null;
        string displayName = (string?)item["displayName"] ?? id;
        JsonObject? match = item["match"] as JsonObject;
        List<string> aliases = [.. Strings(item["aliases"]).Select(alias => alias.ToLowerInvariant()).Where(alias => !alias.Contains(' '))];
        JsonObject? grammar = item["grammar"] as JsonObject;
        string? scopeName = (string?)grammar?["scopeName"];
        string kind = (string?)item["kind"] ?? "language";
        string? baseId = (string?)item["base"];
        CodeEngine engine;
        if (id is "froglet" or "froglet-interface" || kind == "variant" && baseId == "froglet")
            engine = CodeEngine.Froglet;
        else if (scopeName is not null && grammars.ContainsKey(scopeName))
            engine = CodeEngine.TextMate;
        else if (Basic(item) is { } basic)
        {
            scopeName = "source.frogpkg.basic." + id;
            synthetic[scopeName] = basic;
            engine = CodeEngine.TextMate;
        }
        else
            engine = CodeEngine.None;
        return new CodeLanguage(id, displayName, aliases, Strings(match?["extensions"]), Strings(match?["filenames"]),
            Strings(match?["patterns"]), engine, scopeName);
    }

    /// <summary>A grammar for a language that has none: its comments and quoted strings, and numbers.</summary>
    private static string? Basic(JsonObject item)
    {
        JsonArray patterns = [];
        if ((string?)item["comments"]?["line"] is { Length: > 0 } line)
            patterns.Add(new JsonObject { ["match"] = System.Text.RegularExpressions.Regex.Escape(line) + ".*$", ["name"] = "comment.line" });
        if (item["comments"]?["block"] is JsonArray { Count: 2 } block)
            patterns.Add(new JsonObject
            {
                ["begin"] = System.Text.RegularExpressions.Regex.Escape((string)block[0]!),
                ["end"] = System.Text.RegularExpressions.Regex.Escape((string)block[1]!),
                ["name"] = "comment.block",
            });
        foreach (string quote in Strings(item["quotes"]))
        {
            string escaped = System.Text.RegularExpressions.Regex.Escape(quote);
            patterns.Add(new JsonObject
            {
                ["begin"] = escaped, ["end"] = escaped + "|$", ["name"] = "string.quoted",
                ["patterns"] = new JsonArray(new JsonObject { ["match"] = @"\\.", ["name"] = "constant.character.escape" }),
            });
        }
        if (patterns.Count == 0)
            return null;
        patterns.Add(new JsonObject { ["match"] = @"\b\d+(?:\.\d+)?\b", ["name"] = "constant.numeric" });
        return new JsonObject { ["scopeName"] = "source.frogpkg.basic." + (string)item["id"]!, ["patterns"] = patterns }.ToJsonString();
    }

    private static IReadOnlyList<string> Strings(JsonNode? node) =>
        node is JsonArray array ? [.. array.Select(value => (string?)value).OfType<string>()] : [];
}
