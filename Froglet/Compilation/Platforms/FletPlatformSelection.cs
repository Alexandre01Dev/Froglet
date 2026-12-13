using System.Text;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.Platforms;

/// <summary>
/// Diagnostics that hold across platforms (FROGLET_SPEC.md §15.4.3), each reported once: with the platforms it holds
/// on when it holds on some of the targeted ones only — <see cref="Diagnostic.Platforms"/>, and the message ends with
/// <c>(on linux)</c>.
/// </summary>
internal sealed class FletPlatformDiagnostics(FletPlatformSet targeted)
{
    private readonly List<Diagnostic> _items = [];
    private readonly HashSet<(string, string, int, int)> _seen = [];

    public IReadOnlyList<Diagnostic> Items => _items;

    public bool HasErrors => _items.Any(item => item.Severity == FletDiagnosticSeverity.Error);

    public void Report(string code, string message, SourceText text, TextSpan span, FletPlatformSet? platforms = null) =>
        Add(code, message, text, span, platforms, FletDiagnosticSeverity.Error);

    public void ReportWarning(string code, string message, SourceText text, TextSpan span) =>
        Add(code, message, text, span, null, FletDiagnosticSeverity.Warning);

    private void Add(
        string code,
        string message,
        SourceText text,
        TextSpan span,
        FletPlatformSet? platforms,
        FletDiagnosticSeverity severity)
    {
        if (!_seen.Add((code, text.FilePath, span.Start, span.Length)))
            return;
        TextPosition position = text.GetPosition(Math.Clamp(span.Start, 0, text.Length));
        Diagnostic diagnostic = new(code, message, text.FilePath, span, position) { Severity = severity };
        _items.Add(platforms is { } set ? WithPlatforms(diagnostic, set, targeted) : diagnostic);
    }

    /// <summary>
    /// <paramref name="diagnostic"/> as found in the programs of <paramref name="platforms"/>: unchanged when that is
    /// every targeted platform, else with the platforms listed and named at the end of its message.
    /// </summary>
    public static Diagnostic WithPlatforms(Diagnostic diagnostic, FletPlatformSet platforms, FletPlatformSet targeted)
    {
        if (platforms.IsEmpty || platforms.ContainsAll(targeted))
            return diagnostic;
        string message = diagnostic.Message.TrimEnd();
        string ending = message.EndsWith('.') ? "." : string.Empty;
        if (ending.Length > 0)
            message = message[..^1];
        return diagnostic with
        {
            Message = $"{message} (on {platforms}){ending}",
            Platforms = platforms.Names.ToArray()
        };
    }
}

/// <summary>
/// Platform selection for one compilation (FROGLET_SPEC.md §15.4.3): the targeted platforms, the platform whose
/// program is being checked, each file's analysis (made once), and what the current platform's program lost, so that
/// a use of it is FLET4123 rather than an unknown name.
/// </summary>
internal sealed class FletPlatformSelection
{
    private readonly Dictionary<string, FletPlatformFile?> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _checkedModules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _brokenContracts = new(StringComparer.Ordinal);
    private readonly List<FletRemovedDeclaration> _removed = [];

    /// <summary>Whether this program's selection removed <paramref name="name"/>, declared in <paramref name="filePath"/>.</summary>
    public bool WasRemoved(string name, string filePath) =>
        _removed.Any(removed => removed.Name == name && string.Equals(removed.FilePath, filePath, StringComparison.Ordinal));
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FletPlatformSet> _absentModules = new(StringComparer.Ordinal);
    private readonly Dictionary<(string File, int When), Dictionary<int, FletPlatformSet>> _chosenArms = [];

    public FletPlatformSelection(FletPlatformSet targeted, string compilationPlatform, bool explicitTargets = true)
    {
        Targeted = targeted;
        ExplicitTargets = explicitTargets;
        CompilationPlatform = compilationPlatform;
        Platform = compilationPlatform;
        Diagnostics = new FletPlatformDiagnostics(targeted);
    }

    /// <summary>The platforms the project targets.</summary>
    public FletPlatformSet Targeted { get; }

    /// <summary>
    /// Whether the project lists its platforms (a <c>platforms</c> line). Without one, only the compilation platform is
    /// targeted, and the per-target files of §15.3 (<c>name.web.flet</c> beside <c>name.native.flet</c>) are not
    /// reported as untargeted: a project written before §15.4 compiles as before.
    /// </summary>
    public bool ExplicitTargets { get; }

    /// <summary>The platform code is generated for.</summary>
    public string CompilationPlatform { get; }

    /// <summary>The platform whose program the current pass checks.</summary>
    public string Platform { get; private set; }

    /// <summary>The diagnostics found across platforms, once each.</summary>
    public FletPlatformDiagnostics Diagnostics { get; }

    /// <summary>The files analysed so far, by path.</summary>
    public IEnumerable<FletPlatformFile> Files => _files.Values.OfType<FletPlatformFile>();

    /// <summary>Starts the pass that checks the program of <paramref name="platform"/>.</summary>
    public void BeginPass(string platform)
    {
        Platform = platform;
        _removed.Clear();
        _missing.Clear();
        _absentModules.Clear();
    }

    /// <summary>
    /// The text of the current platform's program for one file: <paramref name="text"/> itself when it has no
    /// construct of §15.4, else the selected text (same length, same lines). <paramref name="parse"/> parses the file
    /// with its own syntaxes.
    /// </summary>
    public SourceText Select(SourceText text, Func<SourceText, SyntaxTree> parse)
    {
        FletPlatformFile? file = Analyze(text, parse);
        if (file is null)
            return text;
        FletPlatformFileSelection selection = file.SelectFor(Platform);
        _removed.AddRange(selection.Removed);
        _missing.UnionWith(selection.MissingImplementations);
        foreach ((int when, int arm) in selection.ChosenArms)
        {
            (string, int) key = (text.FilePath, when);
            if (!_chosenArms.TryGetValue(key, out Dictionary<int, FletPlatformSet>? arms))
                _chosenArms[key] = arms = [];
            arms[arm] = arms.GetValueOrDefault(arm).Union(FletPlatformSet.Of(Platform));
        }
        return selection.Text;
    }

    private FletPlatformFile? Analyze(SourceText text, Func<SourceText, SyntaxTree> parse)
    {
        string key = text.FilePath + "\0" + text.Length + "\0" + text.ToString().GetHashCode(StringComparison.Ordinal);
        if (_files.TryGetValue(key, out FletPlatformFile? cached))
            return cached;
        FletPlatformFile? file = null;
        if (FletPlatformFile.MayHaveConstructs(text.ToString()))
        {
            SyntaxTree tree = parse(text);
            // A file that does not parse is left as it is: its errors are reported where it is compiled.
            if (tree.Diagnostics.Count == 0)
                file = FletPlatformFile.Analyze(tree, Targeted, Diagnostics);
            if (FletPlatformFile.FileTargets(tree) is { } targets)
                _fileTargets[text.FilePath] = targets;
        }
        _files[key] = file;
        return file;
    }

    /// <summary>
    /// The targets a file's <c>target</c> header names, as written (the selected text has the line blanked); null
    /// without the line or for a file not seen.
    /// </summary>
    public IReadOnlyList<string>? FileTargetsOf(string filePath) => _fileTargets.GetValueOrDefault(filePath);

    private readonly Dictionary<string, IReadOnlyList<string>> _fileTargets = new(StringComparer.Ordinal);

    /// <summary>The value-form <c>when platform</c> arms the passes chose, with the platforms each served.</summary>
    public IReadOnlyDictionary<int, FletPlatformSet>? ChosenArms(string filePath, int whenStart) =>
        _chosenArms.GetValueOrDefault((filePath, whenStart));

    // ---- Files -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The file a source module <c>dir/name.flet</c> is read from for the current platform (§15.4.4): the existing file
    /// whose name covers it at the highest level — <c>name.ios.flet</c>, <c>name.phone.flet</c>,
    /// <c>name.native.flet</c>, <c>name.flet</c>. Null when the module has files for other platforms but none for
    /// this one (FLET4121); <paramref name="basePath"/> itself when it has no per-platform file at all. The first time a
    /// module is resolved, its files are checked against each other (FLET4120) and against the targeted platforms
    /// (FLET4110).
    /// </summary>
    public string? ResolveModuleFile(string basePath, Func<SourceText, SyntaxTree> parse) =>
        ResolveModuleFile(basePath, parse, out _);

    /// <summary>
    /// As <see cref="ResolveModuleFile(string, Func{SourceText, SyntaxTree})"/>; <paramref name="ambiguous"/> names two
    /// files that cover the platform and neither of which is more precise (<c>camera.apple.flet</c> and
    /// <c>camera.mobile.flet</c> on ios, FLET4128), the first of which is returned.
    /// </summary>
    public string? ResolveModuleFile(string basePath, Func<SourceText, SyntaxTree> parse, out (string First, string Second)? ambiguous)
    {
        ambiguous = null;
        if (!basePath.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
            return basePath;
        string stem = basePath[..^".flet".Length];
        CheckModuleFiles(stem, parse);
        IReadOnlyList<string> best = FletPlatforms.MostPrecise(
            CoveringNames(Platform).Where(name => File.Exists(stem + "." + name + ".flet")),
            name => FletPlatforms.Expand(name));
        if (best.Count > 0)
        {
            string candidate = stem + "." + best[0] + ".flet";
            if (best.Count > 1)
                ambiguous = (Path.GetFileName(candidate), Path.GetFileName(stem + "." + best[1] + ".flet"));
            // A file that breaks the module's contract is FLET4120 already; its platforms' programs read the contract
            // instead, so that each of their uses of the module is not one more error.
            return _brokenContracts.TryGetValue(candidate, out string? contract) ? contract : candidate;
        }
        if (File.Exists(basePath))
            return basePath;
        return VariantFiles(stem).Any() ? null : basePath;
    }

    /// <summary>
    /// The file the entry of a compilation is for the current platform: the entry's per-platform file, as for any
    /// module (§15.4.4), or the entry itself.
    /// </summary>
    public string ResolveEntryFile(string entryPath, Func<SourceText, SyntaxTree> parse)
    {
        string basePath = BaseOf(entryPath);
        return ResolveModuleFile(basePath, parse) ?? entryPath;
    }

    /// <summary><c>dir/name.flet</c> for a per-platform file <c>dir/name.ios.flet</c>; any other path unchanged.</summary>
    public static string BaseOf(string path)
    {
        if (!path.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
            return path;
        string stem = path[..^".flet".Length];
        int dot = stem.LastIndexOf('.');
        int separator = Math.Max(stem.LastIndexOf('/'), stem.LastIndexOf('\\'));
        if (dot > separator && FletPlatforms.IsName(stem[(dot + 1)..]))
            return stem[..dot] + ".flet";
        return path;
    }

    private static IEnumerable<string> CoveringNames(string platform) => FletPlatforms.CoveringNames(platform);

    private static IEnumerable<(string Name, string Path)> VariantFiles(string stem)
    {
        foreach (string name in FletPlatforms.Platforms.Concat(FletPlatforms.Families).Append("native"))
        {
            string path = stem + "." + name + ".flet";
            if (File.Exists(path))
                yield return (name, path);
        }
    }

    private void CheckModuleFiles(string stem, Func<SourceText, SyntaxTree> parse)
    {
        if (!_checkedModules.Add(stem))
            return;
        List<(string Name, string Path)> files = [];
        foreach ((string name, string path) in VariantFiles(stem))
        {
            if (FletPlatforms.Expand(name).Intersect(Targeted).IsEmpty)
            {
                if (!ExplicitTargets)
                    continue;
                SourceText untargeted = Read(path);
                Diagnostics.ReportWarning("FLET4110",
                    $"This file is for {FletPlatforms.Expand(name)}, which the project does not target ('platforms' " +
                    "line): it is not checked and not compiled.",
                    untargeted, new TextSpan(0, 0));
                continue;
            }
            files.Add((name, path));
        }
        if (files.Count == 0)
            return;

        string basePath = stem + ".flet";
        (string Name, string Path) contract = File.Exists(basePath)
            ? (string.Empty, basePath)
            : files.OrderByDescending(file => FletPlatforms.Expand(file.Name).Count)
                .ThenBy(file => FletPlatforms.Expand(file.Name).Mask)
                .First();
        SourceText contractText = Read(contract.Path);
        Dictionary<string, (string Signature, TextSpan Name)>? expected = ExportsOf(contractText, parse);
        if (expected is null)
            return;
        foreach ((string name, string path) in files)
        {
            if (path == contract.Path)
                continue;
            SourceText text = Read(path);
            Dictionary<string, (string Signature, TextSpan Name)>? actual = ExportsOf(text, parse);
            if (actual is null)
                continue;
            string contractName = Path.GetFileName(contract.Path);
            int before = Diagnostics.Items.Count;
            foreach ((string export, (string signature, TextSpan span)) in actual.OrderBy(pair => pair.Value.Name.Start))
            {
                // A file may export more than the contract — names only its platforms' code uses, as a web file's
                // web-only helpers (§15.3) —, never less nor differently.
                if (!expected.TryGetValue(export, out (string Signature, TextSpan Name) wanted))
                    continue;
                if (wanted.Signature != signature)
                {
                    Diagnostics.Report("FLET4120",
                        $"'{export}' is '{signature}' here and '{wanted.Signature}' in {contractName}: every file of a " +
                        "module exports the same declarations.",
                        text, span);
                }
            }
            string[] absent = expected.Keys.Where(export => !actual.ContainsKey(export))
                .Order(StringComparer.Ordinal).ToArray();
            if (absent.Length > 0)
            {
                Diagnostics.Report("FLET4120",
                    $"{Path.GetFileName(path)} does not export {string.Join(", ", absent.Select(export => "'" + export + "'"))}, " +
                    $"which {contractName}, the module's contract, exports.",
                    text, new TextSpan(0, 0));
            }
            if (Diagnostics.Items.Count > before)
                _brokenContracts[path] = contract.Path;
        }
    }

    private static SourceText Read(string path)
    {
        try
        {
            return SourceText.From(File.ReadAllText(path, Encoding.UTF8), path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return SourceText.From(string.Empty, path);
        }
    }

    /// <summary>The exports of a file with their signatures, or null when it does not parse.</summary>
    private static Dictionary<string, (string Signature, TextSpan Name)>? ExportsOf(
        SourceText text,
        Func<SourceText, SyntaxTree> parse)
    {
        SyntaxTree tree = parse(text);
        if (tree.Diagnostics.Count > 0)
            return null;
        Dictionary<string, (string, TextSpan)> exports = new(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            if (statement is not ExportDeclarationSyntax export ||
                FletPlatformFile.NameOf(export.Declaration) is not { } name)
                continue;
            // Of a group, the base (or the first declaration) stands for the export; §15.4.5 holds the rest to it.
            if (exports.ContainsKey(name.Text) && export.Declaration is not FunctionDeclarationSyntax { AbstractKeyword: not null })
                continue;
            exports[name.Text] = (ShapeOf(export, text), name.Span);
        }
        return exports;
    }

    /// <summary>What two files of one module must agree on for an export (§15.4.4).</summary>
    private static string ShapeOf(ExportDeclarationSyntax export, SourceText text)
    {
        StatementSyntax declaration = export.Declaration;
        switch (declaration)
        {
            case FunctionDeclarationSyntax or VariableDeclarationSyntax:
                return FletPlatformFile.SignatureOf(export, text).Replace("abstract ", string.Empty);
            case ClassDeclarationSyntax type:
            {
                StringBuilder shape = new($"{type.ClassKeyword.Text} {type.Identifier.Text}");
                if (type.BaseType is { } baseType)
                    shape.Append(" extends ").Append(FletPlatformFile.Normalize(text.GetText(baseType.Span)));
                foreach (TypeReferenceSyntax implemented in type.InterfaceTypes)
                    shape.Append(" : ").Append(FletPlatformFile.Normalize(text.GetText(implemented.Span)));
                foreach (StatementSyntax member in type.Members)
                {
                    switch (member)
                    {
                        case FunctionDeclarationSyntax { Identifier.Text: var name } method when !name.StartsWith('_'):
                            shape.Append("; ").Append(FletPlatformFile.SignatureOf(method, text));
                            break;
                        case VariableDeclarationSyntax { IsPrivate: false } field:
                            shape.Append("; ").Append(FletPlatformFile.SignatureOf(field, text));
                            break;
                        case ConstructorDeclarationSyntax constructor:
                            shape.Append("; init(").Append(string.Join(", ", constructor.Parameters.Select(parameter =>
                                FletPlatformFile.Normalize(text.GetText(parameter.Span))))).Append(')');
                            break;
                    }
                }
                return shape.ToString();
            }
            default:
                // Records, enums, interfaces, newtypes and event contracts: their whole declaration.
                return FletPlatformFile.Normalize(text.GetText(declaration.Span));
        }
    }

    // ---- Native modules ----------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the native module <paramref name="info"/> exists in the current platform's program (§15.4.7); when it does
    /// not, a use of it is FLET4123.
    /// </summary>
    public bool IsAvailable(FletModuleInfo info, string? alias = null)
    {
        FletPlatformSet available = info.AvailableOn;
        if (available.Contains(Platform))
            return true;
        FletPlatformSet where = available.Intersect(Targeted).IsEmpty ? available : available.Intersect(Targeted);
        // A use names the module by its alias, or by its name's first or last segment (std.process → process).
        foreach (string name in new[] { info.Name, info.Name.Split('.')[0], info.Name.Split('.')[^1], alias ?? info.Name })
            _absentModules[name] = where;
        return false;
    }

    // ---- Uses of what selection removed ------------------------------------------------------------------------

    private static readonly HashSet<string> UndefinedCodes = new(StringComparer.Ordinal)
    {
        "FLET1202", // undefined name
        "FLET1204", // undefined function
        "FLET1214", // unknown type
        "FLET1215", // undefined native member (BytecodeCompiler.ReportUndefinedNative)
        "FLET1209"  // unknown module member
    };

    /// <summary>
    /// The current pass's diagnostics with every use of what selection removed turned into FLET4123, and every use of
    /// an abstract function with no implementation here (already FLET4122) dropped.
    /// </summary>
    public IEnumerable<Diagnostic> MapUses(IEnumerable<Diagnostic> diagnostics, Func<string, SourceText?> textOf)
    {
        List<Diagnostic> mapped = MapUsesCore(diagnostics, textOf).ToList();
        // What follows a use of an absent declaration on its line — a member of the type it would have had, an
        // argument count — is its consequence, not another fault: the line has one diagnostic in this program.
        HashSet<(string File, int Line)> absentLines = new(mapped
            .Where(diagnostic => diagnostic.Code == "FLET4123")
            .Select(diagnostic => (diagnostic.FilePath, diagnostic.Position.Line)));
        Dictionary<(string, int), int> firstColumn = mapped
            .Where(diagnostic => diagnostic.Code == "FLET4123")
            .GroupBy(diagnostic => (diagnostic.FilePath, diagnostic.Position.Line))
            .ToDictionary(group => group.Key, group => group.Min(diagnostic => diagnostic.Position.Column));
        return mapped.Where(diagnostic =>
            diagnostic.Code == "FLET4123" || diagnostic.Severity != FletDiagnosticSeverity.Error ||
            !absentLines.Contains((diagnostic.FilePath, diagnostic.Position.Line)) ||
            diagnostic.Position.Column < firstColumn[(diagnostic.FilePath, diagnostic.Position.Line)]);
    }

    private IEnumerable<Diagnostic> MapUsesCore(IEnumerable<Diagnostic> diagnostics, Func<string, SourceText?> textOf)
    {
        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (!UndefinedCodes.Contains(diagnostic.Code) || textOf(diagnostic.FilePath) is not { } text)
            {
                yield return diagnostic;
                continue;
            }
            string name = NameAt(text, diagnostic.Span);
            if (_missing.Contains(name))
                continue;
            if (_removed.FirstOrDefault(removed => removed.Name == name) is { } declaration)
            {
                yield return diagnostic with
                {
                    Code = "FLET4123",
                    Message = $"'{name}' is not available here: it is declared for {Describe(declaration.AvailableOn)} " +
                              $"({Path.GetFileName(declaration.FilePath)}:{declaration.Position.Line}). " +
                              "Reach it through an abstract function, a per-platform file or a 'when platform' arm."
                };
                continue;
            }
            if (_absentModules.TryGetValue(name, out FletPlatformSet available))
            {
                yield return diagnostic with
                {
                    Code = "FLET4123",
                    Message = $"Module '{name}' is not available here: it exists on {Describe(available)}. Use it " +
                              "from a 'when platform' arm, a per-platform file or an abstract function's variant."
                };
                continue;
            }
            yield return diagnostic;
        }
    }

    private static string Describe(FletPlatformSet set) => set.IsEmpty ? "no targeted platform" : set.ToString();

    /// <summary>The name a diagnostic points at: the identifier starting at its span.</summary>
    private static string NameAt(SourceText text, TextSpan span)
    {
        string source = text.ToString();
        int start = Math.Clamp(span.Start, 0, source.Length);
        int end = start;
        while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] == '_'))
            end++;
        return source[start..end];
    }
}
