using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// One setting of a manifest, whatever its format: the keyword and its arguments as the line format writes them, each
/// with the span it comes from. Both the line reader and the project block produce these, and every check of
/// <see cref="FletProjectManifestLoader"/> reads them (Docs/MANIFEST.md §3, "Lowering").
/// </summary>
/// <param name="Words">The keyword, then the arguments.</param>
/// <param name="Rest">The arguments as one text: what a free-text setting (<c>description</c>) holds.</param>
/// <param name="Span">Where a diagnostic about the whole setting goes: the line, or the block's value.</param>
/// <param name="Line">The one-based line of the keyword.</param>
/// <param name="FromBlock">Whether the entry comes from the project block.</param>
internal sealed record FletManifestEntry(
    IReadOnlyList<FletManifestWord> Words,
    string Rest,
    TextSpan Span,
    int Line,
    bool FromBlock)
{
    public string Keyword => Words[0].Text;

    public string[] Parts => Words.Select(word => word.Text).ToArray();
}

/// <summary>Turns a parsed project block into <see cref="FletManifestEntry"/> values (Docs/MANIFEST.md §3).</summary>
internal sealed class FletManifestLowering
{
    private readonly SourceText _source;
    private readonly DiagnosticBag _diagnostics;
    private readonly List<FletManifestEntry> _entries = [];

    /// <summary>Line-format keywords that the block spells otherwise, with the block's spelling.</summary>
    private static readonly Dictionary<string, string> LineOnlyKeywords = new(StringComparer.Ordinal)
    {
        ["name"] = "the name follows 'project': project weather { … }",
        ["author"] = "write authors = [\"Ada Lovelace\"]",
        ["dependency"] = "write dependencies { json = \"^1.2.0\" }",
        ["feature"] = "write features { core.ecs = [runtime] }",
        ["package"] = "write extensions = [\"path/to/package\"]",
    };

    /// <summary>Top-level keys whose value is one string.</summary>
    private static readonly HashSet<string> StringProperties = new(StringComparer.Ordinal)
    {
        "version", "froglet", "description", "license", "repository", "homepage", "registry",
        // FROGLET_SPEC.md §15.1.3: the project's folders.
        "sources", "site", "public"
    };

    /// <summary>Top-level keys written as a statement of names.</summary>
    private static readonly HashSet<string> NameStatements = new(StringComparer.Ordinal)
    {
        "capabilities", "platforms", FletProjectManifestLoader.ForbidKeyword
    };

    private FletManifestLowering(SourceText source, DiagnosticBag diagnostics)
    {
        _source = source;
        _diagnostics = diagnostics;
    }

    public static IReadOnlyList<FletManifestEntry> Lower(FletManifestDocument document, DiagnosticBag diagnostics)
    {
        FletManifestLowering lowering = new(document.Source, diagnostics) { _isPack = document.IsPack };
        // A pack's header comes first, so every entry after it is checked as a pack's (Docs/DESIGN-PACKS.md §1).
        if (document.IsPack)
            lowering.Add([new FletManifestWord(FletManifestSyntax.PackHeader, document.ProjectKeyword, false)], document.ProjectKeyword);
        if (document.Name is { } name)
            lowering.Add([new FletManifestWord("name", document.ProjectKeyword, false), name.ToWord()], name.Span);
        foreach (FletManifestEntrySyntax entry in document.Entries)
            lowering.LowerTop(entry);
        return lowering._entries;
    }

    private bool _isPack;

    private const string PackagesKey = FletPackManifest.PackagesKey;

    private void Report(TextSpan span, string message) =>
        _diagnostics.Report(FletManifestSyntax.ShapeCode, message, _source, span);

    private void Add(List<FletManifestWord> words, TextSpan span, string? rest = null)
    {
        int line = _source.GetPosition(words[0].Span.Start).Line;
        _entries.Add(new FletManifestEntry(words, rest ?? string.Join(' ', words.Skip(1).Select(word => word.Text)),
            span, line, FromBlock: true));
    }

    private static FletManifestWord KeyWord(FletManifestEntrySyntax entry, string? text = null) =>
        new(text ?? entry.Key.Text, entry.Key.Span, false);

    private void LowerTop(FletManifestEntrySyntax entry)
    {
        string key = entry.Key.Text;
        if (entry.Key.Kind == FletManifestValueKind.String)
        {
            Report(entry.Key.Span, $"A top-level key is a name, not a string: {key}.");
            return;
        }
        if (LineOnlyKeywords.TryGetValue(key, out string? hint))
        {
            Report(entry.Key.Span, $"'{key}' is the line format's spelling; in the project block, {hint}.");
            return;
        }

        if (StringProperties.Contains(key))
        {
            if (RequireProperty(entry, $"{key} = \"…\"") is { } value && RequireString(value, key) is { } text)
                Add([KeyWord(entry), text], value.Span, text.Text);
            return;
        }

        switch (key)
        {
            case "edition":
                if (RequireProperty(entry, "edition = strict") is { } edition && RequireWord(edition, "edition") is { } word)
                    Add([KeyWord(entry), word], edition.Span);
                return;
            case FletProjectManifestLoader.AllocatorKeyword:
                if (RequireProperty(entry, "allocator = mimalloc") is { } allocator &&
                    RequireWord(allocator, "allocator") is { } name)
                    Add([KeyWord(entry), name], allocator.Span);
                return;
            case FletProjectManifestLoader.ParallelKeyword:
                if (RequireProperty(entry, "parallel = off") is { } parallel &&
                    RequireWord(parallel, "parallel") is { } enabled)
                    Add([KeyWord(entry), enabled], parallel.Span);
                return;
            case FletProjectManifestLoader.HybridKeyword:
                if (RequireProperty(entry, "hybrid = llvm") is { } hybrid &&
                    RequireWord(hybrid, "hybrid") is { } mode)
                    Add([KeyWord(entry), mode], hybrid.Span);
                return;
            case "authors":
                foreach (FletManifestValue author in RequireStringList(entry, "authors = [\"Ada Lovelace\"]"))
                    Add([KeyWord(entry, "author"), author.ToWord()], author.Span, author.Text);
                return;
            case "keywords":
            {
                List<FletManifestValue> words = RequireStringList(entry, "keywords = [\"weather\", \"game\"]");
                if (words.Count > 0)
                    Add([KeyWord(entry), .. words.Select(word => word.ToWord())], entry.Value!.Span);
                return;
            }
            case "extensions":
                foreach (FletManifestValue path in RequireStringList(entry, "extensions = [\"path/to/package\"]"))
                    Add([KeyWord(entry, "package"), path.ToWord()], path.Span);
                return;
            case "include":
                if (RequireStatement(entry, "include std, core"))
                {
                    foreach (FletManifestValue module in entry.Arguments)
                        Add([KeyWord(entry), module.ToWord()], module.Span);
                }
                return;
            case "native":
                LowerNative(entry);
                return;
            case "startup":
                LowerStartup(entry);
                return;
            case "features":
                LowerFeatures(entry);
                return;
            case "dependencies":
                if (_isPack)
                {
                    _diagnostics.Report(FletPackManifest.Code,
                        "A pack lists what it brings in 'packages { owner.name = \"^1.0.0\" }', not in 'dependencies'.",
                        _source, entry.Key.Span);
                    return;
                }
                LowerDependencies(entry);
                return;
            case "registries":
                LowerRegistries(entry);
                return;
            case PackagesKey:
                if (!_isPack)
                {
                    _diagnostics.Report(FletPackManifest.Code,
                        "Only a pack has 'packages { }' (its manifest starts with 'pack owner.name {'); a project lists " +
                        "what it uses in 'dependencies { }'.",
                        _source, entry.Key.Span);
                    return;
                }
                LowerDependencies(entry, PackagesKey + " { frogengine.gpu = \"^0.3.0\" }");
                return;
            case "upstream":
                LowerUpstream(entry);
                return;
            case "commands":
                LowerCommands(entry);
                return;
            case "sandbox":
                LowerSandbox(entry);
                return;
            case "tools":
                LowerTools(entry);
                return;
            case "blackbox":
                LowerBlackbox(entry);
                return;
            case "capability":
                if (RequireStatement(entry, "capability camera \"Why the app uses it.\""))
                    AddStatement(entry);
                return;
        }

        if (NameStatements.Contains(key))
        {
            if (RequireStatement(entry, $"{key} a, b"))
                AddStatement(entry);
            return;
        }

        if (FletAppSettingsSchema.Owners.Contains(key, StringComparer.Ordinal))
        {
            LowerSettings(entry);
            return;
        }

        LowerGeneric(entry);
    }

    /// <summary>A statement as it is, or any other key (a host's word, <c>forbid</c>, an unknown key that the
    /// loader reports): a property gives <c>key value…</c>, a block one entry per property.</summary>
    private void LowerGeneric(FletManifestEntrySyntax entry)
    {
        switch (entry.Shape)
        {
            case FletManifestEntryShape.Statement:
                AddStatement(entry);
                return;
            case FletManifestEntryShape.Property:
                Add([KeyWord(entry), .. Spread(entry.Value!)], entry.Value!.Span);
                return;
            default:
                if (entry.Arguments.Count > 0)
                {
                    Report(entry.Arguments[0].Span, $"A '{entry.Key.Text}' block takes no words before '{{'.");
                    return;
                }
                foreach (FletManifestEntrySyntax child in entry.Entries)
                {
                    if (child.Shape != FletManifestEntryShape.Property)
                    {
                        Report(child.Key.Span,
                            $"Write each setting of '{entry.Key.Text}' as 'key = value'.");
                        continue;
                    }
                    Add([KeyWord(entry), KeyWord(child), .. Spread(child.Value!)], child.Value!.Span);
                }
                return;
        }
    }

    private void AddStatement(FletManifestEntrySyntax entry) =>
        Add([KeyWord(entry), .. entry.Arguments.Select(argument => argument.ToWord())],
            entry.Arguments.Count == 0 ? entry.Key.Span : TextSpan.FromBounds(entry.Arguments[0].Span.Start, entry.Span.End));

    /// <summary>A value as words: a list spreads into its elements.</summary>
    private IEnumerable<FletManifestWord> Spread(FletManifestValue value)
    {
        if (value.Kind != FletManifestValueKind.List)
        {
            yield return value.ToWord();
            yield break;
        }
        foreach (FletManifestValue item in value.Items)
        {
            if (item.Kind == FletManifestValueKind.List)
            {
                Report(item.Span, "A list here holds names, strings or numbers, not lists.");
                continue;
            }
            yield return item.ToWord();
        }
    }

    /// <summary><c>app { … }</c> and <c>ios { … }</c>: one setting per property; a list on a repeatable key of one
    /// word (<c>scheme</c>, <c>link</c>) gives one setting per element.</summary>
    private void LowerSettings(FletManifestEntrySyntax entry)
    {
        string owner = entry.Key.Text;
        if (entry.Shape != FletManifestEntryShape.Block || entry.Arguments.Count > 0)
        {
            Report(entry.Key.Span, $"Write the settings of '{owner}' as a block: {owner} {{ key = value }}.");
            return;
        }
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property)
            {
                Report(child.Key.Span, $"Write each setting of '{owner}' as 'key = value'.");
                continue;
            }
            FletManifestValue value = child.Value!;
            FletSettingKey? schema = FletAppSettingsSchema.Find(owner, child.Key.Text);
            if (value.Kind == FletManifestValueKind.List && schema is { Repeatable: true, MaximumWords: 1 })
            {
                foreach (FletManifestValue item in value.Items)
                    Add([KeyWord(entry), KeyWord(child), item.ToWord()], item.Span);
                continue;
            }
            Add([KeyWord(entry), KeyWord(child), .. Spread(value)], value.Span);
        }
    }

    /// <summary><c>native m, kernel32</c> authorizes libraries; <c>native lib { … }</c> describes one library.</summary>
    private void LowerNative(FletManifestEntrySyntax entry)
    {
        if (entry.Shape == FletManifestEntryShape.Statement)
        {
            if (entry.Arguments.Count == 0)
                Report(entry.Key.Span, "Expected 'native <library>', for example 'native m'.");
            foreach (FletManifestValue authorized in entry.Arguments)
                Add([KeyWord(entry), authorized.ToWord()], authorized.Span);
            return;
        }
        if (entry.Shape != FletManifestEntryShape.Block || entry.Arguments.Count != 1)
        {
            Report(entry.Key.Span,
                "Expected 'native <library>, …' or 'native <library> { <platform> = \"path\" | source = \"folder\" | cargo = \"folder\" }'.");
            return;
        }

        FletManifestWord native = KeyWord(entry);
        FletManifestWord library = entry.Arguments[0].ToWord();
        if (entry.Entries.Count == 0)
        {
            Add([native, library], entry.Arguments[0].Span);
            return;
        }

        FletManifestEntrySyntax? source = null;
        FletManifestEntrySyntax? files = null;
        FletManifestEntrySyntax? defines = null;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            string key = child.Key.Text;
            switch (key)
            {
                case "source":
                    source = child;
                    break;
                case "files":
                    files = child;
                    continue;
                case "defines":
                    defines = child;
                    continue;
            }

            if (key == "source" || key == "cargo")
            {
                if (RequireProperty(child, $"{key} = \"folder\"") is { } folder && RequireString(folder, key) is { } path)
                {
                    if (key == "cargo")
                        Add([native, library, KeyWord(child), path], folder.Span);
                }
                continue;
            }

            if (child.Shape == FletManifestEntryShape.Property)
            {
                if (RequireString(child.Value!, key) is { } file)
                    Add([native, library, KeyWord(child), file], child.Value!.Span);
                continue;
            }

            if (child.Shape == FletManifestEntryShape.Block && child.Arguments.Count == 0)
            {
                FletManifestValue? url = null;
                FletManifestValue? sha = null;
                foreach (FletManifestEntrySyntax part in child.Entries)
                {
                    if (part.Shape != FletManifestEntryShape.Property || part.Key.Text is not ("url" or "sha256"))
                    {
                        Report(part.Key.Span, "A downloaded file has 'url = \"https://…\"' and 'sha256 = \"<hex>\"'.");
                        continue;
                    }
                    if (RequireString(part.Value!, part.Key.Text) is null)
                        continue;
                    if (part.Key.Text == "url")
                        url = part.Value;
                    else
                        sha = part.Value;
                }
                if (url is null || sha is null)
                {
                    Report(child.Key.Span,
                        $"The download for {key} needs both 'url = \"https://…\"' and 'sha256 = \"<hex>\"': frog refuses a file whose hash differs.");
                    continue;
                }
                string hash = sha.Text.StartsWith("sha256:", StringComparison.Ordinal) ? sha.Text : "sha256:" + sha.Text;
                Add([native, library, KeyWord(child), url.ToWord(), new FletManifestWord(hash, sha.Span, true)], url.Span);
                continue;
            }

            Report(child.Key.Span,
                $"Expected '<platform> = \"path\"', '<platform> {{ url = …, sha256 = … }}', 'source = \"folder\"' or 'cargo = \"folder\"' in 'native {library.Text}'.");
        }

        if (source is null)
        {
            if (files is not null || defines is not null)
                Report((files ?? defines)!.Key.Span, "'files' and 'defines' go with 'source = \"folder\"'.");
            return;
        }
        if (source.Value is not { Kind: FletManifestValueKind.String } folderValue)
            return;
        List<FletManifestWord> words = [native, library, KeyWord(source), folderValue.ToWord()];
        if (files is not null)
            words.AddRange(RequireStringList(files, "files = [\"a.c\", \"b.cpp\"]").Select(file => file.ToWord()));
        if (defines is not null)
        {
            words.AddRange(RequireStringList(defines, "defines = [\"NAME=value\"]")
                .Select(define => new FletManifestWord("-D" + define.Text, define.Span, true)));
        }
        Add(words, folderValue.Span);
    }

    /// <summary><c>startup = "main.flet"</c> or <c>startup { file = "…", function = main }</c> (or <c>event</c>).</summary>
    private void LowerStartup(FletManifestEntrySyntax entry)
    {
        FletManifestWord startup = KeyWord(entry);
        if (entry.Shape == FletManifestEntryShape.Property)
        {
            if (RequireString(entry.Value!, "startup") is { } file)
                Add([startup, file, new FletManifestWord("root", entry.Value!.Span, false)], entry.Value!.Span);
            return;
        }
        if (entry.Shape != FletManifestEntryShape.Block || entry.Arguments.Count > 0)
        {
            Report(entry.Key.Span, "Expected 'startup = \"main.flet\"' or 'startup { file = \"main.flet\", function = main }'.");
            return;
        }
        FletManifestValue? fileValue = null;
        FletManifestEntrySyntax? target = null;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property || child.Key.Text is not ("file" or "function" or "event"))
            {
                Report(child.Key.Span, "A startup block has 'file', and 'function' or 'event'.");
                return;
            }
            if (child.Key.Text == "file")
            {
                fileValue = child.Value;
                continue;
            }
            if (target is not null)
            {
                Report(child.Key.Span, "A startup has one 'function' or one 'event'.");
                return;
            }
            target = child;
        }
        if (fileValue is null)
        {
            Report(entry.Key.Span, "The startup block needs 'file = \"main.flet\"'.");
            return;
        }
        if (RequireString(fileValue, "file") is not { } path)
            return;
        if (target is null)
        {
            Add([startup, path, new FletManifestWord("root", entry.Key.Span, false)], fileValue.Span);
            return;
        }
        if (RequireWord(target.Value!, target.Key.Text) is { } name)
            Add([startup, path, KeyWord(target), name], target.Value!.Span);
    }

    /// <summary><c>features { core.ecs = [runtime, native] }</c>.</summary>
    private void LowerFeatures(FletManifestEntrySyntax entry)
    {
        if (!RequireBlock(entry, "features { core.ecs = [runtime] }"))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property || child.Value!.Kind != FletManifestValueKind.List)
            {
                Report(child.Key.Span, $"Write '{child.Key.Text} = [runtime, compiler, native]', or '= []' for a declarative feature only.");
                continue;
            }
            List<FletManifestWord> words = [KeyWord(entry, "feature"), child.Key.ToWord()];
            foreach (FletManifestValue permission in child.Value.Items)
            {
                if (RequireWord(permission, "a permission") is { } word)
                    words.Add(word);
            }
            Add(words, child.Key.Span);
        }
    }

    /// <summary>
    /// <c>dependencies { json = "^1.2.0" }</c>, and the block form of a dependency with options:
    /// <c>acme.tools { version = "^1.2", registry = work }</c> lowers to <c>dependency acme.tools ^1.2 registry work</c>,
    /// <c>mylib { path = "../mylib" }</c> to <c>dependency mylib path ../mylib</c>.
    /// </summary>
    private void LowerDependencies(FletManifestEntrySyntax entry, string form = "dependencies { json = \"^1.2.0\" }")
    {
        if (!RequireBlock(entry, form))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape == FletManifestEntryShape.Block && child.Arguments.Count == 0)
            {
                LowerDependencyBlock(entry, child);
                continue;
            }
            if (child.Shape != FletManifestEntryShape.Property)
            {
                Report(child.Key.Span, $"Write '{child.Key.Text} = \"^1.2.0\"': a dependency's name and its version range " +
                    $"(or '{child.Key.Text} {{ version = \"^1.2.0\", registry = work }}', '{child.Key.Text} {{ path = \"../{child.Key.Text}\" }}').");
                continue;
            }
            if (RequireString(child.Value!, "a version range") is { } range)
                Add([KeyWord(entry, "dependency"), child.Key.ToWord(), range], child.Value!.Span);
        }
    }


    /// <summary>The keys a dependency block takes.</summary>
    internal static readonly IReadOnlyList<string> DependencyKeys = ["version", "registry", "path"];

    private void LowerDependencyBlock(FletManifestEntrySyntax entry, FletManifestEntrySyntax child)
    {
        FletManifestValue? version = null;
        FletManifestValue? registry = null;
        FletManifestValue? path = null;
        bool valid = true;
        foreach (FletManifestEntrySyntax option in child.Entries)
        {
            if (option.Shape != FletManifestEntryShape.Property || !DependencyKeys.Contains(option.Key.Text))
            {
                Report(option.Key.Span, $"A dependency block takes {string.Join(", ", DependencyKeys.Select(key => key + " = …"))}: " +
                    $"'{option.Key.Text}' is none of them.");
                valid = false;
                continue;
            }
            ref FletManifestValue? slot = ref option.Key.Text == "version" ? ref version : ref option.Key.Text == "registry" ? ref registry : ref path;
            if (slot is not null)
            {
                Report(option.Key.Span, $"'{option.Key.Text}' is given twice.");
                valid = false;
                continue;
            }
            slot = option.Value;
        }
        if (!valid)
            return;
        FletManifestWord name = child.Key.ToWord();
        if (path is not null)
        {
            if (version is not null || registry is not null)
            {
                Report((version ?? registry)!.Span, "A path dependency takes only 'path': the folder's own manifest gives its " +
                    "version, and it comes from no registry.");
                return;
            }
            if (RequireString(path, "a folder path") is { } folder)
                Add([KeyWord(entry, "dependency"), name, new FletManifestWord("path", child.Key.Span, false), folder], path.Span);
            return;
        }
        if (version is null)
        {
            Report(child.Key.Span, $"Give '{child.Key.Text}' a version range: {child.Key.Text} {{ version = \"^1.0.0\"" +
                (registry is null ? "" : $", registry = {registry.Text}") + " }.");
            return;
        }
        if (RequireString(version, "a version range") is not { } range)
            return;
        if (registry is null)
        {
            Add([KeyWord(entry, "dependency"), name, range], version.Span);
            return;
        }
        if (registry.Kind != FletManifestValueKind.Name)
        {
            Report(registry.Span, $"Name the registry as a word declared in registries {{ }}: registry = {(registry.Kind == FletManifestValueKind.String ? registry.Text : "work")}.");
            return;
        }
        Add([KeyWord(entry, "dependency"), name, range, new FletManifestWord("registry", registry.Span, false), registry.ToWord()],
            child.Key.Span);
    }

    /// <summary><c>registries { work = "https://pkg.example" }</c>: each lowers to <c>registry work https://pkg.example</c>.</summary>
    private void LowerRegistries(FletManifestEntrySyntax entry)
    {
        if (!RequireBlock(entry, "registries { work = \"https://pkg.example\" }"))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property || child.Key.Kind == FletManifestValueKind.String)
            {
                Report(child.Key.Span, $"Write '{child.Key.Text} = \"https://…\"': a registry's name and its address.");
                continue;
            }
            if (RequireString(child.Value!, "a registry address") is { } address)
                Add([KeyWord(entry, "registry"), child.Key.ToWord() with { Quoted = false }, address], child.Value!.Span);
        }
    }

    /// <summary>
    /// <c>commands { fmt = main; lint { function = lint.main, description = "…" } }</c>, lowered to
    /// <c>command fmt main</c> and <c>command lint lint.main "…"</c>.
    /// </summary>
    private void LowerCommands(FletManifestEntrySyntax entry)
    {
        const string form = "commands { fmt = main }";
        if (!RequireBlock(entry, form))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            FletManifestWord command = KeyWord(child, "command");
            if (child.Key.Kind == FletManifestValueKind.String)
            {
                Report(child.Key.Span, $"A command's name is a name, not a string: {child.Key.Text}.");
                continue;
            }
            if (child.Shape == FletManifestEntryShape.Property)
            {
                if (RequireWord(child.Value!, "the command's function") is { } function)
                    Add([command, child.Key.ToWord(), function], child.Key.Span);
                continue;
            }
            if (child.Shape != FletManifestEntryShape.Block || child.Arguments.Count > 0)
            {
                Report(child.Key.Span,
                    $"Write '{child.Key.Text} = main', or '{child.Key.Text} {{ function = main, description = \"…\" }}'.");
                continue;
            }
            FletManifestValue? functionValue = null;
            FletManifestValue? description = null;
            bool valid = true;
            foreach (FletManifestEntrySyntax part in child.Entries)
            {
                if (part.Shape != FletManifestEntryShape.Property || part.Key.Text is not ("function" or "description"))
                {
                    Report(part.Key.Span, "A command block has 'function = <name>' and, optionally, 'description = \"…\"'.");
                    valid = false;
                    continue;
                }
                if (part.Key.Text == "function")
                    functionValue = part.Value;
                else
                    description = part.Value;
            }
            if (!valid)
                continue;
            if (functionValue is null)
            {
                Report(child.Key.Span, $"The command '{child.Key.Text}' needs 'function = <name>'.");
                continue;
            }
            if (RequireWord(functionValue, "the command's function") is not { } name)
                continue;
            List<FletManifestWord> words = [command, child.Key.ToWord(), name];
            if (description is not null)
            {
                if (RequireString(description, "the description") is not { } text)
                    continue;
                words.Add(text);
            }
            Add(words, child.Key.Span, string.Join(' ', words.Skip(1).Select(word => word.Text)));
        }
    }

    /// <summary><c>sandbox { fs = [cwd], env = ["NO_COLOR"] }</c>, lowered to <c>sandbox fs cwd</c>, ….</summary>
    private void LowerSandbox(FletManifestEntrySyntax entry)
    {
        if (!RequireBlock(entry, "sandbox { fs = [cwd], env = [\"NO_COLOR\"] }"))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property || child.Key.Kind == FletManifestValueKind.String)
            {
                Report(child.Key.Span, $"Write '{child.Key.Text} = [values]': each sandbox key takes a list.");
                continue;
            }
            Add([KeyWord(entry), KeyWord(child), .. Spread(child.Value!)], child.Value!.Span);
        }
    }

    /// <summary><c>tools { alice.fmt = "^1.4" }</c>, lowered to <c>tool alice.fmt ^1.4</c>.</summary>
    private void LowerTools(FletManifestEntrySyntax entry)
    {
        if (!RequireBlock(entry, "tools { alice.fmt = \"^1.4\" }"))
            return;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property)
            {
                Report(child.Key.Span, $"Write '{child.Key.Text} = \"^1.2.0\"': a tool's package and its version range.");
                continue;
            }
            if (RequireString(child.Value!, "a version range") is { } range)
                Add([KeyWord(entry, "tool"), child.Key.ToWord(), range], child.Value!.Span);
        }
    }

    /// <summary><c>upstream { url = "https://…", version = "3.46.0" }</c>.</summary>
    private void LowerUpstream(FletManifestEntrySyntax entry)
    {
        const string form = "upstream { url = \"https://…\", version = \"3.46.0\" }";
        if (!RequireBlock(entry, form))
            return;
        FletManifestValue? url = null;
        FletManifestValue? version = null;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            if (child.Shape != FletManifestEntryShape.Property || child.Key.Text is not ("url" or "version") ||
                RequireString(child.Value!, child.Key.Text) is null)
            {
                if (child.Shape != FletManifestEntryShape.Property || child.Key.Text is not ("url" or "version"))
                    Report(child.Key.Span, $"Expected {form}.");
                return;
            }
            if (child.Key.Text == "url")
                url = child.Value;
            else
                version = child.Value;
        }
        if (url is null || version is null)
        {
            Report(entry.Key.Span, $"Expected {form}: both the source URL and the upstream version.");
            return;
        }
        Add([KeyWord(entry), url.ToWord(), version.ToWord()], url.Span);
    }

    /// <summary><c>blackbox { enabled = true, hitch = 50 }</c>, lowered to <c>blackbox on hitch 50</c>.</summary>
    private void LowerBlackbox(FletManifestEntrySyntax entry)
    {
        if (!RequireBlock(entry, "blackbox { enabled = true, hitch = 50 }"))
            return;
        FletManifestWord? enabled = null;
        FletManifestValue? hitch = null;
        foreach (FletManifestEntrySyntax child in entry.Entries)
        {
            FletManifestValue? value = child.Value;
            if (child.Shape == FletManifestEntryShape.Property && child.Key.Text == "enabled" &&
                value!.Kind is FletManifestValueKind.Boolean or FletManifestValueKind.Name)
            {
                string text = value.Text switch { "true" => "on", "false" => "off", _ => value.Text };
                enabled = new FletManifestWord(text, value.Span, false);
                continue;
            }
            if (child.Shape == FletManifestEntryShape.Property && child.Key.Text == "hitch" &&
                value!.Kind is FletManifestValueKind.Number or FletManifestValueKind.String)
            {
                hitch = value;
                continue;
            }
            Report(child.Key.Span, "A blackbox block has 'enabled = true|false' and, optionally, 'hitch = <milliseconds>'.");
            return;
        }
        List<FletManifestWord> words = [KeyWord(entry), enabled ?? new FletManifestWord("on", entry.Key.Span, false)];
        if (hitch is not null)
            words.AddRange([new FletManifestWord("hitch", hitch.Span, false), hitch.ToWord() with { Quoted = false }]);
        Add(words, entry.OpenBrace is { } open ? TextSpan.FromBounds(entry.Key.Span.Start, (entry.CloseBrace ?? open).End) : entry.Span);
    }

    private FletManifestValue? RequireProperty(FletManifestEntrySyntax entry, string form)
    {
        if (entry.Shape == FletManifestEntryShape.Property)
            return entry.Value;
        Report(entry.Key.Span, $"Expected {form}.");
        return null;
    }

    private bool RequireStatement(FletManifestEntrySyntax entry, string form)
    {
        if (entry.Shape == FletManifestEntryShape.Statement && entry.Arguments.Count > 0)
            return true;
        Report(entry.Key.Span, $"Expected {form}.");
        return false;
    }

    private bool RequireBlock(FletManifestEntrySyntax entry, string form)
    {
        if (entry.Shape == FletManifestEntryShape.Block && entry.Arguments.Count == 0)
            return true;
        Report(entry.Key.Span, $"Expected {form}.");
        return false;
    }

    private FletManifestWord? RequireString(FletManifestValue value, string what)
    {
        if (value.Kind == FletManifestValueKind.String)
            return value.ToWord();
        Report(value.Span, value.Kind == FletManifestValueKind.Number
            ? $"Write {what} as a string: \"{value.Text}\"."
            : $"Expected a string for {what}.");
        return null;
    }

    private FletManifestWord? RequireWord(FletManifestValue value, string what)
    {
        if (value.Kind is FletManifestValueKind.Name or FletManifestValueKind.String)
            return value.ToWord() with { Quoted = false };
        Report(value.Span, $"Expected a name for {what}.");
        return null;
    }

    private List<FletManifestValue> RequireStringList(FletManifestEntrySyntax entry, string form)
    {
        if (entry.Shape != FletManifestEntryShape.Property || entry.Value!.Kind != FletManifestValueKind.List)
        {
            Report(entry.Key.Span, $"Expected {form}.");
            return [];
        }
        List<FletManifestValue> strings = [];
        foreach (FletManifestValue item in entry.Value.Items)
        {
            if (item.Kind == FletManifestValueKind.String)
                strings.Add(item);
            else if (item.Kind == FletManifestValueKind.List)
                Report(item.Span, $"Expected a string in {entry.Key.Text}, not a list.");
            else
                Report(item.Span, $"Expected a string in {entry.Key.Text}: \"{item.Text}\".");
        }
        return strings;
    }
}
