using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.ProjectSystem;
using Froglet.Text;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>The quick fix of an old manifest: the block to write (null to keep the text), the path to rename it to.</summary>
public sealed record ManifestMigration(string? Text, string? RenameTo);

/// <summary>
/// The manifest in the editor (<c>project.pad</c>, or <c>froglet.fletproj</c> while it is read; Docs/MANIFEST.md §8):
/// the reader's own diagnostics at their exact spans, the old manifest's warning and its quick fix
/// (<see cref="Migration"/>), completion of keys and of the values with a fixed set, hover on keys, and semantic
/// tokens of the project block. A malformed or contradictory <c>forbid</c> is FLET1526 where it is written, and an
/// installed package the <c>forbid</c> statements refuse is FLET1747 on the statement that refuses it.
/// </summary>
/// <remarks>
/// The manifest is read as a dependency's is (<see cref="FletProjectManifest.ParsePackageManifest"/>): the server does
/// not know the directive words a host such as the Studio claims, so they are skipped rather than reported.
/// </remarks>
public sealed class ManifestDocumentAnalyzer : IDocumentLanguageAnalyzer
{
    public const string AnalyzerId = "froglet-project";

    /// <summary>Documents longer than the reader accepts are not analysed beyond its own error.</summary>
    private const int MaximumLength = FletManifestSyntax.MaxTextLength;

    public string Id => AnalyzerId;

    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken)
    {
        string text = document.Content;
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text, document.FilePath);
        cancellationToken.ThrowIfCancellationRequested();
        List<FrogletDiagnostic> diagnostics = [.. result.Diagnostics.Select(diagnostic => diagnostic with { FilePath = document.FilePath })];
        if (text.Length <= MaximumLength && FletManifestMigration.LegacyWarning(text, document.FilePath) is { } warning)
        {
            diagnostics.Add(Migration(document) is null ? warning : warning with
            {
                Help = "The quick fix rewrites it as frog migrate does: the project block, comments included, in " +
                       $"{FletProjectManifest.DefaultFileName}.",
            });
        }
        if (result.Manifest is { Forbids.IsEmpty: false } manifest && File.Exists(document.FilePath))
        {
            // What is installed, against the buffer's forbid statements: only the refusals, which belong on this file.
            DiagnosticBag installed = new();
            FletInstalledPackageSet.Load(manifest, installed);
            diagnostics.AddRange(installed.Where(diagnostic => diagnostic.Code == "FLET1747").Select(diagnostic =>
                OnThisDocument(diagnostic, document)));
        }
        return diagnostics;
    }

    /// <summary>A diagnostic of this manifest, on the open document's path (the buffer may be unsaved).</summary>
    private static FrogletDiagnostic OnThisDocument(FrogletDiagnostic diagnostic, TextDocumentState document)
    {
        if (!string.Equals(Path.GetFullPath(diagnostic.FilePath), Path.GetFullPath(document.FilePath), StringComparison.OrdinalIgnoreCase))
        {
            return diagnostic with
            {
                FilePath = document.FilePath,
                Span = new TextSpan(0, Math.Min(1, document.Content.Length)),
                Position = new TextPosition(1, 1)
            };
        }
        return diagnostic with { FilePath = document.FilePath };
    }

    /// <summary>
    /// What the quick fix of an old manifest does — what <c>frog migrate</c> does: the converted text (null when the
    /// document is already a block), and whether the file is renamed <see cref="FletProjectManifest.DefaultFileName"/>
    /// (when it has the legacy name). Null when there is nothing to do: a block, or a
    /// <see cref="FletProjectManifest.DefaultFileName"/> of blanks and comments only (a legacy one is only renamed); a
    /// legacy file that a manifest of the
    /// new name beside it replaces (it is not read; converting it would not change that); or a document that cannot be
    /// converted (its errors are shown instead).
    /// </summary>
    public static ManifestMigration? Migration(TextDocumentState document)
    {
        if (document.Content.Length > MaximumLength || FletManifestMigration.IsShadowed(document.FilePath))
            return null;
        string? text = null;
        if (!FletManifestSyntax.IsBlock(document.Content) && !FletManifestSyntax.IsEmpty(document.Content))
        {
            FletManifestMigrationResult result = FletManifestMigration.Migrate(document.Content, document.FilePath);
            if (result is not { IsSuccess: true, Changed: true })
                return null;
            text = result.Text;
        }
        string? renameTo = null;
        if (FletProjectManifest.IsLegacyFileName(document.FilePath) && Path.GetDirectoryName(document.FilePath) is { } folder)
        {
            string target = Path.Combine(folder, FletProjectManifest.DefaultFileName);
            if (!File.Exists(target))
                renameTo = target;
        }
        return text is null && renameTo is null ? null : new ManifestMigration(text, renameTo);
    }

    // ───────────────────────────── the block, read for the features ─────────────────────────────

    private static FletManifestDocument? Block(TextDocumentState document)
    {
        if (document.Content.Length > MaximumLength || !FletManifestSyntax.IsBlock(document.Content))
            return null;
        return FletManifestSyntax.Parse(SourceText.From(document.Content, document.FilePath), new DiagnosticBag());
    }

    /// <summary>The chain of entries whose braces hold <paramref name="offset"/>, outermost first.</summary>
    private static List<FletManifestEntrySyntax> Enclosing(FletManifestDocument block, int offset)
    {
        List<FletManifestEntrySyntax> chain = [];
        IReadOnlyList<FletManifestEntrySyntax> entries = block.Entries;
        while (true)
        {
            FletManifestEntrySyntax? inside = entries.FirstOrDefault(entry =>
                entry.OpenBrace is { } open && offset >= open.End &&
                (entry.CloseBrace is not { } close || offset <= close.Start));
            if (inside is null)
                return chain;
            chain.Add(inside);
            entries = inside.Entries;
        }
    }

    private static bool InsideProject(FletManifestDocument block, int offset) =>
        offset >= block.OpenBrace.End && (block.CloseBrace is not { } close || offset <= close.Start);

    // ───────────────────────────── semantic tokens ─────────────────────────────

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language)
    {
        FletManifestDocument? block = Block(document);
        if (block is null)
            return [];
        List<LanguageToken> tokens = [new(block.ProjectKeyword, "keyword")];
        if (block.Name is { } name)
            tokens.Add(new LanguageToken(name.Span, "namespace", IsDeclaration: true));
        foreach (FletManifestEntrySyntax entry in block.Entries)
            AddEntry(tokens, entry, owner: null);
        tokens.Sort((left, right) => left.Span.Start.CompareTo(right.Span.Start));
        return tokens;
    }

    private static void AddEntry(List<LanguageToken> tokens, FletManifestEntrySyntax entry, string? owner)
    {
        tokens.Add(new LanguageToken(entry.Key.Span, owner is null && entry.Shape != FletManifestEntryShape.Property ? "keyword" : "property"));
        foreach (FletManifestValue argument in entry.Arguments)
            AddValue(tokens, argument);
        if (entry.Value is { } value)
            AddValue(tokens, value);
        foreach (FletManifestEntrySyntax child in entry.Entries)
            AddEntry(tokens, child, entry.Key.Text);
    }

    private static void AddValue(List<LanguageToken> tokens, FletManifestValue value)
    {
        switch (value.Kind)
        {
            case FletManifestValueKind.String:
                tokens.Add(new LanguageToken(value.Span, "string"));
                break;
            case FletManifestValueKind.Number:
                tokens.Add(new LanguageToken(value.Span, "number"));
                break;
            case FletManifestValueKind.Boolean:
                tokens.Add(new LanguageToken(value.Span, "keyword"));
                break;
            case FletManifestValueKind.Name:
                tokens.Add(new LanguageToken(value.Span, "enumMember"));
                break;
            case FletManifestValueKind.List:
                foreach (FletManifestValue item in value.Items)
                    AddValue(tokens, item);
                break;
        }
    }

    // ───────────────────────────── hover ─────────────────────────────

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        FletManifestDocument? block = Block(document);
        if (block is null)
            return null;
        if (block.ProjectKeyword.Start <= offset && offset <= block.ProjectKeyword.End)
        {
            return new LanguageHover(block.ProjectKeyword,
                $"**project** — the project block of `{FletProjectManifest.DefaultFileName}` (Docs/MANIFEST.md). The word after it is the " +
                "package name (replaces `name`); an application without one writes `project {`.");
        }
        return HoverIn(block.Entries, owner: null, offset);
    }

    private static LanguageHover? HoverIn(IReadOnlyList<FletManifestEntrySyntax> entries, string? owner, int offset)
    {
        foreach (FletManifestEntrySyntax entry in entries)
        {
            if (entry.Key.Span.Start <= offset && offset <= entry.Key.Span.End)
            {
                string? markdown = owner is null ? TopLevelHover(entry.Key.Text) : NestedHover(owner, entry.Key.Text);
                return markdown is null ? null : new LanguageHover(entry.Key.Span, markdown);
            }
            if (entry.OpenBrace is { } open && offset >= open.End && (entry.CloseBrace is not { } close || offset <= close.Start))
                return HoverIn(entry.Entries, owner is null ? entry.Key.Text : owner == "dependencies" ? Dependency : owner, offset);
        }
        return null;
    }

    private static string? TopLevelHover(string key)
    {
        if (TopLevelKeys.FirstOrDefault(candidate => candidate.Key == key) is { } known)
            return $"**{known.Key}** — {known.Meaning}\n\nLine format: `{known.Line}`";
        if (FletAppSettingsSchema.Owners.Contains(key))
        {
            return $"**{key}** — the settings of {(key == "app" ? "the application" : "the " + key + " build")} " +
                   $"(FROGLET_SPEC.md §15.4.9): {string.Join(", ", FletAppSettingsSchema.KeysOf(key).Select(setting => "`" + setting.Key + "`"))}.";
        }
        return null;
    }

    private static string? NestedHover(string owner, string key)
    {
        if (FletAppSettingsSchema.Find(owner, key) is { } setting)
        {
            List<string> parts = [$"**{owner} {key}**"];
            if (setting.Choices is { } choices)
                parts.Add("one of " + string.Join(", ", choices.Select(choice => "`" + choice + "`")));
            if (setting.Default is { } value)
                parts.Add($"default `{value}`");
            if (setting.Repeatable)
                parts.Add("a list gives one setting per element");
            return string.Join(" — ", parts);
        }
        return NestedKeys.TryGetValue(owner, out (string Key, string Meaning)[]? keys) &&
               keys.FirstOrDefault(candidate => candidate.Key == key) is { Key: not null } nested
            ? $"**{(owner == Dependency ? "dependency" : owner)} {nested.Key}** — {nested.Meaning}"
            : owner == "dependencies" ? $"**{key}** — a dependency; its value is a version range (`\"^1.2.0\"`), a Git source, " +
              "or a block: `{ version = \"^1.2.0\", registry = work }` (a named registry), `{ path = \"../lib\" }` (a folder)."
            : owner == "registries" ? $"**{key}** — a named registry: dependencies written `{{ version = …, registry = {key} }}` come from it, " +
              "and from it only. Its token, if it needs one, is the one `frog login <url>` stored for this exact address."
            : owner == "features" ? $"**{key}** — a language feature; its value lists its parts (`[runtime, native]`, `[]` for declarative only)."
            : null;
    }

    // ───────────────────────────── completion ─────────────────────────────

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        if (ForbidCompletion(document.Content, offset) is { } forbidden)
            return forbidden;
        FletManifestDocument? block = Block(document);
        if (block is null)
        {
            // An empty file, or the line format: the block is the only thing worth offering.
            return FletManifestSyntax.IsBlock(document.Content) || document.Content.Trim().Length > 0 && !LooksEmpty(document.Content)
                ? []
                : [new LanguageCompletion("project", CompletionEntryKind.Keyword, "the project block",
                    InsertText: "project name {\n    version = \"0.1.0\"\n}\n")];
        }
        if (!InsideProject(block, offset))
            return [];

        List<FletManifestEntrySyntax> chain = Enclosing(block, offset);
        if (chain.Count == 0)
        {
            return TopLevelKeys.Select(key => new LanguageCompletion(key.Key, key.Kind, key.Line, key.Meaning))
                .Concat(FletAppSettingsSchema.Owners.Select(owner =>
                    new LanguageCompletion(owner, CompletionEntryKind.Module, $"{owner} {{ … }}", TopLevelHover(owner))))
                .ToArray();
        }

        string owner = chain[0].Key.Text;
        if (chain.Count == 1 && FletAppSettingsSchema.Owners.Contains(owner))
        {
            return FletAppSettingsSchema.KeysOf(owner)
                .Select(setting => new LanguageCompletion(setting.Key, CompletionEntryKind.Property,
                    setting.Default is null ? null : "default " + setting.Default, NestedHover(owner, setting.Key)))
                .ToArray();
        }
        if (chain.Count == 2 && owner == "dependencies")
        {
            // After 'registry =': the names this manifest declares under registries.
            if (AfterRegistryKey(document.Content, offset))
            {
                return block.Entries.Where(entry => entry.Key.Text == "registries").SelectMany(entry => entry.Entries)
                    .Select(entry => new LanguageCompletion(entry.Key.Text, CompletionEntryKind.Module, "a registry this project declares"))
                    .DistinctBy(completion => completion.Label).ToArray();
            }
            return NestedKeys[Dependency].Select(key => new LanguageCompletion(key.Key, CompletionEntryKind.Property, Documentation: key.Meaning)).ToArray();
        }
        if (NestedKeys.TryGetValue(owner, out (string Key, string Meaning)[]? keys))
            return keys.Select(key => new LanguageCompletion(key.Key, CompletionEntryKind.Property, Documentation: key.Meaning)).ToArray();
        return [];
    }

    /// <summary>
    /// After <c>forbid </c>, in either format: the capabilities, then <c>module</c> and <c>package</c>; nothing after
    /// <c>forbid module </c> or <c>forbid package </c>, whose names are the author's. Null elsewhere.
    /// </summary>
    private static IReadOnlyList<LanguageCompletion>? ForbidCompletion(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        string before = text[start..offset].TrimStart();
        if (!before.StartsWith("forbid ", StringComparison.Ordinal))
            return null;
        if (before.StartsWith("forbid module ", StringComparison.Ordinal) || before.StartsWith("forbid package ", StringComparison.Ordinal))
            return [];
        return
        [
            .. FletCapabilities.All.Select(capability =>
                new LanguageCompletion(capability, CompletionEntryKind.Keyword, FletCapabilities.Describe(capability))),
            new LanguageCompletion("module", CompletionEntryKind.Keyword, "forbid module std.process"),
            new LanguageCompletion("package", CompletionEntryKind.Keyword, "forbid package left_pad")
        ];
    }

    /// <summary>Whether the text just before <paramref name="offset"/> is <c>registry =</c> and perhaps the start of a name.</summary>
    private static bool AfterRegistryKey(string text, int offset)
    {
        int position = Math.Min(offset, text.Length);
        while (position > 0 && (char.IsAsciiLetterOrDigit(text[position - 1]) || text[position - 1] is '_' or '-'))
            position--;
        while (position > 0 && text[position - 1] is ' ' or '\t')
            position--;
        if (position == 0 || text[position - 1] != '=')
            return false;
        position--;
        while (position > 0 && text[position - 1] is ' ' or '\t')
            position--;
        return position >= "registry".Length && text.AsSpan(position - "registry".Length, "registry".Length).SequenceEqual("registry") &&
               (position == "registry".Length || !char.IsAsciiLetterOrDigit(text[position - "registry".Length - 1]));
    }

    private static bool LooksEmpty(string text) =>
        text.Split('\n').All(line => line.Trim().Length == 0 || line.TrimStart().StartsWith("//", StringComparison.Ordinal));

    // ───────────────────────────── the keys ─────────────────────────────

    private sealed record TopLevelKey(string Key, CompletionEntryKind Kind, string Line, string Meaning);

    /// <summary>The keys of the project block and the line each replaces (Docs/MANIFEST.md §3).</summary>
    private static readonly TopLevelKey[] TopLevelKeys =
    [
        new("version", CompletionEntryKind.Property, "version 1.2.0", "the package's version, a quoted semantic version: `version = \"1.2.0\"`."),
        new("froglet", CompletionEntryKind.Property, "froglet 0.1", "the Froglet version the package is written for, quoted: `froglet = \"0.1\"`."),
        new("description", CompletionEntryKind.Property, "description …", "one line saying what the package is."),
        new("license", CompletionEntryKind.Property, "license MIT", "an SPDX licence expression."),
        new("authors", CompletionEntryKind.Property, "author A", "the authors: `authors = [\"A\", \"B\"]`."),
        new("repository", CompletionEntryKind.Property, "repository <url>", "where the source lives."),
        new("homepage", CompletionEntryKind.Property, "homepage <url>", "the package's web page, if not its repository."),
        new("keywords", CompletionEntryKind.Property, "keywords a b", "search words of the registry: `keywords = [\"a\", \"b\"]`."),
        new("registry", CompletionEntryKind.Property, "registry <url>", "the registry dependencies come from, unless they name another one: `registry = \"https://frogpkg.example.org\"`."),
        new("registries", CompletionEntryKind.Module, "registry <name> <url>", "other registries some dependencies come from, by name: `registries { work = \"https://pkg.example.com\" }`; a dependency then says `{ version = \"^1.0\", registry = work }`."),
        new("edition", CompletionEntryKind.Property, "edition strict", "the language edition: `edition = strict`."),
        new("allocator", CompletionEntryKind.Property, "allocator mimalloc", "the allocator of native builds: `allocator = auto` (mimalloc for a Windows executable, malloc otherwise), `malloc` or `mimalloc`; `--malloc` wins over it."),
        new("capabilities", CompletionEntryKind.Keyword, "capabilities net fs", "what the package may use: `capabilities net, fs`."),
        new("forbid", CompletionEntryKind.Keyword, "forbid net process", "what nobody in the project may use, not even a dependency: capabilities (`forbid net, process`), host modules (`forbid module std.process`) or packages (`forbid package left_pad`). Refused at `frog add` before download, at `frog update` (the old version is kept) and by the compiler; no command-line option lifts it."),
        new("include", CompletionEntryKind.Keyword, "include std", "native modules available in every file: `include std, core`."),
        new("features", CompletionEntryKind.Module, "feature core.ecs runtime", "language features: `features { core.ecs = [runtime, native] }`."),
        new("languages", CompletionEntryKind.Property, "project grammars", "Map source extensions with `languages { monc = \"minic.fgram\" }`."),
        new("rename", CompletionEntryKind.Property, "keyword aliases", "Add keyword spellings with `rename { retourner = return }`."),
        new("replace", CompletionEntryKind.Property, "module providers", "Choose providers with `replace { allocator = arena }`."),
        new("profile", CompletionEntryKind.Property, "shader", "Restrict allocation and recursion with `profile = shader`."),
        new("syntax", CompletionEntryKind.Property, "syntax policy", "Select syntax with `syntax = [features]` or deny it with `syntax.deny = [for, while]`."),
        new("extensions", CompletionEntryKind.Property, "package ext/units", "JSON language-extension packages: `extensions = [\"ext/units\"]`."),
        new("startup", CompletionEntryKind.Property, "startup main.flet root", "what `frog run` starts: `startup = \"main.flet\"`, or `startup { file = \"s.flet\", function = main }`."),
        new("dependencies", CompletionEntryKind.Module, "dependency json ^1.2.0", "the packages this one uses: `dependencies { json = \"^1.2.0\" }`; `frog add` writes them."),
        new("upstream", CompletionEntryKind.Module, "upstream <url> <version>", "the source a wrapped library comes from: `upstream { url = \"…\", version = \"3.46.0\" }`."),
        new("commands", CompletionEntryKind.Module, "command fmt main", "the command-line programs the package provides (`frog tool install`, `frog x`): `commands { fmt = main }`, or `fmt { function = cli.main, description = \"…\" }`; each an exported function taking nothing or `args: List<String>`, returning `Int` (the exit code) or nothing."),
        new("sandbox", CompletionEntryKind.Module, "sandbox net \"api.example.org:443\"", "how far the commands reach when they run, within the package's capabilities: `sandbox { net = [\"api.example.org:443\"], fs = [cwd, data], fs-read = [project], env = [\"HOME\"] }`; folders are cwd, project, data (its own) and temp. Nothing listed is nothing reached."),
        new("tools", CompletionEntryKind.Module, "tool alice.fmt ^1.4", "the tools this project runs with `frog x`, each in an environment of its own and locked in frog.lock: `tools { alice.fmt = \"^1.4\" }`."),
        new("native", CompletionEntryKind.Keyword, "native m", "the C libraries the package may call (`native m, kernel32`), or where one comes from (`native lib { osx-arm64 = \"…\" }`)."),
        new("blackbox", CompletionEntryKind.Module, "blackbox on hitch 50", "the black box recorder: `blackbox { enabled = true, hitch = 50 }`."),
        new("interop", CompletionEntryKind.Keyword, "interop python", "the languages this project's programs embed and import from: `interop python` lets a file headed `interop python` write `import python \"numpy\"`."),
        new("platforms", CompletionEntryKind.Keyword, "platforms desktop mobile", "the platforms the application targets: `platforms desktop, mobile`."),
        new("capability", CompletionEntryKind.Keyword, "capability camera \"Why.\"", "a device capability and the reason shown to the user: `capability camera \"Scans receipts.\"`."),
    ];

    /// <summary>The owner of the keys inside one dependency's block (<c>dependencies { json { … } }</c>).</summary>
    private const string Dependency = "dependencies.*";

    /// <summary>The keys of the nested blocks the reader knows.</summary>
    private static readonly Dictionary<string, (string Key, string Meaning)[]> NestedKeys = new(StringComparer.Ordinal)
    {
        [Dependency] =
        [
            ("version", "the version range, quoted: `version = \"^1.2.0\"`."),
            ("registry", "the named registry (declared in `registries`) the package comes from, and only it."),
            ("path", "a folder holding the package's sources, relative to this file; read in place, locked without a hash, refused by `frog publish`."),
        ],
        ["startup"] = [("file", "the file `frog run` starts."), ("function", "the function it calls."), ("event", "the event it waits for, e.g. `app.ready`.")],
        ["upstream"] = [("url", "the source's address."), ("version", "the version wrapped, quoted.")],
        ["blackbox"] = [("enabled", "`true` or `false`."), ("hitch", "a frame slower than this many milliseconds is recorded.")],
        ["sandbox"] =
        [
            ("net", "the endpoints the commands may reach: `[\"api.example.org:443\"]`."),
            ("fs", "the folders they may read and write: cwd, project, data, temp."),
            ("fs-read", "the folders they may only read: cwd, project, data, temp."),
            ("env", "the variables they may read: `[\"HOME\", \"MYTOOL_*\"]`."),
        ],
        ["native"] =
        [
            ("source", "the folder of the C or C++ sources frog builds."), ("files", "the files built, from `source`."),
            ("defines", "preprocessor definitions, `[\"X=1\"]`."), ("cargo", "a Rust crate folder frog builds."),
            ("win-x64", "the library for Windows x64: a path, or `{ url = …, sha256 = … }`."),
            ("linux-x64", "the library for Linux x64."), ("osx-arm64", "the library for macOS on Apple silicon."),
            ("osx-x64", "the library for macOS on Intel."),
        ],
    };
}
