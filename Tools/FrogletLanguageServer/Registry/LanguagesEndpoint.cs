using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Froglet.LanguageServer.Registry;

/// <summary>Resolve the nearest project before an editor has assigned a language id to a file.</summary>
public sealed class DocumentLanguageParams
{
    public string Uri { get; set; } = "";
}

public sealed class DocumentLanguageResult
{
    public bool Workbench { get; set; }

    public static DocumentLanguageResult Resolve(LanguageRegistry registry, string uri)
    {
        if (!System.Uri.TryCreate(uri, UriKind.Absolute, out var file) || !file.IsFile || file.IsUnc)
            return new();
        // Use the same decoder as didOpen. VS Code escapes the drive colon in file:///c%3A/...
        string path = DocumentUri.Parse(uri).GetFileSystemPath();
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return new();
        return new() { Workbench = registry.Resolve(path)?.AnalyzerId == "workbench" };
    }
}

/// <summary>Request payload for <c>froglet/languages</c> (none needed).</summary>
public sealed class LanguagesParams
{
}

/// <summary>How one entry recognises its files.</summary>
public sealed class LanguageMatchDto
{
    public List<string> Extensions { get; set; } = [];
    public List<string> Filenames { get; set; } = [];
    public List<string> Patterns { get; set; } = [];
}

/// <summary>A token type a language adds, with the standard one to colour it as.</summary>
public sealed class LanguageTokenTypeDto
{
    public string Id { get; set; } = string.Empty;
    public string SuperType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>One registry entry as a client sees it.</summary>
public sealed class LanguageEntryDto
{
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = "language";
    public string? Base { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public List<string> Aliases { get; set; } = [];
    public LanguageMatchDto Match { get; set; } = new();

    /// <summary>The language id editors give these files: the entry's own, or its base's.</summary>
    public string EditorLanguage { get; set; } = string.Empty;

    /// <summary>The analyzer the server runs on them; <c>none</c> when it does not claim them.</summary>
    public string Analyzer { get; set; } = "none";

    /// <summary>The entry's own options (a file matched by several variants gets them all).</summary>
    public Dictionary<string, string> Options { get; set; } = [];

    public string? LineComment { get; set; }
    public List<string>? BlockComment { get; set; }
    public List<List<string>> Brackets { get; set; } = [];

    /// <summary><c>generated</c>, <c>provided</c>, <c>base</c> or <c>none</c>: whether editors have a grammar for it.</summary>
    public string Grammar { get; set; } = "none";

    public List<LanguageTokenTypeDto> SemanticTokenTypes { get; set; } = [];

    /// <summary><c>builtin</c>, <c>configured</c> or <c>workspace</c>.</summary>
    public string Source { get; set; } = "builtin";
}

/// <summary>A manifest the server refused.</summary>
public sealed class LanguageProblemDto
{
    public string? Path { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>Reply payload for <c>froglet/languages</c>.</summary>
public sealed class LanguagesResult
{
    public int SchemaVersion { get; set; } = LanguageManifest.SchemaVersion;
    public List<LanguageEntryDto> Languages { get; set; } = [];

    /// <summary>The semantic token legend, in index order, as the server registered it.</summary>
    public List<string> TokenTypes { get; set; } = [];

    public List<LanguageProblemDto> Problems { get; set; } = [];
}

/// <summary>
/// Answers <c>froglet/languages</c>: the registry, so that a client can claim and colour languages it was not built
/// with (plan §4.3). Announced as <c>experimental.frogletLanguages</c> in the <c>initialize</c> result.
/// </summary>
public static class LanguagesEndpoint
{
    public const string Method = "froglet/languages";

    public const string Capability = "frogletLanguages";

    public static LanguagesResult Describe(LanguageRegistry registry, IReadOnlyList<string> legend) => new()
    {
        Languages = registry.Entries.Select(entry =>
        {
            IReadOnlyList<LanguageManifest> chain = registry.Chain(entry);
            LanguageManifest editorEntry = chain.FirstOrDefault(link => link.HasOwnEditorIdentity) ?? chain[^1];
            return new LanguageEntryDto
            {
                Id = entry.Id,
                Kind = entry.Kind,
                Base = entry.Base,
                DisplayName = entry.DisplayName,
                Aliases = [.. entry.Aliases],
                Match = new LanguageMatchDto
                {
                    Extensions = [.. entry.Extensions],
                    Filenames = [.. entry.Filenames],
                    Patterns = [.. entry.Patterns],
                },
                EditorLanguage = editorEntry.Id,
                Analyzer = chain.Select(link => link.Analyzer).FirstOrDefault(id => id is not null) ?? "none",
                Options = new Dictionary<string, string>(entry.Options),
                LineComment = entry.LineComment,
                BlockComment = entry.BlockComment is { } block ? [block.Open, block.Close] : null,
                Brackets = entry.Brackets.Select(pair => new List<string> { pair.Open, pair.Close }).ToList(),
                Grammar = entry.GrammarKind,
                SemanticTokenTypes = entry.TokenTypes.Select(type => new LanguageTokenTypeDto
                {
                    Id = type.Id,
                    SuperType = type.SuperType,
                    Description = type.Description,
                }).ToList(),
                Source = entry.Source.ToString().ToLowerInvariant(),
            };
        }).ToList(),
        TokenTypes = [.. legend],
        Problems = registry.Problems.Select(problem => new LanguageProblemDto
        {
            Path = problem.Path,
            Message = problem.Message,
        }).ToList(),
    };
}
