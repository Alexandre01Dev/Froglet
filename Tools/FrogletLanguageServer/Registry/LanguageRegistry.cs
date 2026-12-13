using Froglet.ProjectSystem;
using Froglet.Workbench;

namespace Froglet.LanguageServer.Registry;

/// <summary>A manifest the registry could not take, and why.</summary>
public sealed record LanguageRegistryProblem(string? Path, string Message);

/// <summary>
/// What a document is: the entry that names it, the language at the root of its variants, the analyzer that handles
/// it, and the options every matching variant gave that analyzer.
/// </summary>
/// <param name="Entry">The most specific entry with an editor identity of its own (<c>fletx</c> for <c>card.web.fletx</c>).</param>
/// <param name="Root">The language at the root of the variants (<c>froglet</c>).</param>
/// <param name="AnalyzerId">The analyzer: the nearest one named from <paramref name="Entry"/> up to the root.</param>
/// <param name="Options">Every matching variant's options, the most specific last (<c>markup</c>, <c>target</c>).</param>
/// <param name="Variants">The ids of the matching variants, in the order their options were applied.</param>
public sealed record ResolvedLanguage(
    LanguageManifest Entry,
    LanguageManifest Root,
    string AnalyzerId,
    IReadOnlyDictionary<string, string> Options,
    IReadOnlyList<string> Variants)
{
    /// <summary>An option's value, or null.</summary>
    public string? Option(string name) => Options.TryGetValue(name, out string? value) ? value : null;

    /// <summary>Whether a boolean option is on.</summary>
    public bool Flag(string name) => Option(name) == "true";
}

/// <summary>
/// The languages and variants this server understands (LILYFRAME_FLETX_MOSS_PLAN.md §4.1): the ones shipped beside it,
/// the folders the command line or <c>FROGLET_LANGUAGES</c> name, and the workspace's packages. Immutable: loading a
/// workspace makes a new registry.
/// </summary>
public sealed class LanguageRegistry
{
    /// <summary>
    /// A folder with more languages than this is refused whole, unread, so a hostile folder cannot make the server read
    /// forever, nor have it take the first few of a set it was never meant to take in part.
    /// </summary>
    public const int MaximumManifestsPerFolder = 64;

    /// <summary>A folder with more sub-folders than this is refused unlisted (it is not sorted, nor are they opened).</summary>
    public const int MaximumFoldersScanned = 256;

    /// <summary>
    /// One load (the shipped languages and the configured folders, or a workspace's packages) reads at most this many
    /// manifests; the folder that would go beyond it and every folder after it are refused.
    /// </summary>
    public const int MaximumManifestsPerLoad = 256;

    /// <summary>One load reads at most this many bytes of manifests, under the same rule.</summary>
    public const long MaximumBytesPerLoad = 4L * 1024 * 1024;

    private readonly Dictionary<string, LanguageManifest> _byId;

    private LanguageRegistry(IReadOnlyList<LanguageManifest> entries, IReadOnlyList<LanguageRegistryProblem> problems)
    {
        Entries = entries;
        Problems = problems;
        _byId = entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
    }

    /// <summary>An empty registry.</summary>
    public static LanguageRegistry Empty { get; } = new([], []);

    /// <summary>Every entry, in load order (the shipped ones first).</summary>
    public IReadOnlyList<LanguageManifest> Entries { get; }

    /// <summary>The manifests that were refused, and why.</summary>
    public IReadOnlyList<LanguageRegistryProblem> Problems { get; }

    /// <summary>The entry with this id, or null.</summary>
    public LanguageManifest? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The folder of the languages shipped beside the server.</summary>
    public static string BuiltinFolder => Path.Combine(AppContext.BaseDirectory, "languages");

    /// <summary>Reads the shipped languages and the configured folders.</summary>
    public static LanguageRegistry Load(IEnumerable<(string Folder, LanguageSource Source)> folders) =>
        Empty.With(folders);

    /// <summary>A registry with this one's entries plus the manifests found in <paramref name="folders"/>.</summary>
    /// <remarks>
    /// Each folder holds one sub-folder per language with its <c>language.json</c>. An id already present is refused,
    /// so a workspace cannot replace <c>froglet</c>; a variant whose base is missing, or a chain of bases that loops,
    /// is refused too, with its reason in <see cref="Problems"/>.
    /// </remarks>
    public LanguageRegistry With(IEnumerable<(string Folder, LanguageSource Source)> folders)
    {
        List<LanguageManifest> candidates = [];
        List<LanguageRegistryProblem> problems = [.. Problems];
        int manifestsRead = 0;
        long bytesRead = 0;
        bool spent = false;

        foreach ((string folder, LanguageSource source) in folders)
        {
            if (spent)
            {
                problems.Add(new LanguageRegistryProblem(folder, "not read: the language budget of this load is spent"));
                continue;
            }
            if (!Directory.Exists(folder))
                continue;

            string[] manifests;
            try
            {
                string[] directories = Directory.EnumerateDirectories(folder).Take(MaximumFoldersScanned + 1).ToArray();
                if (directories.Length > MaximumFoldersScanned)
                {
                    problems.Add(new LanguageRegistryProblem(folder,
                        $"refused: more than {MaximumFoldersScanned} folders, none read"));
                    continue;
                }

                manifests = directories
                    .Order(StringComparer.Ordinal)
                    .Select(directory => Path.Combine(directory, "language.json"))
                    .Where(File.Exists)
                    .ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add(new LanguageRegistryProblem(folder, $"could not list the folder: {exception.Message}"));
                continue;
            }

            if (manifests.Length > MaximumManifestsPerFolder)
            {
                problems.Add(new LanguageRegistryProblem(folder,
                    $"refused: more than {MaximumManifestsPerFolder} languages, none read"));
                continue;
            }
            if (manifestsRead + manifests.Length > MaximumManifestsPerLoad)
            {
                problems.Add(new LanguageRegistryProblem(folder,
                    $"refused: more than {MaximumManifestsPerLoad} languages in one load, none read"));
                spent = true;
                continue;
            }

            // A folder is taken whole or not at all: one over the byte budget leaves nothing of it behind.
            List<LanguageManifest> taken = [];
            List<LanguageRegistryProblem> refused = [];
            foreach (string path in manifests)
            {
                LanguageManifest? manifest = ReadManifest(path, source, MaximumBytesPerLoad - bytesRead,
                    out long length, out string? problem);
                bytesRead += length;
                manifestsRead++;
                if (bytesRead > MaximumBytesPerLoad)
                {
                    spent = true;
                    break;
                }
                if (manifest is null)
                    refused.Add(new LanguageRegistryProblem(path, problem!));
                else
                    taken.Add(manifest);
            }

            if (spent)
            {
                problems.Add(new LanguageRegistryProblem(folder,
                    $"refused: more than {MaximumBytesPerLoad / 1024} KB of languages in one load, none taken"));
                continue;
            }
            candidates.AddRange(taken);
            problems.AddRange(refused);
        }

        return Combine(candidates, problems);
    }

    /// <summary>The same entries, with more problems found by whoever chose the folders.</summary>
    public LanguageRegistry WithProblems(IEnumerable<LanguageRegistryProblem> problems) =>
        new(Entries, [.. Problems, .. problems]);

    /// <summary>A registry with this one's entries plus <paramref name="manifests"/> (tests build them in memory).</summary>
    public LanguageRegistry With(IEnumerable<LanguageManifest> manifests) => Combine([.. manifests], [.. Problems]);

    private LanguageRegistry Combine(List<LanguageManifest> candidates, List<LanguageRegistryProblem> problems)
    {
        Dictionary<string, LanguageManifest> accepted = new(_byId, StringComparer.Ordinal);
        List<LanguageManifest> ordered = [.. Entries];

        foreach (LanguageManifest candidate in candidates)
        {
            if (accepted.ContainsKey(candidate.Id))
            {
                problems.Add(new LanguageRegistryProblem(candidate.ManifestPath,
                    $"'{candidate.Id}' is already defined; a language cannot be replaced"));
                continue;
            }

            accepted[candidate.Id] = candidate;
            ordered.Add(candidate);
        }

        // Variants whose base is missing or whose bases loop are dropped, until nothing changes: dropping one can
        // orphan another.
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (LanguageManifest entry in ordered.ToArray())
            {
                string? problem = ChainProblem(entry, accepted) ?? ShippedRootProblem(entry, accepted);
                if (problem is null)
                    continue;

                problems.Add(new LanguageRegistryProblem(entry.ManifestPath, problem));
                accepted.Remove(entry.Id);
                ordered.Remove(entry);
                changed = true;
            }
        }

        return new LanguageRegistry(ordered, problems);
    }

    private static string? ChainProblem(LanguageManifest entry, Dictionary<string, LanguageManifest> entries)
    {
        HashSet<string> seen = new(StringComparer.Ordinal) { entry.Id };
        LanguageManifest current = entry;
        while (current.Base is { } baseId)
        {
            if (!entries.TryGetValue(baseId, out LanguageManifest? next))
                return $"'{entry.Id}' derives from '{baseId}', which is not registered";
            if (!seen.Add(baseId))
                return $"'{entry.Id}' derives from itself through '{baseId}'";
            current = next;
        }
        return null;
    }

    /// <summary>
    /// A package may add variants of a shipped language (options for its analyzer), not swap that analyzer: a variant
    /// that names one of its own would let a package turn off or replace the analysis of files the user wrote.
    /// </summary>
    private static string? ShippedRootProblem(LanguageManifest entry, Dictionary<string, LanguageManifest> entries)
    {
        if (entry.Source == LanguageSource.Builtin || entry.Analyzer is null)
            return null;
        LanguageManifest current = entry;
        while (current.Base is { } baseId && entries.TryGetValue(baseId, out LanguageManifest? next))
            current = next;
        return current.Source == LanguageSource.Builtin && !ReferenceEquals(current, entry)
            ? $"'{entry.Id}' is a variant of the shipped '{current.Id}' and cannot name an analyzer of its own"
            : null;
    }

    /// <summary>
    /// Reads at most <see cref="LanguageManifest.MaximumBytes"/> (or <paramref name="budget"/>) plus one byte, whatever
    /// the file says its length is: a link's length, or a file that grows while it is read, cannot get past the cap.
    /// </summary>
    private static LanguageManifest? ReadManifest(string path, LanguageSource source, long budget, out long length,
        out string? problem)
    {
        length = 0;
        try
        {
            int limit = (int)Math.Min(LanguageManifest.MaximumBytes, Math.Max(budget, 0)) + 1;
            byte[] buffer = new byte[limit];
            using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
            {
                int read;
                while (length < limit && (read = stream.Read(buffer, (int)length, limit - (int)length)) > 0)
                    length += read;
            }

            if (length > LanguageManifest.MaximumBytes)
            {
                problem = $"larger than {LanguageManifest.MaximumBytes / 1024} KB";
                return null;
            }

            string json;
            using (StreamReader reader = new(new MemoryStream(buffer, 0, (int)length), System.Text.Encoding.UTF8,
                       detectEncodingFromByteOrderMarks: true))
            {
                json = reader.ReadToEnd();
            }

            LanguageManifest? manifest = LanguageManifest.Parse(json, path, source, out problem);
            if (manifest is not null && !string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), manifest.Id,
                    StringComparison.Ordinal))
            {
                problem = $"the folder of '{manifest.Id}' must be named {manifest.Id}";
                return null;
            }
            return manifest;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = $"could not be read: {exception.Message}";
            return null;
        }
    }

    /// <summary>The chain from <paramref name="entry"/> to its root language, <paramref name="entry"/> first.</summary>
    public IReadOnlyList<LanguageManifest> Chain(LanguageManifest entry)
    {
        List<LanguageManifest> chain = [entry];
        while (chain[^1].Base is { } baseId && _byId.TryGetValue(baseId, out LanguageManifest? next))
            chain.Add(next);
        return chain;
    }

    /// <summary>The root language of an entry.</summary>
    public LanguageManifest RootOf(LanguageManifest entry) => Chain(entry)[^1];

    /// <summary>
    /// How specifically an entry recognises <paramref name="fileName"/>: the length of the matching extension, name
    /// or pattern (without its star), or -1. <c>*.web.fletx</c> (10) beats <c>.fletx</c> (6), which beats <c>.flet</c>.
    /// </summary>
    public static int Specificity(LanguageManifest entry, string fileName)
    {
        int best = -1;
        foreach (string filename in entry.Filenames)
        {
            if (string.Equals(filename, fileName, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 1000 + filename.Length);
        }
        foreach (string extension in entry.Extensions)
        {
            if (fileName.Length > extension.Length && fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, extension.Length);
        }
        foreach (string pattern in entry.Patterns)
        {
            if (FileNamePattern.Matches(pattern, fileName))
                best = Math.Max(best, pattern.Length - 1);
        }
        return best;
    }

    // Project entries advertise selectors only. Resolve reads the nearest manifest again for each
    // document so that two workspace roots can give the same suffix different meanings.
    internal static FletProjectManifest? ProjectAt(string directory, bool ancestors)
    {
        for (string? root = directory; root != null; root = ancestors ? Path.GetDirectoryName(root) : null)
        {
            if (FletProjectManifest.FindIn(root) is not { } path)
                continue;
            using StreamReader reader = new(path);
            char[] text = new char[(int)Math.Min(reader.BaseStream.Length, FletManifestSyntax.MaxTextLength) + 1];
            int length = reader.ReadBlock(text, 0, text.Length);
            return length == text.Length ? null : FletProjectManifest.ParsePackageManifest(new string(text, 0, length), path).Manifest;
        }
        return null;
    }

    internal static LanguageManifest? ProjectEntry(FletProjectManifest project, string path)
    {
        if (FletModularity.LanguageFor(path, project) is not { } mapped)
            return null;
        return new()
        {
            Id = "project-" + mapped.Extensions[0][1..].ToLowerInvariant(), Kind = "language",
            DisplayName = mapped.Id, EditorIdentity = "own", Project = project,
            Extensions = mapped.Extensions, WorkbenchGrammar = Path.GetFileName(mapped.GrammarPath),
            Analyzer = "workbench", Source = LanguageSource.Workspace, ManifestPath = mapped.GrammarPath
        };
    }

    /// <summary>
    /// What a file is, from its name first and then from the language id its editor sent; null when the server does
    /// not know it.
    /// </summary>
    public ResolvedLanguage? Resolve(string filePath, string? clientLanguageId = null)
    {
        string fileName = Path.GetFileName(filePath);
        if (Path.IsPathFullyQualified(filePath) && Path.GetExtension(fileName).ToLowerInvariant() is not (".flet" or ".fletx" or ".pad"))
        {
            try
            {
                if (ProjectAt(Path.GetDirectoryName(filePath)!, ancestors: true) is { } project &&
                    ProjectEntry(project, filePath) is { } entry)
                    return new ResolvedLanguage(entry, entry, "workbench", new Dictionary<string, string>(), []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // A missing or unreadable project must not take down editor requests.
            }
        }
        List<(LanguageManifest Entry, int Specificity)> matches = Entries
            .Where(entry => entry.Project is null)
            .Select(entry => (entry, Specificity(entry, fileName)))
            .Where(match => match.Item2 >= 0)
            .ToList();

        // A file a shipped language recognises stays that language's: a package's own language cannot take it with a
        // longer pattern (*a.flet beats .flet). Its variants of a shipped language still apply.
        if (matches.Any(match => RootOf(match.Entry).Source == LanguageSource.Builtin))
            matches.RemoveAll(match => RootOf(match.Entry).Source != LanguageSource.Builtin);

        LanguageManifest? primary = matches
            .Where(match => match.Entry.HasOwnEditorIdentity)
            .OrderByDescending(match => match.Specificity)
            .Select(match => match.Entry)
            .FirstOrDefault();

        if (primary is null && clientLanguageId is not null && _byId.TryGetValue(clientLanguageId, out LanguageManifest? named) && named.Project is null)
            primary = named;

        // A variant that only adds options, matched with no language of its own: its base names the file.
        if (primary is null && matches.Count > 0)
        {
            LanguageManifest first = matches.OrderByDescending(match => match.Specificity).First().Entry;
            primary = Chain(first).FirstOrDefault(entry => entry.HasOwnEditorIdentity) ?? RootOf(first);
        }

        if (primary is null)
            return null;

        IReadOnlyList<LanguageManifest> chain = Chain(primary);
        LanguageManifest root = chain[^1];
        string analyzer = chain.Select(entry => entry.Analyzer).FirstOrDefault(id => id is not null) ?? "none";

        // Options: the root's chain from the root down to the primary, then every other matching variant of the same
        // root, least specific first.
        Dictionary<string, string> options = new(StringComparer.Ordinal);
        List<string> variants = [];
        foreach (LanguageManifest entry in chain.Reverse())
        {
            foreach ((string key, string value) in entry.Options)
                options[key] = value;
            if (entry.Kind == "variant")
                variants.Add(entry.Id);
        }

        foreach ((LanguageManifest entry, _) in matches.OrderBy(match => match.Specificity))
        {
            if (variants.Contains(entry.Id) || entry.Kind != "variant" || entry.HasOwnEditorIdentity)
                continue;
            if (!ReferenceEquals(RootOf(entry), root))
                continue;
            foreach (LanguageManifest link in Chain(entry).Reverse())
            {
                if (link.Kind == "variant" && !variants.Contains(link.Id))
                {
                    foreach ((string key, string value) in link.Options)
                        options[key] = value;
                    variants.Add(link.Id);
                }
            }
        }

        return new ResolvedLanguage(primary, root, analyzer, options, variants);
    }

    /// <summary>Every entry whose files the server claims: an analyzer other than none.</summary>
    public IEnumerable<LanguageManifest> Served =>
        Entries.Where(entry => Chain(entry).Select(link => link.Analyzer).FirstOrDefault(id => id is not null) is { } id &&
                               id != "none");

    /// <summary>The glob patterns of the documents this server claims (LSP document filters).</summary>
    public IReadOnlyList<string> DocumentPatterns() =>
        Served
            .SelectMany(entry => entry.Extensions.Select(extension => "**/*" + extension)
                .Concat(entry.Filenames.Select(filename => "**/" + filename))
                .Concat(entry.Patterns.Select(pattern => "**/" + pattern)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// The semantic token legend: the server's own types in their fixed order, then every type a registered language
    /// declares (appending keeps every earlier index stable).
    /// </summary>
    public IReadOnlyList<string> TokenLegend(IReadOnlyList<string> serverTypes)
    {
        List<string> legend = [.. serverTypes];
        foreach (LanguageTokenType type in Entries.SelectMany(entry => entry.TokenTypes))
        {
            if (!legend.Contains(type.Id))
                legend.Add(type.Id);
        }
        return legend;
    }

    /// <summary>The standard type an editor that does not know <paramref name="tokenType"/> should colour it as.</summary>
    public string? SuperTypeOf(string tokenType) =>
        Entries.SelectMany(entry => entry.TokenTypes).FirstOrDefault(type => type.Id == tokenType)?.SuperType;
}
