using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.LanguageServer.Registry;

/// <summary>Where a registry entry came from.</summary>
public enum LanguageSource
{
    /// <summary>Shipped with the server (<c>Editors/Languages</c>, copied beside it as <c>languages/</c>).</summary>
    Builtin,

    /// <summary>A folder named by <c>--languages</c> or <c>FROGLET_LANGUAGES</c>.</summary>
    Configured,

    /// <summary>A workspace's <c>.froglet/languages</c> or an installed package's <c>languages</c> folder.</summary>
    Workspace,
}

/// <summary>A token type an analyzer emits beyond the standard ones, with the standard type editors fall back to.</summary>
public sealed record LanguageTokenType(string Id, string SuperType, string Description);

/// <summary>What the declarative analyzer colours: words and delimiters, nothing that needs a parser.</summary>
public sealed record LexicalRules(
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Constants,
    string? LineComment,
    (string Open, string Close)? BlockComment,
    IReadOnlyList<string> Strings,
    bool Numbers,
    string Operators,
    bool CaseSensitive)
{
    public static LexicalRules Empty { get; } = new([], [], [], null, null, [], true, "", true);
}

/// <summary>
/// One <c>language.json</c> of the registry (Editors/Languages/registry.schema.json, schema version 1): a language,
/// or a variant of one with options for its analyzer.
/// </summary>
/// <remarks>
/// A manifest is data. It can name only an analyzer compiled into the server (<see cref="KnownAnalyzers"/>), so a
/// language package from a cloned folder makes the server read words and file names, never run anything
/// (Docs/froglet/security.md: the server only reads files).
/// </remarks>
public sealed record LanguageManifest
{
    internal ProjectSystem.FletProjectManifest? Project { get; init; }

    /// <summary>The schema version this server reads.</summary>
    public const int SchemaVersion = 1;

    /// <summary>A manifest larger than this is refused unread.</summary>
    public const int MaximumBytes = 256 * 1024;

    /// <summary>The analyzers compiled into the server.</summary>
    public static IReadOnlyList<string> KnownAnalyzers { get; } = ["froglet", "froglet-project", "moss", "declarative", "workbench", "fgram", "none"];

    /// <summary>The token types every LSP client knows (LSP 3.17 §semanticTokens).</summary>
    public static IReadOnlySet<string> StandardTokenTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "namespace", "type", "class", "enum", "interface", "struct", "typeParameter", "parameter", "variable",
        "property", "enumMember", "event", "function", "method", "macro", "keyword", "modifier", "comment",
        "string", "number", "regexp", "operator", "decorator",
    };

    private static readonly Regex IdPattern = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ExtensionPattern = new("^\\.[A-Za-z0-9][A-Za-z0-9_-]*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex TokenTypePattern = new("^[a-z][A-Za-z0-9]*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public required string Id { get; init; }
    public required string Kind { get; init; }
    public string? Base { get; init; }
    public required string DisplayName { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];
    public string? Description { get; init; }
    public IReadOnlyList<string> Extensions { get; init; } = [];
    public IReadOnlyList<string> Filenames { get; init; } = [];
    public IReadOnlyList<string> Patterns { get; init; } = [];

    /// <summary><c>own</c> or <c>base</c>, after the default is applied.</summary>
    public required string EditorIdentity { get; init; }

    public string? LineComment { get; init; }
    public (string Open, string Close)? BlockComment { get; init; }
    public IReadOnlyList<(string Open, string Close)> Brackets { get; init; } = [];

    /// <summary><c>generated</c>, <c>provided</c>, <c>base</c> or <c>none</c>.</summary>
    public string GrammarKind { get; init; } = "none";

    public string? ScopeName { get; init; }
    public IReadOnlyDictionary<string, string> EmbeddedLanguages { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<LanguageTokenType> TokenTypes { get; init; } = [];

    /// <summary>The analyzer named by the manifest itself; null for a variant that inherits it.</summary>
    public string? Analyzer { get; init; }

    /// <summary>The options as written, already checked (<see cref="ReadOptions"/>).</summary>
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>();

    public LexicalRules Lexical { get; init; } = LexicalRules.Empty;

    /// <summary>
    /// For the workbench analyzer: the file name of the language's declaration beside the manifest (a .fgram file,
    /// Docs/DESIGN-LANG-WORKBENCH.md §3). The declaration is data the workbench interprets, never code.
    /// </summary>
    public string? WorkbenchGrammar { get; init; }
    public LanguageSource Source { get; init; }

    /// <summary>The manifest's file, or null for one built in memory (tests).</summary>
    public string? ManifestPath { get; init; }

    /// <summary>Whether editors give these files this entry's id.</summary>
    public bool HasOwnEditorIdentity => EditorIdentity == "own";

    /// <summary>Reads a manifest; a problem is a sentence for the person who wrote it, and the entry is then null.</summary>
    public static LanguageManifest? Parse(string json, string? path, LanguageSource source, out string? problem)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 16,
            });
            return Read(document.RootElement, path, source, out problem);
        }
        catch (JsonException exception)
        {
            problem = $"not valid JSON: {exception.Message}";
            return null;
        }
        catch (ManifestException exception)
        {
            problem = exception.Message;
            return null;
        }
    }

    private static LanguageManifest Read(JsonElement root, string? path, LanguageSource source, out string? problem)
    {
        problem = null;
        if (root.ValueKind != JsonValueKind.Object)
            throw new ManifestException("a manifest is a JSON object");

        if (!root.TryGetProperty("schemaVersion", out JsonElement version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int number) || number != SchemaVersion)
        {
            throw new ManifestException($"schemaVersion must be {SchemaVersion} (this server reads version {SchemaVersion} only)");
        }

        string id = RequiredString(root, "id");
        if (!IdPattern.IsMatch(id) || id.Length > 64)
            throw new ManifestException($"id '{id}' is not a language id (lowercase letters, digits and single hyphens)");

        string kind = RequiredString(root, "kind");
        if (kind is not ("language" or "variant"))
            throw new ManifestException($"kind '{kind}' is neither language nor variant");

        string? baseId = OptionalString(root, "base");
        if (kind == "variant" && baseId is null)
            throw new ManifestException("a variant names its base");
        if (kind == "language" && baseId is not null)
            throw new ManifestException("a language has no base: make it a variant");
        if (baseId is not null && !IdPattern.IsMatch(baseId))
            throw new ManifestException($"base '{baseId}' is not a language id");

        string displayName = RequiredString(root, "displayName");

        IReadOnlyList<string> extensions = [];
        IReadOnlyList<string> filenames = [];
        IReadOnlyList<string> patterns = [];
        if (!root.TryGetProperty("match", out JsonElement match) || match.ValueKind != JsonValueKind.Object)
            throw new ManifestException("match is required: extensions, filenames or patterns");
        extensions = StringArray(match, "extensions", 16);
        filenames = StringArray(match, "filenames", 16);
        patterns = StringArray(match, "patterns", 16);
        foreach (string extension in extensions)
        {
            if (!ExtensionPattern.IsMatch(extension) || extension.Length > 32)
                throw new ManifestException($"extension '{extension}' must look like .ext");
        }
        foreach (string filename in filenames)
        {
            if (!FileNamePattern.IsPlainName(filename))
                throw new ManifestException($"file name '{filename}' must be a plain name (letters, digits, . _ + -)");
        }
        foreach (string pattern in patterns)
        {
            if (!FileNamePattern.IsValid(pattern))
                throw new ManifestException($"pattern '{pattern}' must be a file name with exactly one * and no folder");
        }
        if (extensions.Count + filenames.Count + patterns.Count == 0)
            throw new ManifestException("match recognises no file");

        string identity = OptionalString(root, "editorIdentity")
            ?? (kind == "variant" && extensions.Count == 0 && filenames.Count == 0 ? "base" : "own");
        if (identity is not ("own" or "base"))
            throw new ManifestException($"editorIdentity '{identity}' is neither own nor base");

        string? lineComment = null;
        (string, string)? blockComment = null;
        if (root.TryGetProperty("comments", out JsonElement comments) && comments.ValueKind == JsonValueKind.Object)
        {
            lineComment = OptionalString(comments, "line");
            blockComment = OptionalPair(comments, "block");
        }

        List<(string, string)> brackets = [];
        if (root.TryGetProperty("brackets", out JsonElement bracketList) && bracketList.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement pair in bracketList.EnumerateArray().Take(8))
                brackets.Add(Pair(pair, "brackets"));
        }

        string grammarKind = "none";
        string? scopeName = null;
        if (root.TryGetProperty("grammar", out JsonElement grammar) && grammar.ValueKind == JsonValueKind.Object)
        {
            grammarKind = RequiredString(grammar, "kind");
            if (grammarKind is not ("generated" or "provided" or "base" or "none"))
                throw new ManifestException($"grammar kind '{grammarKind}' is unknown");
            scopeName = OptionalString(grammar, "scopeName");
        }

        Dictionary<string, string> embedded = new(StringComparer.Ordinal);
        if (root.TryGetProperty("embeddedLanguages", out JsonElement embeddedObject) &&
            embeddedObject.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in embeddedObject.EnumerateObject().Take(8))
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                    embedded[property.Name] = property.Value.GetString()!;
            }
        }

        List<LanguageTokenType> tokenTypes = [];
        if (root.TryGetProperty("semanticTokenTypes", out JsonElement types) && types.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement type in types.EnumerateArray())
            {
                if (tokenTypes.Count == 16)
                    throw new ManifestException("at most 16 semantic token types");
                string typeId = RequiredString(type, "id");
                string superType = RequiredString(type, "superType");
                if (!TokenTypePattern.IsMatch(typeId))
                    throw new ManifestException($"token type '{typeId}' must be a camelCase word");
                if (StandardTokenTypes.Contains(typeId))
                    throw new ManifestException($"token type '{typeId}' is a standard token type already");
                if (!StandardTokenTypes.Contains(superType))
                    throw new ManifestException($"token type '{typeId}' falls back to '{superType}', which is not a standard token type");
                tokenTypes.Add(new LanguageTokenType(typeId, superType, OptionalString(type, "description") ?? ""));
            }
        }

        string? analyzer = OptionalString(root, "analyzer");
        if (analyzer is not null && !KnownAnalyzers.Contains(analyzer))
        {
            throw new ManifestException(
                $"analyzer '{analyzer}' is not one of this server's ({string.Join(", ", KnownAnalyzers)}); " +
                "a manifest cannot bring code");
        }
        if (kind == "language" && analyzer is null)
            throw new ManifestException("a language names its analyzer (none when the server should not claim its files)");

        return new LanguageManifest
        {
            Id = id,
            Kind = kind,
            Base = baseId,
            DisplayName = displayName,
            Aliases = StringArray(root, "aliases", 8),
            Description = OptionalString(root, "description"),
            Extensions = extensions,
            Filenames = filenames,
            Patterns = patterns,
            EditorIdentity = identity,
            LineComment = lineComment,
            BlockComment = blockComment,
            Brackets = brackets,
            GrammarKind = grammarKind,
            ScopeName = scopeName,
            EmbeddedLanguages = embedded,
            TokenTypes = tokenTypes,
            Analyzer = analyzer,
            Options = ReadOptions(root),
            Lexical = ReadLexical(root),
            WorkbenchGrammar = ReadWorkbench(root, analyzer),
            Source = source,
            ManifestPath = path,
        };
    }

    /// <summary>
    /// <c>"workbench": { "grammar": "dialogue.fgram" }</c>: required by the workbench analyzer, refused with any other;
    /// a plain file name, so a manifest cannot point the server outside its own folder.
    /// </summary>
    private static string? ReadWorkbench(JsonElement root, string? analyzer)
    {
        bool present = root.TryGetProperty("workbench", out JsonElement workbench);
        if (analyzer != "workbench")
        {
            if (present)
                throw new ManifestException("workbench is read with \"analyzer\": \"workbench\" only");
            return null;
        }
        if (!present || workbench.ValueKind != JsonValueKind.Object)
            throw new ManifestException("the workbench analyzer needs \"workbench\": { \"grammar\": \"<name>.fgram\" }");
        string grammar = RequiredString(workbench, "grammar");
        if (!FileNamePattern.IsPlainName(grammar) || !grammar.EndsWith(".fgram", StringComparison.Ordinal))
            throw new ManifestException($"workbench grammar '{grammar}' must be a .fgram file beside the manifest");
        return grammar;
    }

    /// <summary>
    /// The options, checked against what the analyzers read: an option no analyzer knows, or a value it does not
    /// accept, is refused rather than silently ignored.
    /// </summary>
    private static Dictionary<string, string> ReadOptions(JsonElement root)
    {
        Dictionary<string, string> options = new(StringComparer.Ordinal);
        if (!root.TryGetProperty("options", out JsonElement element) || element.ValueKind != JsonValueKind.Object)
            return options;

        foreach (JsonProperty property in element.EnumerateObject())
        {
            string value = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString()!,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => throw new ManifestException($"option '{property.Name}' must be a string or a boolean"),
            };
            bool accepted = property.Name switch
            {
                "target" => value is "web" or "native",
                "formFactor" => value is "mobile" or "tablet" or "desktop",
                "markup" or "contract" => value is "true" or "false",
                _ => throw new ManifestException(
                    $"option '{property.Name}' is unknown (target, formFactor, markup, contract)"),
            };
            if (!accepted)
                throw new ManifestException($"option {property.Name} = '{value}' is not accepted");
            options[property.Name] = value;
        }

        return options;
    }

    private static LexicalRules ReadLexical(JsonElement root)
    {
        if (!root.TryGetProperty("lexical", out JsonElement lexical) || lexical.ValueKind != JsonValueKind.Object)
            return LexicalRules.Empty;

        IReadOnlyList<string> Words(string name)
        {
            IReadOnlyList<string> words = StringArray(lexical, name, 512);
            foreach (string word in words)
            {
                if (word.Length is 0 or > 64 || word.Any(char.IsWhiteSpace))
                    throw new ManifestException($"lexical.{name}: '{word}' is not a word");
            }
            return words;
        }

        string operators = OptionalString(lexical, "operators") ?? "";
        if (operators.Length > 64)
            throw new ManifestException("lexical.operators: at most 64 characters");

        return new LexicalRules(
            Words("keywords"),
            Words("types"),
            Words("constants"),
            OptionalString(lexical, "lineComment"),
            OptionalPair(lexical, "blockComment"),
            StringArray(lexical, "strings", 4),
            !lexical.TryGetProperty("numbers", out JsonElement numbers) || numbers.ValueKind != JsonValueKind.False,
            operators,
            !lexical.TryGetProperty("caseSensitive", out JsonElement sensitive) || sensitive.ValueKind != JsonValueKind.False);
    }

    private static string RequiredString(JsonElement element, string name) =>
        OptionalString(element, name) ?? throw new ManifestException($"{name} is required");

    private static string? OptionalString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new ManifestException($"{name} must be a string");
        string text = value.GetString()!;
        if (text.Length > 400)
            throw new ManifestException($"{name} is longer than 400 characters");
        return text;
    }

    private static List<string> StringArray(JsonElement element, string name, int maximum)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return [];
        if (value.ValueKind != JsonValueKind.Array)
            throw new ManifestException($"{name} must be an array of strings");
        List<string> items = [];
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (items.Count == maximum)
                throw new ManifestException($"{name}: at most {maximum} entries");
            if (item.ValueKind != JsonValueKind.String)
                throw new ManifestException($"{name} must be an array of strings");
            items.Add(item.GetString()!);
        }
        return items;
    }

    private static (string, string)? OptionalPair(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null
            ? Pair(value, name)
            : null;

    private static (string, string) Pair(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2 ||
            value[0].ValueKind != JsonValueKind.String || value[1].ValueKind != JsonValueKind.String ||
            value[0].GetString()!.Length is 0 or > 8 || value[1].GetString()!.Length is 0 or > 8)
        {
            throw new ManifestException($"{name} must be a pair of short strings, [open, close]");
        }
        return (value[0].GetString()!, value[1].GetString()!);
    }

    private sealed class ManifestException(string message) : Exception(message);
}

/// <summary>A file-name pattern of the registry: one <c>*</c>, no folder (<c>*.web.flet</c>).</summary>
/// <remarks>
/// Names and patterns reach editors as globs (<c>**/</c> + pattern) and Lua patterns, so they hold only characters
/// no glob, Lua pattern or file system reads specially: letters, digits, <c>. _ + -</c>, and never <c>..</c>. A
/// <c>?</c>, <c>[</c>, <c>{</c>, <c>:</c> (an NTFS stream), a separator or a control character is refused.
/// </remarks>
public static class FileNamePattern
{
    private static readonly Regex PlainName = new("^[A-Za-z0-9._+-]+\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex OneStar = new("^[A-Za-z0-9._+-]*\\*[A-Za-z0-9._+-]*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Whether <paramref name="name"/> can be a file name of the registry (<c>project.pad</c>).</summary>
    public static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 128 && PlainName.IsMatch(name) && !name.Contains("..", StringComparison.Ordinal) &&
        name != ".";

    public static bool IsValid(string pattern) =>
        pattern.Length is > 1 and <= 128 && OneStar.IsMatch(pattern) && !pattern.Contains("..", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="fileName"/> matches; case-insensitive, as file systems mostly are here.</summary>
    public static bool Matches(string pattern, string fileName)
    {
        int star = pattern.IndexOf('*');
        string prefix = pattern[..star];
        string suffix = pattern[(star + 1)..];
        return fileName.Length >= prefix.Length + suffix.Length &&
               fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
               fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }
}
