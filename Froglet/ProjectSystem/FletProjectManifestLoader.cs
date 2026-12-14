using System.Text;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.ProjectSystem;

internal static class FletProjectManifestLoader
{
    /// <summary>
    /// <c>forbid net, process</c>: capabilities, host modules or packages nobody in the project may use. The block
    /// grammar knows it (a statement of names), the line format reads it as a line; both go to
    /// <see cref="FletProjectForbidsReader"/> (FLET1526). No host may claim the word: a forbid is always enforced.
    /// </summary>
    public const string ForbidKeyword = "forbid";

    public static FletProjectManifestResult Discover(
        string sourceFilePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers = null)
    {
        string fullSourcePath = Path.GetFullPath(sourceFilePath);
        string? directoryPath = Path.GetDirectoryName(fullSourcePath);
        while (directoryPath is not null)
        {
            if (FletProjectManifest.FindIn(directoryPath) is { } manifestPath)
                return Read(manifestPath, providers);

            DirectoryInfo? parent = Directory.GetParent(directoryPath);
            directoryPath = parent?.FullName;
        }

        return new FletProjectManifestResult(null, Array.Empty<Diagnostic>());
    }

    public static FletProjectManifestResult Parse(
        string text,
        string filePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers = null) =>
        Parse(text, filePath, providers, tolerateUnknownDirectives: false);

    /// <summary>
    /// Parses the manifest of an installed dependency: lines a host directive provider would have
    /// claimed in the package's own project are skipped instead of reported, since the consuming
    /// host need not know them.
    /// </summary>
    public static FletProjectManifestResult ParseDependencyManifest(string text, string filePath) =>
        Parse(text, filePath, providers: null, tolerateUnknownDirectives: true);

    private static FletProjectManifestResult Parse(
        string text,
        string filePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers,
        bool tolerateUnknownDirectives)
    {
        SourceText source = SourceText.From(text, filePath);
        ManifestState state = new(source, IndexProviders(providers), tolerateUnknownDirectives);
        // A manifest of blanks and comments only (a new project.pad) says nothing: it is an empty block, not the line
        // format with its end-of-support warning, and its '//' comments are not unknown directives.
        bool empty = FletManifestSyntax.IsEmpty(text);
        FletManifestFormat format = empty || FletManifestSyntax.IsBlock(text) ? FletManifestFormat.Block : FletManifestFormat.Lines;
        if (format == FletManifestFormat.Lines)
        {
            ReadLines(state, text);
        }
        else if (!empty)
        {
            FletManifestDocument? document = FletManifestSyntax.Parse(source, state.Diagnostics);
            if (document is not null)
            {
                foreach (FletManifestEntry entry in FletManifestLowering.Lower(document, state.Diagnostics))
                    ApplyEntry(state, entry);
            }
        }

        state.Package.Finish(source, state.Diagnostics);
        FletProjectPlatforms platformSettings = state.Platforms.Finish(state.Diagnostics).WithTargets(state.Targets);
        Dictionary<string, object?> directives = RunDirectiveProviders(
            source,
            state.ProvidersByKeyword,
            state.Claimed,
            state.Diagnostics);

        state.Package.FinishCommands(source, state.Diagnostics);
        FletPackageMetadata packageMetadata = state.Package.Build();
        IReadOnlyList<string> apiModules = FinishApiModules(state, packageMetadata.Name);
        // A pack that brings nothing yet loads: frog new makes one and frog add fills it. Publishing refuses it
        // (FrogPublishRules.Validate), so no registry ever holds an empty pack.
        FletProjectForbidsReader.CheckContradictions(state.Forbids, packageMetadata, state.Includes, source, state.Diagnostics,
            platformSettings.Capabilities);
        if (state.Diagnostics.Count > 0)
            return new FletProjectManifestResult(null, [.. state.Diagnostics, .. state.Warnings], format);

        FletProjectManifest manifest = new(
            filePath,
            state.Includes,
            state.Features,
            state.Startup,
            state.PackageReferences,
            state.Edition ?? FletEdition.Gradual,
            directives,
            packageMetadata,
            state.Blackbox,
            platformSettings)
        {
            Format = format,
            Allocator = state.Allocator ?? FletNativeAllocator.Auto,
            Hybrid = state.Hybrid ?? FletNativeHybrid.Off,
            ParallelEnabled = state.ParallelEnabled ?? true,
            Forbids = state.Forbids.Count == 0 ? FletProjectForbids.None : new FletProjectForbids(state.Forbids),
            Targets = state.Targets ?? (IReadOnlyList<string>)["vm"],
            Interop = state.Interop ?? (IReadOnlyList<string>)[],
            SourcesFolder = state.Folders.GetValueOrDefault("sources"),
            SiteFolder = state.Folders.GetValueOrDefault("site"),
            PublicFolder = state.Folders.GetValueOrDefault("public"),
            ApiModules = apiModules,
            Modularity = state.Modularity,
            Syntax = state.Syntax.Count == 0 ? FletSyntaxSettings.None : new FletSyntaxSettings(state.Syntax, source)
        };
        return new FletProjectManifestResult(
            manifest,
            state.Warnings.Count == 0 ? Array.Empty<Diagnostic>() : state.Warnings.ToArray(),
            format);
    }

    /// <summary>Reads the line format (FROGLET_SPEC.md §15.1), one directive per line.</summary>
    private static void ReadLines(ManifestState state, string text)
    {
        // A byte order mark is not part of the first word (a file read from disk has it removed; a buffer may not).
        int lineStart = text.StartsWith('﻿') ? 1 : 0;
        while (lineStart <= text.Length)
        {
            int lineEnd = text.IndexOfAny(['\r', '\n'], lineStart);
            if (lineEnd < 0)
                lineEnd = text.Length;

            ParseLine(state, lineStart, lineEnd);
            if (lineEnd == text.Length)
                break;

            lineStart = lineEnd + 1;
            if (text[lineEnd] == '\r' && lineStart < text.Length && text[lineStart] == '\n')
                lineStart++;
        }
    }

    /// <summary>What one parse collects, whatever the manifest's format.</summary>
    private sealed class ManifestState(
        SourceText source,
        Dictionary<string, IFletManifestDirectiveProvider> providersByKeyword,
        bool tolerateUnknownDirectives)
    {
        public SourceText Source { get; } = source;
        public Dictionary<string, IFletManifestDirectiveProvider> ProvidersByKeyword { get; } = providersByKeyword;
        public bool TolerateUnknownDirectives { get; } = tolerateUnknownDirectives;
        public Dictionary<string, List<FletManifestDirective>> Claimed { get; } = new(StringComparer.Ordinal);
        public DiagnosticBag Diagnostics { get; } = new();
        public List<Diagnostic> Warnings { get; } = [];
        public List<FletAutoInclude> Includes { get; } = [];
        public HashSet<string> IncludedModules { get; } = new(StringComparer.Ordinal);
        public List<FletProjectFeatureAuthorization> Features { get; } = [];
        public HashSet<string> AuthorizedFeatures { get; } = new(StringComparer.Ordinal);
        public List<string> PackageReferences { get; } = [];
        public FletPackageMetadataBuilder Package { get; } = new();
        public FletProjectPlatformsReader Platforms { get; } = new(source);
        public List<FletForbid> Forbids { get; } = [];
        public List<string>? Targets;
        public List<string>? Interop;
        public bool IsPack;
        public int PackMembers;
        public FletEdition? Edition;
        public FletNativeAllocator? Allocator;
        public FletNativeHybrid? Hybrid;
        public bool? ParallelEnabled;
        public FletBlackboxSetting? Blackbox;
        public FletProjectStartup? Startup;
        public Dictionary<string, string> Folders { get; } = new(StringComparer.Ordinal);
        public List<FletManifestWord>? ApiModules;
        public FletModularity Modularity { get; } = new();
        public List<FletSyntaxSetting> Syntax { get; } = [];
    }

    private static Dictionary<string, IFletManifestDirectiveProvider> IndexProviders(
        IReadOnlyList<IFletManifestDirectiveProvider>? providers)
    {
        Dictionary<string, IFletManifestDirectiveProvider> byKeyword = new(StringComparer.Ordinal);
        if (providers is null)
            return byKeyword;

        foreach (IFletManifestDirectiveProvider provider in providers)
        {
            if (!byKeyword.TryAdd(provider.Keyword, provider))
            {
                throw new InvalidOperationException(
                    $"Manifest directive '{provider.Keyword}' is claimed by more than one provider.");
            }
        }
        return byKeyword;
    }

    /// <summary>Whether a host may claim a manifest first word.</summary>
    internal static bool IsClaimableKeyword(string keyword) =>
        IsIdentifier(keyword) && !BuiltInKeywords.Contains(keyword);

    /// <summary>Whether <paramref name="keyword"/> is one of the manifest's own words.</summary>
    internal static bool IsBuiltInKeyword(string keyword) => BuiltInKeywords.Contains(keyword) || IsExtensionSettingsKeyword(keyword);

    /// <summary>The prefix of an extension's settings block: <c>ext.&lt;id&gt;</c>.</summary>
    public const string ExtensionSettingsPrefix = "ext.";

    /// <summary>
    /// Whether <paramref name="keyword"/> opens an extension's settings: <c>ext.</c> then its id, lowercase letters,
    /// digits and <c>-</c>, starting with a letter, at most 64 characters.
    /// </summary>
    public static bool IsExtensionSettingsKeyword(string keyword)
    {
        if (!keyword.StartsWith(ExtensionSettingsPrefix, StringComparison.Ordinal))
            return false;
        string id = keyword[ExtensionSettingsPrefix.Length..];
        return id.Length is > 0 and <= 64 && char.IsAsciiLetterLower(id[0]) &&
               id.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');
    }

    private static readonly HashSet<string> BuiltInKeywords = new(StringComparer.Ordinal)
    {
        // "project" opens the project block (Docs/MANIFEST.md); the rest are the line format's words.
        "project", "dependencies", "registries", "features", "extensions", "authors",
        // A pack's block (Docs/DESIGN-PACKS.md): its header and the list of what it brings.
        FletManifestSyntax.PackHeader, FletPackManifest.PackagesKey,
        "include", "feature", "package", "startup", "edition", "allocator", "hybrid", ParallelKeyword, "blackbox",
        "name", "version", "froglet", "description", "license", "author", "repository", "homepage", "keywords",
        "dependency", "native", "registry", "capabilities", "upstream", ForbidKeyword, "targets",
        // Docs/froglet/interop.md: the languages whose runtime the program embeds.
        InteropKeyword,
        // Docs/PACKAGES.md, "Command-line tools": the block's words and the lines they lower to.
        "commands", "sandbox", "tools", "command", "tool", "json-errors",
        // FROGLET_SPEC.md §15.4: the platforms, the application's capabilities and its settings.
        "platforms", "capability", "app", "windows", "macos", "linux", "android", "ios",
        // FROGLET_SPEC.md §15.1.3: the project's folders.
        "sources", "site", "public",
        // FROGLET_SPEC.md §15.1.2: the modules a package's dependents may import.
        ApiKeyword,
        // FROGLET_SPEC.md §15.1, "Library syntax": the syntaxes the project turns on, and those it refuses.
        "languages", "datasets", "rename", "replace", "profile",
        FletSyntaxSettings.EnableKey, FletSyntaxSettings.DenyKey
    };

    private static Dictionary<string, object?> RunDirectiveProviders(
        SourceText source,
        Dictionary<string, IFletManifestDirectiveProvider> providersByKeyword,
        Dictionary<string, List<FletManifestDirective>> claimed,
        DiagnosticBag diagnostics)
    {
        Dictionary<string, object?> values = new(StringComparer.Ordinal);
        string? projectDirectory = IsMemoryPath(source.FilePath)
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(source.FilePath));
        FletManifestDirectiveContext context = new(source.FilePath, projectDirectory);
        foreach ((string keyword, IFletManifestDirectiveProvider provider) in providersByKeyword
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            IReadOnlyList<FletManifestDirective> lines = claimed.TryGetValue(keyword, out List<FletManifestDirective>? found)
                ? found
                : Array.Empty<FletManifestDirective>();
            TextSpan anchor = lines.Count > 0 ? lines[0].Span : new TextSpan(0, 0);
            FletManifestDirectiveResult result;
            try
            {
                result = provider.Parse(context, lines);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Report(
                    "FLET1511",
                    $"Manifest directive provider '{keyword}' failed: {exception.Message}",
                    source,
                    anchor);
                continue;
            }

            foreach (FletProviderDiagnostic diagnostic in result.Diagnostics)
                ReportProviderDiagnostic(diagnostic, source, diagnostics);
            values[keyword] = result.Value;
        }
        return values;
    }

    private static void ReportProviderDiagnostic(
        FletProviderDiagnostic diagnostic,
        SourceText source,
        DiagnosticBag diagnostics)
    {
        TextSpan span = ClampSpan(diagnostic.Span, source.Length);
        if (diagnostic.FilePath is null ||
            string.Equals(diagnostic.FilePath, source.FilePath, StringComparison.Ordinal))
        {
            diagnostics.Report(diagnostic.Code, diagnostic.Message, source, span);
            return;
        }

        diagnostics.AddRange([new Diagnostic(
            diagnostic.Code,
            diagnostic.Message,
            diagnostic.FilePath,
            diagnostic.Span,
            new TextPosition(1, 1))]);
    }

    private static TextSpan ClampSpan(TextSpan span, int length)
    {
        int start = Math.Clamp(span.Start, 0, length);
        int end = Math.Clamp(span.End, start, length);
        return TextSpan.FromBounds(start, end);
    }

    private static bool IsMemoryPath(string path) =>
        path.Length >= 2 && path[0] == '<' && path[^1] == '>';

    private static FletProjectManifestResult Read(
        string manifestPath,
        IReadOnlyList<IFletManifestDirectiveProvider>? providers)
    {
        try
        {
            string text = File.ReadAllText(manifestPath, Encoding.UTF8);
            return Parse(text, manifestPath, providers);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SourceText source = SourceText.From(string.Empty, manifestPath);
            DiagnosticBag diagnostics = new();
            diagnostics.Report(
                "FLET1503",
                $"Unable to read Froglet project manifest: {exception.Message}",
                source,
                new TextSpan(0, 0));
            return new FletProjectManifestResult(null, diagnostics.ToArray());
        }
    }

    /// <summary>One line of the line format, turned into an entry.</summary>
    private static void ParseLine(ManifestState state, int lineStart, int lineEnd)
    {
        SourceText source = state.Source;
        string line = source.GetText(TextSpan.FromBounds(lineStart, lineEnd));
        // The platform lines carry quoted words, which may hold '#': their own reader splits them (§15.4).
        string firstWord = FirstWord(line);
        if (FletProjectPlatformsReader.Keywords.Contains(firstWord))
        {
            state.Platforms.AddLine(lineStart, lineEnd, state.Diagnostics);
            return;
        }

        int commentIndex = line.IndexOf('#');
        if (commentIndex >= 0)
            line = line[..commentIndex];

        string declaration = line.Trim();
        if (declaration.EndsWith(';'))
            declaration = declaration[..^1].TrimEnd();
        if (declaration.Length == 0)
            return;

        IReadOnlyList<FletManifestWord> words = Tokenize(line, lineStart);
        if (words.Count == 0)
            return;
        string rest = declaration[words[0].Text.Length..].Trim();
        TextSpan span = new(lineStart, Math.Max(1, lineEnd - lineStart));
        ApplyEntry(state, new FletManifestEntry(words, rest, span, source.GetPosition(lineStart).Line, FromBlock: false));
    }

    /// <summary>Checks one setting and records it, whatever the format it was written in.</summary>
    private static void ApplyEntry(ManifestState state, FletManifestEntry entry)
    {
        SourceText source = state.Source;
        DiagnosticBag diagnostics = state.Diagnostics;
        string[] parts = entry.Parts;
        TextSpan span = entry.Span;
        string keyword = parts[0];

        if (keyword == FletManifestSyntax.PackHeader && parts.Length == 1)
        {
            // Only the block's header gives this entry; a line-format file never declares a pack.
            if (!entry.FromBlock)
            {
                diagnostics.Report(FletPackManifest.Code,
                    "A pack is written in the project block: pack owner.name { packages { … } }.", source, span);
                return;
            }
            state.IsPack = true;
            state.Package.MarkPack();
            return;
        }
        if (state.IsPack && !CheckPackEntry(state, entry))
            return;

        if (entry.FromBlock && FletProjectPlatformsReader.Keywords.Contains(keyword))
        {
            state.Platforms.AddWords(entry.Words);
            return;
        }

        if (string.Equals(keyword, "startup", StringComparison.Ordinal))
        {
            ParseStartup(parts, source, span, ref state.Startup, diagnostics);
            return;
        }

        if (string.Equals(keyword, "feature", StringComparison.Ordinal))
        {
            ParseFeature(parts, entry.Words.Count > 1 ? entry.Words[1].Span : span, source, span, state.Features,
                state.AuthorizedFeatures, diagnostics);
            return;
        }

        if (string.Equals(keyword, "edition", StringComparison.Ordinal))
        {
            ParseEdition(parts, source, span, ref state.Edition, diagnostics);
            return;
        }

        if (string.Equals(keyword, AllocatorKeyword, StringComparison.Ordinal))
        {
            ParseAllocator(parts, source, span, ref state.Allocator, diagnostics);
            return;
        }

        if (string.Equals(keyword, ParallelKeyword, StringComparison.Ordinal))
        {
            if (state.ParallelEnabled is not null)
                diagnostics.Report("FLET1533", "The project already declares its parallel setting.", source, span);
            else if (parts.Length != 2 || parts[1] is not ("on" or "off"))
                diagnostics.Report("FLET1533", "Use parallel = on or parallel = off for the project.", source, span);
            else
                state.ParallelEnabled = parts[1] == "on";
            return;
        }

        if (string.Equals(keyword, HybridKeyword, StringComparison.Ordinal))
        {
            ParseHybrid(parts, source, span, ref state.Hybrid, diagnostics);
            return;
        }

        if (string.Equals(keyword, "blackbox", StringComparison.Ordinal))
        {
            if (TryParseBlackbox(parts) is { } setting)
            {
                state.Blackbox = setting;
                return;
            }
            TextPosition position = source.GetPosition(span.Start);
            state.Warnings.Add(new Diagnostic(
                "FLET1521",
                entry.FromBlock
                    ? $"The blackbox block of line {entry.Line} is ignored: expected 'enabled = true' or 'enabled = false', " +
                      "and optionally 'hitch = <ms>' with a number of milliseconds from 1 to 600000."
                    : $"Line {position.Line} is ignored: expected 'blackbox on' or 'blackbox off', optionally followed by " +
                      "'hitch <ms>' with a number of milliseconds from 1 to 600000.",
                source.FilePath,
                span,
                position)
            {
                Severity = FletDiagnosticSeverity.Warning
            });
            return;
        }

        if (string.Equals(keyword, "targets", StringComparison.Ordinal))
        {
            ParseTargets(state, entry);
            return;
        }

        if (string.Equals(keyword, InteropKeyword, StringComparison.Ordinal))
        {
            ParseInterop(state, entry);
            return;
        }

        if (string.Equals(keyword, ForbidKeyword, StringComparison.Ordinal))
        {
            // Read, never skipped, not even by a tolerant reader, and never a host's: a forbid that is not enforced
            // would let in what the project means to keep out.
            FletProjectForbidsReader.ParseEntry(entry, source, state.Forbids, diagnostics);
            return;
        }

        if (FolderKeywords.Contains(keyword))
        {
            ParseFolder(state, entry);
            return;
        }

        if (string.Equals(keyword, ApiKeyword, StringComparison.Ordinal))
        {
            ParseApi(state, entry);
            return;
        }

        if (keyword is "languages" or "datasets" or "rename" or "replace" or "profile")
        {
            state.Modularity.Read(parts, source, span, diagnostics);
            return;
        }

        if (keyword is FletSyntaxSettings.EnableKey or FletSyntaxSettings.DenyKey)
        {
            FletSyntaxSettings.Read(entry.Words, entry.Line, source, state.Syntax, diagnostics);
            return;
        }

        if (FletPackageMetadataBuilder.Keywords.Contains(keyword))
        {
            state.Package.ParseLine(parts, entry.Rest, entry.Line, source, span, diagnostics,
                entry.Words.Count > 1 ? entry.Words[1].Span : null, entry.Words);
            return;
        }

        if (state.ProvidersByKeyword.ContainsKey(keyword))
        {
            if (!state.Claimed.TryGetValue(keyword, out List<FletManifestDirective>? lines))
            {
                lines = [];
                state.Claimed.Add(keyword, lines);
            }
            lines.Add(new FletManifestDirective(
                keyword,
                entry.Line,
                entry.Words.Select(word => new FletManifestToken(word.Text, word.Span)).ToArray(),
                span));
            return;
        }

        if (IsExtensionSettingsKeyword(keyword))
        {
            // `ext.<id> { key = value }`: the settings of a frog extension (Docs/FROG-EXTENSIONS.md), kept for frog new
            // and frog config, which read them through the extension's manifest; the compiler gives them no meaning,
            // and they stay when the extension is removed.
            return;
        }

        if (string.Equals(keyword, "package", StringComparison.Ordinal))
        {
            if (parts.Length != 2)
            {
                diagnostics.Report(
                    "FLET1706",
                    "Expected 'package <relative-path>' in the Froglet project manifest.",
                    source,
                    span);
                return;
            }
            if (state.PackageReferences.Contains(parts[1], StringComparer.Ordinal))
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package '{parts[1]}' is already installed by this project.",
                    source,
                    span);
                return;
            }
            state.PackageReferences.Add(parts[1]);
            return;
        }

        if (parts.Length != 2 || !string.Equals(keyword, "include", StringComparison.Ordinal))
        {
            if (state.TolerateUnknownDirectives && !string.Equals(keyword, "include", StringComparison.Ordinal))
                return;
            diagnostics.Report(
                "FLET1501",
                entry.FromBlock
                    ? $"Unknown setting '{keyword}' in the project block (Docs/MANIFEST.md lists every setting)."
                    : "Expected an 'include', 'feature', 'package', 'startup', 'edition', 'name', 'version', " +
                      "'froglet', 'dependency' or 'native' declaration in the Froglet project manifest.",
                source,
                entry.FromBlock ? entry.Words[0].Span : span);
            return;
        }

        string moduleName = parts[1];
        if (!IsQualifiedName(moduleName))
        {
            diagnostics.Report("FLET1501", $"Invalid module name '{moduleName}'.", source, entry.Words[1].Span);
            return;
        }

        if (!state.IncludedModules.Add(moduleName))
        {
            diagnostics.Report(
                "FLET1502",
                $"Module '{moduleName}' is already auto-included.",
                source,
                entry.FromBlock ? entry.Words[1].Span : span);
            return;
        }

        state.Includes.Add(new FletAutoInclude(moduleName, source, entry.Words[1].Span));
    }

    /// <summary>
    /// Whether a pack may hold <paramref name="entry"/> (Docs/DESIGN-PACKS.md §1): no code, no native library, members
    /// named in full and published, 64 at most. Reports FLET1749 (FLET1525 past the limit) and returns false otherwise.
    /// Read the same way when the pack is a dependency: a pack that carries more than a pack may is refused, never
    /// skipped.
    /// </summary>
    private static bool CheckPackEntry(ManifestState state, FletManifestEntry entry)
    {
        string keyword = entry.Keyword;
        if (FletPackManifest.Refusal(keyword) is { } refusal)
        {
            state.Diagnostics.Report(FletPackManifest.Code, refusal, state.Source, entry.Words[0].Span);
            return false;
        }
        if (keyword != "dependency" || entry.Words.Count < 3)
            return true;
        if (FletPackManifest.MemberRefusal(entry.Words[1].Text, entry.Words[2].Text) is { } memberRefusal)
        {
            state.Diagnostics.Report(FletPackManifest.Code, memberRefusal, state.Source, entry.Words[1].Span);
            return false;
        }
        if (++state.PackMembers > FletPackManifest.MaxMembers)
        {
            state.Diagnostics.Report(FletManifestSyntax.LimitCode,
                $"A pack brings at most {FletPackManifest.MaxMembers} packages; split it into packs that bring packs.",
                state.Source, entry.Words[1].Span);
            return false;
        }
        return true;
    }

    private static string FirstWord(string line)
    {
        int start = 0;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
            start++;
        int end = start;
        while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not '#' and not ';')
            end++;
        return line[start..end];
    }

    private static List<FletManifestWord> Tokenize(string line, int lineStart)
    {
        string content = line.TrimEnd();
        if (content.EndsWith(';'))
            content = content[..^1];

        List<FletManifestWord> tokens = [];
        int index = 0;
        while (index < content.Length)
        {
            while (index < content.Length && char.IsWhiteSpace(content[index]))
                index++;
            int start = index;
            while (index < content.Length && !char.IsWhiteSpace(content[index]))
                index++;
            if (index > start)
                tokens.Add(new FletManifestWord(content[start..index], new TextSpan(lineStart + start, index - start), false));
        }
        return tokens;
    }

    /// <summary>
    /// <c>blackbox on|off [hitch &lt;ms&gt;]</c>, word for word as LilyFrame's host reads it
    /// (native/lilyframe-host/src/project.rs, blackbox()): the number is a decimal, optionally followed by
    /// <c>ms</c>, finite and from 1 to 600000. Null when the line is not that.
    /// </summary>
    internal static FletBlackboxSetting? TryParseBlackbox(IReadOnlyList<string> parts)
    {
        if (parts.Count is not (2 or 4))
            return null;
        bool? enabled = parts[1] switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        if (enabled is null)
            return null;
        if (parts.Count == 2)
            return new FletBlackboxSetting(enabled.Value, null);
        if (!string.Equals(parts[2], "hitch", StringComparison.Ordinal))
            return null;
        string number = parts[3].EndsWith("ms", StringComparison.Ordinal) ? parts[3][..^2] : parts[3];
        if (!IsDecimal(number) ||
            !double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out double hitch) ||
            !double.IsFinite(hitch) ||
            hitch < FletBlackboxSetting.MinimumHitchMs ||
            hitch > FletBlackboxSetting.MaximumHitchMs)
        {
            return null;
        }
        return new FletBlackboxSetting(enabled.Value, hitch);
    }

    /// <summary>
    /// <c>[+-]? (digits [. digits?] | . digits) ([eE] [+-]? digits)?</c>: the finite part of what Rust's
    /// <c>f64::from_str</c> takes, so that a line the C# side reads is one the Rust host reads too.
    /// </summary>
    private static bool IsDecimal(string text)
    {
        int index = 0;
        if (index < text.Length && text[index] is '+' or '-')
            index++;
        int integerDigits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
            integerDigits++;
        }
        int fractionDigits = 0;
        if (index < text.Length && text[index] == '.')
        {
            index++;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
                fractionDigits++;
            }
        }
        if (integerDigits + fractionDigits == 0)
            return false;
        if (index < text.Length && text[index] is 'e' or 'E')
        {
            index++;
            if (index < text.Length && text[index] is '+' or '-')
                index++;
            int exponentDigits = 0;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
                exponentDigits++;
            }
            if (exponentDigits == 0)
                return false;
        }
        return index == text.Length;
    }

    /// <summary><c>targets vm, native</c> (or the line <c>targets vm native</c>): one line, known targets, each once.</summary>
    private const string InteropKeyword = "interop";

    /// <summary><c>interop python</c>: the languages whose runtime the program embeds, each once.</summary>
    private static void ParseInterop(ManifestState state, FletManifestEntry entry)
    {
        TextSpan where = entry.FromBlock ? entry.Words[0].Span : entry.Span;
        string known = string.Join(", ", FletProjectManifest.InteropLanguages);
        if (entry.Words.Count < 2)
        {
            state.Diagnostics.Report("FLET1501", $"'interop' needs a language: {known}.", state.Source, where);
            return;
        }
        state.Interop ??= [];
        foreach (FletManifestWord word in entry.Words.Skip(1))
        {
            if (!FletProjectManifest.InteropLanguages.Contains(word.Text, StringComparer.Ordinal))
            {
                state.Diagnostics.Report("FLET1501", $"Unknown interop language '{word.Text}': {known}.", state.Source, word.Span);
                return;
            }
            if (state.Interop.Contains(word.Text, StringComparer.Ordinal))
            {
                state.Diagnostics.Report("FLET1501", $"Interop language '{word.Text}' is given twice.", state.Source, word.Span);
                return;
            }
            state.Interop.Add(word.Text);
        }
    }

    private static void ParseTargets(ManifestState state, FletManifestEntry entry)
    {
        TextSpan where = entry.FromBlock ? entry.Words[0].Span : entry.Span;
        if (state.Targets is not null)
        {
            state.Diagnostics.Report("FLET1501", "The project's targets are already given: one 'targets' setting.",
                state.Source, where);
            return;
        }
        if (entry.Words.Count < 2)
        {
            state.Diagnostics.Report("FLET1501",
                $"'targets' needs at least one target: {string.Join(", ", FletProjectManifest.AllTargets)}.", state.Source, where);
            return;
        }
        List<string> targets = [];
        foreach (FletManifestWord word in entry.Words.Skip(1))
        {
            if (!FletProjectManifest.AllTargets.Contains(word.Text, StringComparer.Ordinal))
            {
                state.Diagnostics.Report("FLET1501",
                    $"Unknown target '{word.Text}': {string.Join(", ", FletProjectManifest.AllTargets)}.", state.Source, word.Span);
                return;
            }
            if (targets.Contains(word.Text, StringComparer.Ordinal))
            {
                state.Diagnostics.Report("FLET1501", $"Target '{word.Text}' is given twice.", state.Source, word.Span);
                return;
            }
            targets.Add(word.Text);
        }
        state.Targets = targets;
    }

    private static void ParseEdition(
        string[] parts,
        SourceText source,
        TextSpan span,
        ref FletEdition? edition,
        DiagnosticBag diagnostics)
    {
        if (edition is not null)
        {
            diagnostics.Report("FLET1510", "The project already declares an edition.", source, span);
            return;
        }

        FletEdition? parsed = parts.Length == 2
            ? parts[1] switch
            {
                "gradual" => FletEdition.Gradual,
                "strict" => FletEdition.Strict,
                _ => null
            }
            : null;
        if (parsed is null)
        {
            diagnostics.Report("FLET1509", "Expected 'edition gradual' or 'edition strict'.", source, span);
            return;
        }
        edition = parsed;
    }

    /// <summary>The keyword of the native allocator line, <c>allocator auto|malloc|mimalloc</c>.</summary>
    internal const string AllocatorKeyword = "allocator";

    internal const string ParallelKeyword = "parallel";

    /// <summary>The keyword of the hybrid mode line, <c>hybrid off|on|llvm</c>.</summary>
    internal const string HybridKeyword = "hybrid";

    /// <summary>
    /// Reads <c>hybrid off|on|llvm</c> (block: <c>hybrid = llvm</c>), the hybrid mode of the project's native programs.
    /// Any other value, a missing or extra word, or a second line reports FLET1532.
    /// </summary>
    private static void ParseHybrid(
        IReadOnlyList<string> parts,
        SourceText source,
        TextSpan span,
        ref FletNativeHybrid? hybrid,
        DiagnosticBag diagnostics)
    {
        if (hybrid is not null)
        {
            diagnostics.Report("FLET1532", "The project already declares its hybrid mode.", source, span);
            return;
        }

        FletNativeHybrid? parsed = parts.Count == 2
            ? parts[1] switch
            {
                "off" => FletNativeHybrid.Off,
                "on" => FletNativeHybrid.On,
                "llvm" => FletNativeHybrid.Llvm,
                _ => null
            }
            : null;
        if (parsed is null)
        {
            string written = parts.Count > 1 ? $"'{string.Join(' ', parts.Skip(1))}' is not a hybrid mode" : "No hybrid mode is named";
            diagnostics.Report("FLET1532",
                $"{written}: the hybrid mode of native programs is off, on or llvm (hybrid = llvm).", source, span);
            return;
        }
        hybrid = parsed;
    }

    /// <summary>
    /// Reads <c>allocator auto|malloc|mimalloc</c> (block: <c>allocator = mimalloc</c>), the allocator of the project's
    /// native builds. Any other value, a missing or extra word, or a second line reports FLET1530.
    /// </summary>
    private static void ParseAllocator(
        IReadOnlyList<string> parts,
        SourceText source,
        TextSpan span,
        ref FletNativeAllocator? allocator,
        DiagnosticBag diagnostics)
    {
        if (allocator is not null)
        {
            diagnostics.Report("FLET1530", "The project already declares an allocator.", source, span);
            return;
        }

        FletNativeAllocator? parsed = parts.Count == 2 ? FletCMimalloc.ParseManifestValue(parts[1]) : null;
        if (parsed is null)
        {
            string written = parts.Count > 1 ? $"'{string.Join(' ', parts.Skip(1))}' is not an allocator" : "No allocator is named";
            diagnostics.Report("FLET1530",
                $"{written}: the allocator of native builds is {FletCMimalloc.ManifestValues} (allocator = mimalloc).",
                source, span);
            return;
        }
        allocator = parsed;
    }

    private static void ParseFeature(
        string[] parts,
        TextSpan nameSpan,
        SourceText source,
        TextSpan span,
        List<FletProjectFeatureAuthorization> features,
        HashSet<string> authorizedFeatures,
        DiagnosticBag diagnostics)
    {
        if (parts.Length < 2 || !IsQualifiedName(parts[1]))
        {
            ReportInvalidFeature(source, span, diagnostics);
            return;
        }

        string featureName = parts[1];
        if (!authorizedFeatures.Add(featureName))
        {
            diagnostics.Report(
                "FLET1508",
                $"Feature '{featureName}' is already authorized by this project.",
                source,
                span);
            return;
        }

        FletFeaturePermission permissions = FletFeaturePermission.Declarative;
        for (int index = 2; index < parts.Length; index++)
        {
            if (!FletFeaturePermissionFacts.TryParse(parts[index], out FletFeaturePermission permission))
            {
                ReportInvalidFeature(source, span, diagnostics);
                return;
            }
            permissions |= permission;
        }


        features.Add(new FletProjectFeatureAuthorization(
            featureName,
            permissions,
            source,
            nameSpan));
    }

    private static void ReportInvalidFeature(SourceText source, TextSpan span, DiagnosticBag diagnostics) =>
        diagnostics.Report(
            "FLET1507",
            "Expected 'feature <qualified-name> [declarative] [runtime] [compiler] [native] [lowering-code]'.",
            source,
            span);

    private static void ParseStartup(
        string[] parts,
        SourceText source,
        TextSpan span,
        ref FletProjectStartup? startup,
        DiagnosticBag diagnostics)
    {
        if (startup is not null)
        {
            diagnostics.Report("FLET1506", "The project already declares a startup entry.", source, span);
            return;
        }

        if (parts.Length < 3 || parts.Length > 4)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }

        FletProjectStartupKind? parsedKind = parts[2] switch
        {
            "root" => FletProjectStartupKind.Root,
            "function" => FletProjectStartupKind.Function,
            "event" => FletProjectStartupKind.Event,
            _ => null
        };
        if (parsedKind is null)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }
        FletProjectStartupKind kind = parsedKind.Value;

        string filePath = parts[1];
        if (!IsSafeRelativeFletPath(filePath))
        {
            diagnostics.Report(
                "FLET1505",
                $"Startup file '{filePath}' must be a relative .flet path inside the project.",
                source,
                span);
            return;
        }

        string? target = parts.Length == 4 ? parts[3] : null;
        bool validTarget = kind switch
        {
            FletProjectStartupKind.Root => target is null,
            FletProjectStartupKind.Function => target is not null && IsIdentifier(target),
            FletProjectStartupKind.Event => target is not null && IsQualifiedName(target),
            _ => false
        };
        if (!validTarget)
        {
            ReportInvalidStartup(source, span, diagnostics);
            return;
        }

        startup = new FletProjectStartup(filePath, kind, target);
    }

    private static void ReportInvalidStartup(SourceText source, TextSpan span, DiagnosticBag diagnostics) =>
        diagnostics.Report(
            "FLET1505",
            "Expected 'startup <file.flet> root', 'startup <file.flet> function <name>', " +
            "or 'startup <file.flet> event <qualified-name>'.",
            source,
            span);

    /// <summary>The settings that name one of the project's folders (FROGLET_SPEC.md §15.1.3).</summary>
    private static readonly HashSet<string> FolderKeywords = new(StringComparer.Ordinal) { "sources", "site", "public" };

    /// <summary>Records <c>sources</c>, <c>site</c> or <c>public</c>: one folder inside the project, named once.</summary>
    private static void ParseFolder(ManifestState state, FletManifestEntry entry)
    {
        string keyword = entry.Parts[0];
        TextSpan span = entry.Words.Count > 1 ? entry.Words[1].Span : entry.Span;
        if (entry.Parts.Length != 2)
        {
            state.Diagnostics.Report(
                "FLET1526",
                entry.FromBlock
                    ? $"Expected '{keyword} = \"<folder>\"' in the project block."
                    : $"Expected '{keyword} <folder>' in the Froglet project manifest.",
                state.Source,
                entry.Span);
            return;
        }

        string folder = entry.Parts[1].Replace('\\', '/').TrimEnd('/');
        if (!IsSafeRelativeFolder(folder))
        {
            state.Diagnostics.Report(
                "FLET1526",
                $"The {keyword} folder '{entry.Parts[1]}' must be a relative folder inside the project, " +
                "without '.' or '..'.",
                state.Source,
                span);
            return;
        }

        if (!state.Folders.TryAdd(keyword, folder))
        {
            state.Diagnostics.Report(
                "FLET1526",
                $"The {keyword} folder is already set.",
                state.Source,
                span);
        }
    }

    /// <summary>The block naming a package's API modules: <c>api { modules = ["weather", "weather.model"] }</c>.</summary>
    public const string ApiKeyword = "api";

    /// <summary><c>api modules a b</c> (the block's <c>modules = [a, b]</c>): the dotted module names, read once.</summary>
    private static void ParseApi(ManifestState state, FletManifestEntry entry)
    {
        if (entry.Parts.Length < 3 || entry.Parts[1] != "modules")
        {
            state.Diagnostics.Report(
                "FLET1531",
                entry.FromBlock
                    ? "Expected 'api { modules = [\"name\", \"name.module\"] }' in the project block."
                    : "Expected 'api modules <module>…' in the Froglet project manifest.",
                state.Source,
                entry.Span);
            return;
        }
        if (state.ApiModules is not null)
        {
            state.Diagnostics.Report("FLET1531", "The package's API modules are already listed.", state.Source, entry.Span);
            return;
        }

        state.ApiModules = [];
        for (int index = 2; index < entry.Words.Count; index++)
        {
            FletManifestWord word = entry.Words[index];
            string[] segments = word.Text.Split('.');
            if (segments.Any(segment => !IsIdentifier(segment)))
            {
                state.Diagnostics.Report(
                    "FLET1531",
                    $"'{word.Text}' is not a module name: write it as an import names it (weather, weather.model).",
                    state.Source,
                    word.Span);
                continue;
            }
            state.ApiModules.Add(word);
        }
    }

    /// <summary>
    /// The API modules relative to the package's name: each must start with it (its full <c>owner.name</c>, or its
    /// short name), and a package without a name has no API to declare.
    /// </summary>
    private static IReadOnlyList<string> FinishApiModules(ManifestState state, string? packageName)
    {
        if (state.ApiModules is not { Count: > 0 } words)
            return [];
        List<string> modules = [];
        foreach (FletManifestWord word in words)
        {
            string? inside = packageName is null ? null : RelativeToPackage(word.Text, packageName) ??
                RelativeToPackage(word.Text, FletPackageNaming.ShortName(packageName));
            if (inside is null)
            {
                state.Diagnostics.Report(
                    "FLET1531",
                    packageName is null
                        ? "Only a package lists its API modules: name it first (project weather { … })."
                        : $"'{word.Text}' is not a module of package '{packageName}': its API modules start with its name.",
                    state.Source,
                    word.Span);
                continue;
            }
            if (!modules.Contains(inside, StringComparer.Ordinal))
                modules.Add(inside);
        }
        return modules;
    }

    private static string? RelativeToPackage(string module, string packageName) =>
        module == packageName ? string.Empty
        : module.StartsWith(packageName + ".", StringComparison.Ordinal) ? module[(packageName.Length + 1)..]
        : null;

    private static bool IsSafeRelativeFolder(string value)
    {
        if (value.Length == 0 || value.Contains(':') || Path.IsPathRooted(value) || value.StartsWith('/'))
            return false;

        string[] segments = value.Split('/');
        return segments.All(segment => segment.Length > 0 && segment is not "." and not ".." &&
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static bool IsSafeRelativeFletPath(string value)
    {
        if (value.Length == 0 || value.Contains(':') || Path.IsPathRooted(value) ||
            !string.Equals(Path.GetExtension(value), ".flet", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = value.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 &&
            segments.All(segment => segment is not "." and not ".." &&
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static bool IsQualifiedName(string value)
    {
        string[] segments = value.Split('.');
        return segments.Length > 0 && segments.All(IsIdentifier);
    }

    private static bool IsIdentifier(string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_'))
            return false;

        return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
