using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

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
    /// <summary>A manifest is read only up to this size, as the language server's registry reads it.</summary>
    public const int MaximumManifestBytes = 256 * 1024;

    // The registry's own rules (LanguageManifest): a plain file name in the language's folder, nothing a path or an
    // alternate data stream could hide behind ("C:x.fgram", "a.txt:b.fgram").
    private static readonly Regex GrammarName = new("^[A-Za-z0-9._-]+\\.fgram\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex IdPattern = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ExtensionPattern = new("^\\.[A-Za-z0-9][A-Za-z0-9_-]*\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Keyed by the grammar and the extensions the manifest gives it: the declaration holds both.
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
            if (new FileInfo(manifestPath).Length > MaximumManifestBytes)
                return null;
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
                grammarFile.Length > 128 || !GrammarName.IsMatch(grammarFile))
            {
                return null;
            }
            if (root.GetProperty("id").GetString() is not { Length: <= 64 } id || !IdPattern.IsMatch(id))
                return null;
            List<string> extensions = [];
            if (root.TryGetProperty("match", out JsonElement match) && match.TryGetProperty("extensions", out JsonElement list))
            {
                foreach (JsonElement extension in list.EnumerateArray().Take(64))
                {
                    if (extension.GetString() is { Length: <= 32 } value && ExtensionPattern.IsMatch(value))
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

    internal static LanguageDeclaration LocalGrammar(string root, string module, IReadOnlyList<string> extensions)
    {
        string path = Path.GetFullPath(module, root);
        Extensions.FletPackageResolver.EnsureNoLinks(root, path);
        return Load(new WorkbenchLanguageEntry(Path.GetFileNameWithoutExtension(module),
            Path.GetDirectoryName(path)!, path, extensions));
    }

    /// <summary>The declaration of an entry, read again only when its file changed.</summary>
    /// <exception cref="FgramException">The declaration is refused.</exception>
    public static LanguageDeclaration Load(WorkbenchLanguageEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string id = Path.GetFileName(entry.GrammarPath);
        if (StandardLibrary.Data.DataFormats.IsLanguage(id))
            return new LanguageDeclaration
            {
                Id = id, Folder = entry.Folder, Extensions = entry.Extensions, DataFormat = id["interop.".Length..],
                Start = "Data", Modes = new Dictionary<string, ModeDeclaration>(), Rules = new Dictionary<string, RuleDeclaration>(),
                Recovers = new Dictionary<string, string>(), Lowerings = new Dictionary<string, Template>()
            };
        FileInfo file = new(entry.GrammarPath);
        if (!file.Exists)
            throw new FgramException(entry.GrammarPath, [new FgramProblem(1, 1, "the declaration file does not exist")]);
        // A file far past the reader's cap is refused before it is read into memory.
        if (file.Length > 4L * FgramReader.MaximumBytes)
            throw new FgramException(entry.GrammarPath, [new FgramProblem(1, 1, $"the declaration is larger than {FgramReader.MaximumBytes} bytes")]);
        string key = file.FullName + "|" + string.Join("|", entry.Extensions);
        if (Cache.TryGetValue(key, out var cached) && cached.Written == file.LastWriteTimeUtc && cached.Length == file.Length)
            return cached.Declaration ?? throw cached.Problem!;
        try
        {
            LanguageDeclaration declaration = FgramReader.Read(File.ReadAllText(file.FullName), file.FullName, entry.Folder, entry.Extensions);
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
