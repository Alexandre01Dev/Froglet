using System.Collections.Concurrent;
using System.Text.Json;

namespace Froglet.Workbench;

/// <summary>A registry entry with <c>"analyzer": "workbench"</c>: where its declaration is and what files it claims.</summary>
public sealed record WorkbenchLanguageEntry(string Id, string Folder, string GrammarPath, IReadOnlyList<string> Extensions);

/// <summary>
/// Finds the workbench languages of the registry's folders (each holds <c>&lt;id&gt;/language.json</c>) and reads their
/// declarations, cached by file size and time. The registry itself (every other key of a manifest) is the language
/// server's; this reads only what frog needs to lower a file.
/// </summary>
public static class WorkbenchCatalog
{
    private static readonly ConcurrentDictionary<string, (DateTime Written, long Length, LanguageDeclaration? Declaration, FgramException? Problem)> Cache =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The language folders seen from a project, most specific first: the project's <c>.froglet/languages</c>, its
    /// installed packages' <c>languages</c>, the folders of <c>FROGLET_LANGUAGES</c>, the tool's own <c>languages</c>.
    /// </summary>
    public static IEnumerable<string> FoldersFor(string? projectRoot, string? environmentValue, string? toolFolder)
    {
        if (projectRoot is not null)
        {
            yield return Path.Combine(projectRoot, ".froglet", "languages");
            string packages = Path.Combine(projectRoot, ".frog", "packages");
            if (Directory.Exists(packages))
            {
                foreach (string package in Directory.EnumerateDirectories(packages).Order(StringComparer.Ordinal).Take(256))
                    yield return Path.Combine(package, "languages");
            }
        }
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            foreach (string folder in environmentValue.Split(Path.PathSeparator,
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Path.IsPathFullyQualified(folder))
                    yield return folder;
            }
        }
        if (toolFolder is not null)
            yield return Path.Combine(toolFolder, "languages");
    }

    /// <summary>The workbench languages in <paramref name="folders"/>; a malformed manifest is skipped.</summary>
    public static IReadOnlyList<WorkbenchLanguageEntry> Find(IEnumerable<string> folders)
    {
        List<WorkbenchLanguageEntry> entries = [];
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (string folder in folders)
        {
            if (!Directory.Exists(folder))
                continue;
            foreach (string languageFolder in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal).Take(256))
            {
                string manifest = Path.Combine(languageFolder, "language.json");
                if (!File.Exists(manifest))
                    continue;
                WorkbenchLanguageEntry? entry = ReadEntry(manifest);
                if (entry is not null && ids.Add(entry.Id))
                    entries.Add(entry);
            }
        }
        return entries;
    }

    /// <summary>The entry a manifest describes, or null when it is not a workbench language.</summary>
    public static WorkbenchLanguageEntry? ReadEntry(string manifestPath)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 16,
            });
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("analyzer", out JsonElement analyzer) || analyzer.GetString() != "workbench")
                return null;
            if (!root.TryGetProperty("workbench", out JsonElement workbench) ||
                !workbench.TryGetProperty("grammar", out JsonElement grammar) || grammar.GetString() is not { } grammarFile ||
                grammarFile.Contains('/') || grammarFile.Contains('\\') || !grammarFile.EndsWith(".fgram", StringComparison.Ordinal))
            {
                return null;
            }
            string id = root.GetProperty("id").GetString()!;
            List<string> extensions = [];
            if (root.TryGetProperty("match", out JsonElement match) && match.TryGetProperty("extensions", out JsonElement list))
            {
                foreach (JsonElement extension in list.EnumerateArray())
                {
                    if (extension.GetString() is { } value)
                        extensions.Add(value);
                }
            }
            string folder = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
            return new WorkbenchLanguageEntry(id, folder, Path.Combine(folder, grammarFile), extensions);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException
                                              or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The declaration of an entry, read again only when its file changed.</summary>
    /// <exception cref="FgramException">The declaration is refused.</exception>
    public static LanguageDeclaration Load(WorkbenchLanguageEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        FileInfo file = new(entry.GrammarPath);
        if (!file.Exists)
            throw new FgramException(entry.GrammarPath, [new FgramProblem(1, 1, "the declaration file does not exist")]);
        string key = file.FullName;
        if (Cache.TryGetValue(key, out var cached) && cached.Written == file.LastWriteTimeUtc && cached.Length == file.Length)
            return cached.Declaration ?? throw cached.Problem!;
        try
        {
            LanguageDeclaration declaration = FgramReader.Read(File.ReadAllText(key), key, entry.Folder, entry.Extensions);
            Cache[key] = (file.LastWriteTimeUtc, file.Length, declaration, null);
            return declaration;
        }
        catch (FgramException problem)
        {
            Cache[key] = (file.LastWriteTimeUtc, file.Length, null, problem);
            throw;
        }
    }
}
