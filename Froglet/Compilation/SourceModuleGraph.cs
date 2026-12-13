using System.Text;
using Froglet.Diagnostics;
using Froglet.Compilation.Platforms;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed class SourceModuleGraph
{
    public SourceModuleGraph(
        SourceModule entry,
        IReadOnlyList<SourceModule> modules,
        IReadOnlyList<SourceText> sources,
        bool enforceAutoIncludes,
        FletFeatureRegistry features,
        IReadOnlyList<FletProviderModuleInfo>? providerModules = null,
        FletProjectSettings? projectSettings = null)
    {
        ProjectSettings = projectSettings ?? FletProjectSettings.ForEmbeddedSource();
        Entry = entry;
        Modules = modules;
        Sources = sources;
        EnforceAutoIncludes = enforceAutoIncludes;
        Features = features;
        ProviderModules = providerModules ?? Array.Empty<FletProviderModuleInfo>();
    }

    /// <summary>The project settings this graph was resolved under, for project-level opt-ins.</summary>
    public FletProjectSettings ProjectSettings { get; }

    /// <summary>Provider-backed modules (constant and generated) the graph depends on.</summary>
    public IReadOnlyList<FletProviderModuleInfo> ProviderModules { get; }

    public SourceModule Entry { get; }

    public IReadOnlyList<SourceModule> Modules { get; }

    public IReadOnlyList<SourceText> Sources { get; }

    public bool EnforceAutoIncludes { get; }

    public FletFeatureRegistry Features { get; }
}

internal sealed class SourceModule
{
    public SourceModule(SyntaxTree syntaxTree, int sourceIndex, bool isEntry, FletInstalledPackage? package = null)
    {
        SyntaxTree = syntaxTree;
        ValidationSyntaxTree = syntaxTree;
        SourceIndex = sourceIndex;
        IsEntry = isEntry;
        Package = package;
    }

    /// <summary>The installed library package this module belongs to; null for the project's own modules.</summary>
    public FletInstalledPackage? Package { get; }

    /// <summary>
    /// The name a generated module is included by (<c>std.system</c>, <c>std.platform</c>…), its text written by the
    /// compiler or a provider; null for a module someone wrote.
    /// </summary>
    public string? GeneratedName { get; set; }

    public SyntaxTree SyntaxTree { get; }
    /// <summary>Source syntax before extension lowering and appended compiler-generated declarations.</summary>
    public SyntaxTree ValidationSyntaxTree { get; set; }

    public int SourceIndex { get; }

    public bool IsEntry { get; }

    public Dictionary<string, StatementSyntax> Exports { get; } = new(StringComparer.Ordinal);

    public List<ResolvedModuleImport> Imports { get; } = [];

    public HashSet<string> ModuleAliases { get; } = new(StringComparer.Ordinal);

    public HashSet<string> ExcludedAutoIncludes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, FletFeatureManifest> ActiveFeatures { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Constants by the name the module reads them under: constant modules included by string path, by alias; a
    /// source module's exported constants, by its alias (<see cref="ConstantModuleBinding.IsSourceModuleAlias"/>) or,
    /// included or imported without one, each by its own name, and the module's own constants by theirs.
    /// </summary>
    public Dictionary<string, ConstantModuleBinding> ConstantModules { get; } = new(StringComparer.Ordinal);

    /// <summary>The aliases of style modules (a .moss file): <c>alias.name</c> reads a style that needs no argument.</summary>
    public HashSet<string> StyleAliases { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The constants this imported module exports (<c>export const NAME: Type = literal;</c>), by name. They are not
    /// in <see cref="Exports"/>: each use is the literal itself, not a reference to a declaration.
    /// </summary>
    public Dictionary<string, FletConstantExport> ConstantExports { get; } = new(StringComparer.Ordinal);

    public string? Reader { get; set; }

    /// <summary>
    /// The names among <see cref="Exports"/> and <see cref="ConstantExports"/> declared <c>internal</c>: exported to
    /// the modules of the same package only (<see cref="SourceModuleGraphBuilder.SamePackage"/>).
    /// </summary>
    public HashSet<string> InternalExports { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Constants bound to a name: a constant module bound to an alias by <c>include "file.ext" as alias</c>, the exported
/// constants of a source module bound to its alias, or one exported constant bound to its own name.
/// </summary>
internal sealed class ConstantModuleBinding
{
    public ConstantModuleBinding(string alias, FletConstantModule module, string filePath, TextSpan includeSpan)
        : this(alias, module, filePath, includeSpan, isSourceModuleAlias: false)
    {
    }

    private ConstantModuleBinding(
        string alias, FletConstantModule module, string filePath, TextSpan includeSpan, bool isSourceModuleAlias,
        FletConstantExport? root = null)
    {
        Alias = alias;
        Module = module;
        FilePath = filePath;
        IncludeSpan = includeSpan;
        IsSourceModuleAlias = isSourceModuleAlias;
        Root = root ?? new FletConstantExport(
            alias,
            module.Exports.Count == 0 ? FletConstantValue.FromMap([]) : null,
            module.TypeName,
            includeSpan,
            module.Exports);
    }

    /// <summary>The exported constants of a source module included as <paramref name="alias"/>.</summary>
    public static ConstantModuleBinding ForSourceModule(
        string alias, IEnumerable<FletConstantExport> constants, string filePath, TextSpan includeSpan) =>
        new(alias, new FletConstantModule(constants), filePath, includeSpan, isSourceModuleAlias: true);

    /// <summary>One exported constant, read by its own name.</summary>
    public static ConstantModuleBinding ForConstant(FletConstantExport constant, string filePath) =>
        new(constant.Name, new FletConstantModule([constant]), filePath, constant.Span, isSourceModuleAlias: false,
            root: constant);

    public string Alias { get; }

    public FletConstantModule Module { get; }

    public string FilePath { get; }

    public TextSpan IncludeSpan { get; }

    /// <summary>
    /// Whether the alias names a source module, whose constants are only some of its members: the alias alone is no
    /// value, and a member that is not a constant (a function) is resolved as the module's.
    /// </summary>
    public bool IsSourceModuleAlias { get; }

    /// <summary>The module itself as an export whose members are the module exports.</summary>
    public FletConstantExport Root { get; }
}

internal sealed record ResolvedModuleImport(
    TextSpan Span,
    string LocalName,
    SourceModule? SourceModule,
    string? SourceSymbolName,
    NativeFunctionDescriptor? NativeFunction,
    NativeEventDescriptor? NativeEvent,
    bool IsAutomatic);

internal sealed class SourceModuleGraphResult(
    SourceModuleGraph? graph,
    IReadOnlyList<Diagnostic> diagnostics,
    IReadOnlyList<FletProviderModuleInfo>? providerModules = null)
{
    public SourceModuleGraph? Graph { get; } = graph;

    /// <summary>Provider modules read before the graph failed, so tools can still watch their inputs.</summary>
    public IReadOnlyList<FletProviderModuleInfo> ProviderModules { get; } =
        providerModules ?? graph?.ProviderModules ?? Array.Empty<FletProviderModuleInfo>();

    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;

    public bool IsSuccess => Graph is not null && Diagnostics.Count == 0;

    /// <summary>
    /// The source maps of the modules a provider wrote with one (a language workbench's lowering), by the path the
    /// module is compiled under: its diagnostics belong in the file the user wrote.
    /// </summary>
    public IReadOnlyDictionary<string, FletSourceMap> SourceMaps { get; init; } =
        new Dictionary<string, FletSourceMap>(StringComparer.Ordinal);
}

internal sealed partial class SourceModuleGraphBuilder
{
    private readonly Dictionary<string, FletSourceMap> _sourceMaps = new(StringComparer.Ordinal);
    private readonly FletHost _host;
    private readonly FletProjectSettings _projectSettings;
    private readonly string? _sourceRoot;
    private readonly DiagnosticBag _diagnostics = new();
    private readonly Dictionary<string, SourceModule> _modulesByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VisitState> _visitStates = new(StringComparer.Ordinal);
    private readonly List<SourceModule> _dependencyOrder = [];
    private readonly List<SourceText> _sources = [];
    private readonly Dictionary<string, FletFeatureManifest> _activeFeatures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FletConstantModule?> _constantModulesByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (SourceModule Module, bool IsStyle)> _providerSourceModules = new(StringComparer.Ordinal);
    private readonly List<FletProviderModuleInfo> _providerModules = [];
    private readonly HashSet<string> _validatedPackages = new(StringComparer.Ordinal);
    private readonly HashSet<SourceModule> _generatedModules = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SourceModule, string> _generatedModuleNames = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, FletInstalledPackage> _languagePackages = new(StringComparer.Ordinal);

    private readonly FletExtensionPipeline? _extensions;
    private readonly FletPlatformSelection? _platforms;
    private readonly Dictionary<string, SyntaxTree> _validationTrees = new(StringComparer.Ordinal);
    private bool _captureValidationSyntax;

    private SourceModuleGraphBuilder(
        SyntaxTree entryTree,
        FletHost host,
        FletProjectSettings projectSettings,
        FletExtensionPipeline? extensions,
        FletPlatformSelection? platforms)
    {
        _host = host;
        _projectSettings = projectSettings;
        _extensions = extensions;
        if (extensions is not null)
            _sourceMaps = extensions.Modules.Maps;
        _platforms = platforms;
        string entryPath = entryTree.Text.FilePath;
        // Dotted paths resolve from the manifest's sources folder when it names one (FROGLET_SPEC.md §15.1.3), so a
        // test beside the sources imports them as the entry does; else from the entry's folder.
        if (projectSettings.Manifest?.FullPathOf(projectSettings.Manifest.SourcesFolder) is { } sources)
            _sourceRoot = sources;
        else if (!IsMemoryPath(entryPath))
            _sourceRoot = Path.GetDirectoryName(Path.GetFullPath(entryPath));

        _sources.Add(entryTree.Text);
    }

    public static SourceModuleGraphResult Build(
        SyntaxTree entryTree,
        FletHost host,
        FletProjectSettings projectSettings,
        FletExtensionPipeline? extensions = null,
        FletPlatformSelection? platforms = null,
        SyntaxTree? validationEntryTree = null)
    {
        SourceModuleGraphBuilder builder = new(entryTree, host, projectSettings, extensions, platforms);
        builder._captureValidationSyntax = validationEntryTree is not null;
        if (validationEntryTree is not null)
            builder._validationTrees[entryTree.Text.FilePath] = validationEntryTree;
        builder.ValidateAutoIncludes();
        builder.ValidateFeatureAuthorizations();
        if (builder._diagnostics.Count > 0)
            return new SourceModuleGraphResult(null, builder._diagnostics.ToArray()) { SourceMaps = builder._sourceMaps };

        SourceModule entry = builder.LoadEntry(entryTree);
        if (builder._diagnostics.Count > 0)
            return new SourceModuleGraphResult(null, builder._diagnostics.ToArray(), builder._providerModules) { SourceMaps = builder._sourceMaps };

        builder.CheckCapabilities();
        builder.CheckForbidden();
        if (builder._diagnostics.Count > 0)
            return new SourceModuleGraphResult(null, builder._diagnostics.ToArray(), builder._providerModules) { SourceMaps = builder._sourceMaps };

        SourceModuleGraph graph = new(
            entry,
            builder._dependencyOrder,
            builder._sources,
            projectSettings.EnforceAutoIncludes,
            new FletFeatureRegistry(builder._activeFeatures.Values),
            builder._providerModules,
            projectSettings);
        return new SourceModuleGraphResult(graph, Array.Empty<Diagnostic>()) { SourceMaps = builder._sourceMaps };
    }

    private SourceModule LoadEntry(SyntaxTree entryTree)
    {
        string key = CanonicalKey(entryTree.Text.FilePath);
        SourceModule entry = CreateModule(entryTree, isEntry: true);
        _modulesByPath.Add(key, entry);
        VisitModule(entry, key);
        return entry;
    }

    private SourceModule CreateModule(SyntaxTree syntaxTree, bool isEntry, FletInstalledPackage? package = null)
    {
        int sourceIndex = isEntry ? 0 : _sources.Count;
        if (!isEntry)
            _sources.Add(syntaxTree.Text);

        SourceModule module = new(syntaxTree, sourceIndex, isEntry, package);
        if (_validationTrees.TryGetValue(syntaxTree.Text.FilePath, out SyntaxTree? validationTree))
            module.ValidationSyntaxTree = validationTree;
        if (package is not null)
            ValidatePackageAutoIncludes(module, package);
        ScanDeclarations(module);
        return module;
    }

    private void ScanDeclarations(SourceModule module)
    {
        foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
        {
            if (statement is ExportDeclarationSyntax { Declaration: ExternHandleDeclarationSyntax })
            {
                // An exported handle is exported by the class its glue declares (FletExternGlueSynthesis).
                continue;
            }

            if (statement is ExportDeclarationSyntax export)
            {
                string? exportName = export.Declaration switch
                {
                    FunctionDeclarationSyntax function => function.Identifier.Text,
                    EventContractDeclarationSyntax eventContract => eventContract.Identifier.Text,
                    ClassDeclarationSyntax classDeclaration => classDeclaration.Identifier.Text,
                    InterfaceDeclarationSyntax interfaceDeclaration => interfaceDeclaration.Identifier.Text,
                    RecordDeclarationSyntax recordDeclaration => recordDeclaration.Identifier.Text,
                    NewtypeDeclarationSyntax newtypeDeclaration => newtypeDeclaration.Identifier.Text,
                    EnumDeclarationSyntax enumDeclaration => enumDeclaration.Identifier.Text,
                    // An exported extern constant is imported as a literal (BytecodeCompiler.ExternBlocks).
                    ExternConstantDeclarationSyntax externConstant => externConstant.Identifier.Text,
                    _ => null
                };
                if (exportName is not null)
                {
                    // Several exported functions of one name are an overload set; the compiler checks they are
                    // disjoint. The first stands for the name here.
                    bool overload = export.Declaration is FunctionDeclarationSyntax &&
                        module.Exports.TryGetValue(exportName, out StatementSyntax? exported) &&
                        exported is FunctionDeclarationSyntax;
                    if (module.ConstantExports.ContainsKey(exportName) ||
                        !overload && !module.Exports.TryAdd(exportName, export.Declaration))
                    {
                        Report(
                            "FLET1304",
                            $"Export '{exportName}' is already declared.",
                            module,
                            export.Declaration.Span);
                    }
                    else if (export.IsInternal)
                    {
                        module.InternalExports.Add(exportName);
                    }
                    continue;
                }

                if (module.IsEntry && export.Declaration is VariableDeclarationSyntax)
                {
                    continue;
                }

                // `export const NAME: Type = literal;` in an imported module is a compile-time constant: each use
                // is the literal itself (FROGLET_SPEC.md §15, "Exported constants").
                if (export.Declaration is VariableDeclarationSyntax variable &&
                    TryReadExportedConstant(variable, out FletConstantExport? constant))
                {
                    if (module.Exports.ContainsKey(constant!.Name) || module.ConstantExports.ContainsKey(constant.Name))
                    {
                        Report("FLET1304", $"Export '{constant.Name}' is already declared.", module, variable.Span);
                        continue;
                    }
                    module.ConstantExports.Add(constant.Name, constant);
                    if (export.IsInternal)
                        module.InternalExports.Add(constant.Name);
                    // The module's own code reads it by its name, as an includer without an alias does.
                    module.ConstantModules[constant.Name] =
                        ConstantModuleBinding.ForConstant(constant, module.SyntaxTree.Text.FilePath);
                    continue;
                }

                Report(
                    "FLET1305",
                    "Only functions, event contracts, classes, structs, records, enums, newtypes, interfaces, and " +
                    "constants (`export const NAME: Type = literal;`, an Int, Float, String or Bool literal) can be " +
                    "exported between source modules; variables can be exported from the entry module for C# interop.",
                    module,
                    export.Span);
                continue;
            }

            if (!module.IsEntry &&
                statement is not ImportDeclarationSyntax and
                not IncludeDeclarationSyntax and
                not InteropDirectiveSyntax and
                not ForeignImportDeclarationSyntax and
                not UseDeclarationSyntax and
                not ExcludeDeclarationSyntax and
                not FunctionDeclarationSyntax and
                not EventContractDeclarationSyntax and
                not ClassDeclarationSyntax and
                not InterfaceDeclarationSyntax and
                not RecordDeclarationSyntax and
                not NewtypeDeclarationSyntax and
                not EnumDeclarationSyntax and
                not ExternHandleDeclarationSyntax and
                not ExternConstantDeclarationSyntax and
                not VariableDeclarationSyntax { IsReference: false })
            {
                string message = statement is EventDeclarationSyntax
                    ? "Event declarations are only allowed in the entry module."
                    : "Imported modules cannot execute top-level statements yet (their own variables excepted).";
                Report("FLET1307", message, module, statement.Span);
            }
        }
    }

    /// <summary>
    /// An exported constant of an imported module: <c>const</c>, a type of <c>Int</c>, <c>Float</c>, <c>String</c> or
    /// <c>Bool</c> (written, or the literal's own), and a literal of that type, a number possibly negated. An Int
    /// literal is a Float constant's exact value when the Float can hold it, as <c>Float x = 3;</c> converts it.
    /// </summary>
    private static bool TryReadExportedConstant(VariableDeclarationSyntax variable, out FletConstantExport? constant)
    {
        constant = null;
        if (variable.Keyword?.Kind != SyntaxKind.ConstKeyword || variable.IsReference || variable.IsStatic ||
            variable.IsPrivate || variable.IsReadonly)
            return false;

        object? literal = variable.Initializer switch
        {
            LiteralExpressionSyntax { Value: long or double or string or bool } written => written.Value,
            UnaryExpressionSyntax
            {
                OperatorToken.Kind: SyntaxKind.MinusToken,
                Operand: LiteralExpressionSyntax { Value: long or double } operand
            } => operand.Value switch
            {
                long integer when integer != long.MinValue => -integer,
                double number => -number,
                _ => null
            },
            _ => null
        };
        if (literal is null)
            return false;

        string? declared = null;
        if (variable.Type is { } type)
        {
            if (type.TypeArguments.Count != 0 || type.QuestionToken is not null || type.PathSegments.Count != 1)
                return false;
            declared = type.NameToken.Text;
        }

        FletConstantValue? value = (declared ?? Semantics.TypeAnalysisFacts.InferLiteralType(literal), literal) switch
        {
            (FletTypeFacts.Int, long integer) => FletConstantValue.FromInteger(integer),
            (FletTypeFacts.Float, double number) => FletConstantValue.FromFloat(number),
            (FletTypeFacts.Float, long integer) => FletConstantValue.FromFloat(integer),
            (FletTypeFacts.String, string text) => FletConstantValue.FromString(text),
            (FletTypeFacts.Bool, bool flag) => FletConstantValue.FromBoolean(flag),
            _ => null
        };
        if (value is null)
            return false;

        constant = new FletConstantExport(variable.Identifier.Text, value, value.InferTypeName(), variable.Span);
        return true;
    }

    private void VisitModule(SourceModule module, string key)
    {
        _visitStates[key] = VisitState.Visiting;
        HashSet<string> importedNames = new(StringComparer.Ordinal);

        foreach (ExcludeDeclarationSyntax exclude in
                 module.SyntaxTree.Root.Statements.OfType<ExcludeDeclarationSyntax>())
        {
            module.ExcludedAutoIncludes.Add(_host.CanonicalModuleName(exclude.ModuleQualifiedName));
        }

        foreach (ImportDeclarationSyntax import in module.SyntaxTree.Root.Statements.OfType<ImportDeclarationSyntax>())
            ResolveImport(module, import, importedNames);

        foreach (IncludeDeclarationSyntax include in
                 module.SyntaxTree.Root.Statements.OfType<IncludeDeclarationSyntax>())
        {
            ResolveInclude(module, include, importedNames);
        }

        ResolveForeignImports(module, importedNames);
        ResolveAutoIncludes(module, importedNames);
        ResolveFeatures(module);

        _visitStates[key] = VisitState.Visited;
        _dependencyOrder.Add(module);
    }

    private void ResolveImport(
        SourceModule module,
        ImportDeclarationSyntax import,
        HashSet<string> importedNames)
    {
        if (!import.IsGrouped && !import.IsWildcard && import.PathSegments.Count < 2)
        {
            Report(
                "FLET1301",
                "An import must contain a module path and a symbol.",
                module,
                import.Span);
            return;
        }

        if (!CheckSubstitution(module, import.PathSegments, import.ModuleQualifiedName, import.Span,
                import.IsWildcard ? null : GetRequestedSymbols(import)))
            return;

        if (TryResolveNativeImport(module, import, importedNames))
            return;

        string[] moduleSegments = import.IsGrouped || import.IsWildcard
            ? import.PathSegments.Select(segment => segment.Text).ToArray()
            : import.PathSegments.Take(import.PathSegments.Count - 1).Select(segment => segment.Text).ToArray();
        string moduleName = string.Join('.', moduleSegments);
        SourceModule? target = LoadForeignBridge(module, moduleName, import.Span, out bool bridgeRefused);
        if (bridgeRefused)
            return;
        if (target is not null)
        {
            // A language's bridge (froglet.python), loaded above.
        }
        else if (IsBuiltInSourceModule(moduleName))
        {
            target = LoadBuiltInModule(moduleName, module, import.Span);
        }
        else if (_host.GeneratedModuleProviders.TryGetValue(moduleName, out IFletGeneratedModuleProvider? generator))
        {
            target = LoadGeneratedModule(generator, module, import.Span);
        }
        else
        {
            if (_sourceRoot is null)
            {
                Report(
                    "FLET1301",
                    "Source imports require an entry file path.",
                    module,
                    import.Span);
                return;
            }

            if (!TryLocateModule(module, moduleSegments, import.Span, out string modulePath,
                    out FletInstalledPackage? owner, PathSpan(import.PathSegments, moduleSegments.Length)))
                return;
            target = LoadImportedModule(modulePath, module, import, owner);
        }
        if (target is null)
            return;

        bool samePackage = SamePackage(module, target);
        IEnumerable<string> symbols = import.IsWildcard
            ? target.Exports.Keys.Where(name => !FletFormVariants.IsPicker(name)).Concat(target.ConstantExports.Keys)
                .Where(name => samePackage || !target.InternalExports.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
            : GetRequestedSymbols(import);
        foreach (string symbolName in symbols)
        {
            if (!samePackage && target.InternalExports.Contains(symbolName))
            {
                ReportInternal(module, target, moduleName, symbolName, import.Span);
                continue;
            }

            if (target.ConstantExports.TryGetValue(symbolName, out FletConstantExport? constant))
            {
                AddConstantImport(module, import.Span, constant, target, importedNames);
                continue;
            }

            if (!target.Exports.ContainsKey(symbolName))
            {
                // A declaration this program's selection removed (§15.4.3, §15.4.16): importing it is no error, a use
                // of it is FLET4123.
                if (_platforms is not null && _platforms.WasRemoved(symbolName, target.SyntaxTree.Text.FilePath))
                    continue;
                Report(
                    "FLET1306",
                    $"Module '{moduleName}' does not export '{symbolName}'.",
                    module,
                    import.Span);
                continue;
            }

            // (A function with variants by the device's form: the importer is given the one that picks.)
            AddResolvedImport(
                module,
                import.Span,
                symbolName,
                target,
                FletFormVariants.ImportedName(target, symbolName),
                null,
                null,
                importedNames,
                isAutomatic: false);
        }
    }

    private void ResolveInclude(
        SourceModule module,
        IncludeDeclarationSyntax include,
        HashSet<string> importedNames)
    {
        string moduleName = include.ModuleQualifiedName;
        string? alias = include.Alias?.Text;
        if (alias is not null && !ReserveModuleAlias(module, include.Span, alias, importedNames))
            return;

        if (!include.IsPathInclude)
        {
            FletProjectManifest? project = module.Package?.Manifest ?? _projectSettings.Manifest;
            try
            {
                if (FletModularity.DatasetPath(project, moduleName) is { } data)
                {
                    SourceModule? dataset = LoadIncludedModule(data, module, include, module.Package, project);
                    if (dataset is not null)
                        AddSourceModuleExports(module, include.Span, alias, dataset, importedNames);
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                Report("FLET1763", ex.Message, module, include.Span);
                return;
            }
        }

        if (include.IsPathInclude)
        {
            ResolvePathInclude(module, include, alias, importedNames);
            return;
        }

        if (!CheckSubstitution(module, include.PathSegments, moduleName, include.Span, null))
            return;

        if (_host.TryGetModuleInfo(moduleName, out FletModuleInfo? nativeInfo))
        {
            // A module absent on the platform being checked is no error by itself; a use of it is (FLET4123, §15.4.7).
            if (_platforms is not null && !_platforms.IsAvailable(nativeInfo!, alias))
                return;
            foreach (NativeFunctionDescriptor function in _host.GetFunctionsForModule(moduleName)
                         .OrderBy(function => function.Name, StringComparer.Ordinal))
            {
                AddIncludedImport(
                    module,
                    include.Span,
                    alias,
                    function.Name,
                    null,
                    null,
                    function,
                    null,
                    importedNames);
            }

            foreach (NativeEventDescriptor nativeEvent in _host.GetEventsForModule(moduleName))
            {
                AddIncludedImport(
                    module,
                    include.Span,
                    alias,
                    nativeEvent.Name,
                    null,
                    null,
                    null,
                    nativeEvent,
                    importedNames);
            }
            return;
        }

        SourceModule? target = LoadForeignBridge(module, moduleName, include.Span, out bool bridgeRefused);
        if (bridgeRefused)
            return;
        if (target is not null)
        {
            // A language's bridge (froglet.python), loaded above.
        }
        else if (IsBuiltInSourceModule(moduleName))
        {
            target = LoadBuiltInModule(moduleName, module, include.Span);
        }
        else if (_host.GeneratedModuleProviders.TryGetValue(moduleName, out IFletGeneratedModuleProvider? generator))
        {
            target = LoadGeneratedModule(generator, module, include.Span);
        }
        else
        {
            if (_sourceRoot is null)
            {
                Report(
                    "FLET1301",
                    "Source includes require an entry file path.",
                    module,
                    include.Span);
                return;
            }

            string[] includeSegments = include.PathSegments.Select(segment => segment.Text).ToArray();
            if (!TryLocateModule(module, includeSegments, include.Span, out string modulePath,
                    out FletInstalledPackage? owner, PathSpan(include.PathSegments, includeSegments.Length)))
                return;
            target = LoadIncludedModule(modulePath, module, include, owner);
        }
        if (target is null)
            return;

        AddSourceModuleExports(module, include.Span, alias, target, importedNames);
    }

    private void AddSourceModuleExports(
        SourceModule module,
        TextSpan span,
        string? alias,
        SourceModule target,
        HashSet<string> importedNames)
    {
        // An include from another package selects its public declarations: an internal one stays in its package.
        bool samePackage = SamePackage(module, target);
        foreach (string symbolName in target.Exports.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            if (FletFormVariants.IsPicker(symbolName) || !samePackage && target.InternalExports.Contains(symbolName))
                continue;
            AddIncludedImport(
                module,
                span,
                alias,
                symbolName,
                target,
                FletFormVariants.ImportedName(target, symbolName),
                null,
                null,
                importedNames);
        }

        if (target.ConstantExports.Count == 0)
            return;
        if (alias is not null)
        {
            // `alias.NAME` is the constant; the alias's other members are the module's functions and types.
            module.ConstantModules[alias] = ConstantModuleBinding.ForSourceModule(
                alias, target.ConstantExports.Values.Where(constant => samePackage || !target.InternalExports.Contains(constant.Name)),
                target.SyntaxTree.Text.FilePath, span);
            return;
        }
        foreach (FletConstantExport constant in target.ConstantExports.Values
                     .Where(constant => samePackage || !target.InternalExports.Contains(constant.Name))
                     .OrderBy(constant => constant.Name, StringComparer.Ordinal))
            AddConstantImport(module, span, constant, target, importedNames);
    }

    /// <summary>
    /// Whether two modules belong to the same package: both the project's own modules, or both modules of one
    /// installed package. An <c>internal</c> declaration is exported between such modules only.
    /// </summary>
    internal static bool SamePackage(SourceModule importer, SourceModule target) =>
        string.Equals(importer.Package?.Name, target.Package?.Name, StringComparison.Ordinal);

    private void ReportInternal(SourceModule module, SourceModule target, string moduleName, string symbolName, TextSpan span) =>
        Report(
            "FLET1311",
            $"'{symbolName}' of module '{moduleName}' is internal to " +
            (target.Package is { } package ? $"package '{package.Name}'" : "the project") +
            ": only that package's own modules can import it. Use the package's exported API.",
            module,
            span);

    /// <summary>An exported constant read by its own name: imported, or included without an alias.</summary>
    private void AddConstantImport(
        SourceModule module,
        TextSpan span,
        FletConstantExport constant,
        SourceModule target,
        HashSet<string> importedNames)
    {
        if (!importedNames.Add(constant.Name) || module.ConstantModules.ContainsKey(constant.Name))
        {
            Report("FLET1308", $"Import name '{constant.Name}' is already declared.", module, span);
            return;
        }
        module.ConstantModules[constant.Name] =
            ConstantModuleBinding.ForConstant(constant, target.SyntaxTree.Text.FilePath);
    }

    /// <summary>Resolves <c>include "relative/path.ext" [as alias]</c>, relative to the including file.</summary>
    private void ResolvePathInclude(
        SourceModule module,
        IncludeDeclarationSyntax include,
        string? alias,
        HashSet<string> importedNames)
    {
        string relativePath = include.FilePath ?? string.Empty;
        TextSpan pathSpan = include.PathLiteral!.Span;
        string includingPath = module.SyntaxTree.Text.FilePath;
        string? baseDirectory = IsMemoryPath(includingPath)
            ? _sourceRoot
            : Path.GetDirectoryName(Path.GetFullPath(includingPath));
        if (relativePath.Length == 0 || Path.IsPathRooted(relativePath) || relativePath.Contains(':'))
        {
            Report("FLET1190", "An include path must be a non-empty relative file path.", module, pathSpan);
            return;
        }
        if (baseDirectory is null)
        {
            Report("FLET1301", "Source includes require an entry file path.", module, include.Span);
            return;
        }

        string fullPath = Path.GetFullPath(Path.Combine(baseDirectory, relativePath));
        if (module.Package is { } package && !IsInside(package.RootDirectory, fullPath))
        {
            // A package reads its own files only: reaching into the project (its .env, its sources) or into
            // another package would bypass both the capability check and the dependency declarations.
            Report(
                "FLET1738",
                $"Package '{package.Name}' includes \"{relativePath}\", which is outside the package folder; a " +
                "package may only include its own files.",
                module,
                pathSpan);
            return;
        }
        string extension = Path.GetExtension(fullPath);
        // A library's private includes use its own grammar. The consuming project needs only the public API.
        FletProjectManifest? owner = module.Package?.Manifest ?? _projectSettings.Manifest;
        bool external = false;
        if (module.Package is null && (_projectSettings.ProjectDirectory ?? _sourceRoot) is { } root &&
            !IsInside(root, fullPath) && FletProjectManifest.Discover(fullPath).Manifest is { } library)
        {
            owner = library;
            external = true;
        }
        if (include.ReaderName is { } reader)
        {
            if (!FletModularity.DataLanguages.Contains(reader))
            {
                Report("FLET1763", $"Unknown data language '{reader}'. Expected a reader such as interop.yaml.", module, include.Span);
                return;
            }
            try
            {
                string rootDirectory = Path.GetDirectoryName(Path.GetFullPath(owner?.FilePath ?? includingPath))!;
                FletPackageResolver.EnsureNoLinks(rootDirectory, fullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Report("FLET1302", $"Cannot read '{relativePath}'. {ex.Message}", module, pathSpan);
                return;
            }
        }
        if (include.ReaderName is not null || owner?.Modularity.Maps(fullPath) == true ||
            string.Equals(extension, ".flet", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".fletx", StringComparison.OrdinalIgnoreCase))
        {
            SourceModule? target = LoadIncludedModule(fullPath, module, include, module.Package, owner, external);
            if (target is not null)
                AddSourceModuleExports(module, include.Span, alias, target, importedNames);
            return;
        }

        if (!_host.SourceModuleProviders.TryGetValue(extension, out IFletSourceModuleProvider? provider))
        {
            string claimed = _host.SourceModuleProviders.Count == 0
                ? "no extension is claimed by this host"
                : "claimed extensions: " + string.Join(", ", _host.SourceModuleProviders.Keys
                    .Order(StringComparer.OrdinalIgnoreCase));
            Report(
                "FLET1280",
                $"No source module provider handles '{(extension.Length == 0 ? relativePath : extension)}' files " +
                $"({claimed}).",
                module,
                pathSpan);
            return;
        }

        if (alias is null)
        {
            Report(
                "FLET1281",
                $"A constant module needs an alias: include \"{relativePath}\" as name.",
                module,
                include.Span);
            return;
        }

        FletConstantModule? constantModule = LoadConstantModule(provider, fullPath, module, include);
        if (_providerSourceModules.TryGetValue(CanonicalKey(fullPath), out (SourceModule Module, bool IsStyle) sourced))
        {
            // The file is a module of functions and types (a style sheet, a language workbench's lowering): the
            // alias's members are its exports, and its enums are also known under their own names (ItemSize.small
            // beside s.item(size: …)).
            AddSourceModuleExports(module, include.Span, alias, sourced.Module, importedNames);
            foreach ((string name, StatementSyntax declaration) in sourced.Module.Exports.OrderBy(export => export.Key, StringComparer.Ordinal))
            {
                if (declaration is EnumDeclarationSyntax)
                    AddIncludedImport(module, include.Span, null, name, sourced.Module, name, null, null, importedNames);
            }
            if (sourced.IsStyle)
                module.StyleAliases.Add(alias);
            return;
        }
        if (constantModule is null)
            return;

        module.ConstantModules[alias] = new ConstantModuleBinding(alias, constantModule, fullPath, include.Span);
    }

    private FletConstantModule? LoadConstantModule(
        IFletSourceModuleProvider provider,
        string fullPath,
        SourceModule includingModule,
        IncludeDeclarationSyntax include)
    {
        string key = CanonicalKey(fullPath);
        if (_constantModulesByPath.TryGetValue(key, out FletConstantModule? cached))
            return cached;

        string text;
        try
        {
            text = File.ReadAllText(fullPath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report("FLET1302", $"Unable to read included file '{fullPath}'.", includingModule, include.Span);
            _constantModulesByPath[key] = null;
            return null;
        }

        SourceText source = SourceText.From(text, fullPath);
        FletSourceModuleResult result;
        try
        {
            result = provider.Load(new FletSourceModuleRequest(fullPath, text, _projectSettings.ProjectDirectory));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Report(
                "FLET1282",
                $"Source module provider for '{Path.GetExtension(fullPath)}' failed on '{fullPath}': " +
                exception.Message,
                includingModule,
                include.Span);
            _constantModulesByPath[key] = null;
            return null;
        }

        int before = _diagnostics.Count;
        foreach (FletProviderDiagnostic diagnostic in result.Diagnostics)
            FletProviderDiagnosticMapper.Report(diagnostic, source, _diagnostics);

        FletConstantModule? module = result.Module;
        if (module is not null)
            ValidateConstantExports(module.Exports, source, new HashSet<FletConstantExport>());
        if (_diagnostics.Count > before)
            module = null;

        _providerModules.Add(new FletProviderModuleInfo(include.ModuleQualifiedName, fullPath, false, null)
        {
            StyleSheet = result.StyleSheet
        });
        _constantModulesByPath[key] = module;
        if (result.Source is { } generated && _diagnostics.Count == before)
        {
            // Compiled as a module of its own, under the path its source map names (a language workbench puts it
            // beside the language's runtime), else under a name no file has.
            string virtualPath = result.SourceMap?.GeneratedPath ?? "<" + Path.GetFileName(fullPath) + ">";
            if (result.SourceMap is { } map)
                _sourceMaps[virtualPath] = map;
            SyntaxTree tree = ParseModuleTree(generated, virtualPath);
            if (tree.Diagnostics.Count > 0)
            {
                _diagnostics.AddRange(tree.Diagnostics);
                return null;
            }
            // A module lowered by a language belongs to the language's folder: it and its runtime may include only the
            // folder's files, and are held to the grant of the package that ships the language, or to no capability
            // (DESIGN-LANG-WORKBENCH.md §7.2). Only host-generated text without an owner is unrestricted.
            FletInstalledPackage? owner = result.OwnerDirectory is { } ownerDirectory ? LanguagePackage(ownerDirectory) : null;
            SourceModule sourceModule = CreateModule(tree, isEntry: false, owner);
            if (result.SourceMap is null && owner is null)
                _generatedModules.Add(sourceModule);
            _generatedModuleNames[sourceModule] = include.ModuleQualifiedName;
            sourceModule.GeneratedName = include.ModuleQualifiedName;
            string moduleKey = CanonicalKey(virtualPath + "#" + key);
            _modulesByPath[moduleKey] = sourceModule;
            VisitModule(sourceModule, moduleKey);
            _providerSourceModules[key] = (sourceModule, result.IsStyleModule);
        }
        return module;
    }

    private void ValidateConstantExports(
        IReadOnlyList<FletConstantExport> exports,
        SourceText source,
        HashSet<FletConstantExport> visiting)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (FletConstantExport export in exports)
        {
            TextSpan span = TextSpan.FromBounds(
                Math.Clamp(export.Span.Start, 0, source.Length),
                Math.Clamp(export.Span.End, Math.Clamp(export.Span.Start, 0, source.Length), source.Length));
            if (!IsIdentifier(export.Name))
            {
                _diagnostics.Report("FLET1283", $"Export name '{export.Name}' is not a Froglet identifier.", source, span);
                continue;
            }
            if (!names.Add(export.Name))
            {
                _diagnostics.Report("FLET1283", $"Export '{export.Name}' is declared more than once.", source, span);
                continue;
            }
            if (!visiting.Add(export))
            {
                _diagnostics.Report("FLET1283", $"Export '{export.Name}' contains itself.", source, span);
                continue;
            }
            ValidateConstantExports(export.Members, source, visiting);
            visiting.Remove(export);
        }
    }

    /// <summary>std.ui is Froglet the compiler carries: a module wherever the host has std.dom.</summary>
    private bool IsBuiltInSourceModule(string moduleName) =>
        moduleName == StandardLibrary.Ui.StandardUiSource.ModuleName &&
        _host.TryGetModuleInfo(StandardLibrary.Dom.DomApi.ModuleName, out _);

    private SourceModule? LoadBuiltInModule(string moduleName, SourceModule requestingModule, TextSpan requestSpan)
    {
        string virtualPath = StandardLibrary.Ui.StandardUiSource.VirtualPath;
        string key = CanonicalKey(virtualPath);
        if (_modulesByPath.TryGetValue(key, out SourceModule? existing))
            return existing;

        SyntaxTree tree = ParseModuleTree(StandardLibrary.Ui.StandardUiSource.Source, virtualPath);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false);
        _generatedModules.Add(module);
        _generatedModuleNames[module] = moduleName;
        module.GeneratedName = moduleName;
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    private SourceModule? LoadGeneratedModule(
        IFletGeneratedModuleProvider provider,
        SourceModule requestingModule,
        TextSpan requestSpan)
    {
        FletGeneratedModuleContext context = new(
            _projectSettings.ProjectDirectory,
            _sourceRoot,
            _projectSettings.Manifest);
        FletGeneratedModuleInputs inputs;
        FletGeneratedModuleResult result;
        try
        {
            inputs = provider.GetInputs(context);
            result = _host.GeneratedModules.GetOrGenerate(
                provider.ModuleName,
                context.RootDirectory,
                inputs.ContentHash,
                () => provider.Generate(context));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Report(
                "FLET1286",
                $"Generated module provider '{provider.ModuleName}' failed: {exception.Message}",
                requestingModule,
                requestSpan);
            return null;
        }

        string virtualPath = string.IsNullOrWhiteSpace(result.VirtualPath)
            ? $"<generated:{provider.ModuleName}>"
            : result.VirtualPath;
        string key = CanonicalKey(virtualPath);
        if (_modulesByPath.TryGetValue(key, out SourceModule? existing))
        {
            if (_visitStates.TryGetValue(key, out VisitState state) && state == VisitState.Visiting)
                Report("FLET1303", $"Import cycle detected through '{virtualPath}'.", requestingModule, requestSpan);
            return existing;
        }

        if (result.Source is null)
        {
            foreach (FletProviderDiagnostic diagnostic in result.Diagnostics)
            {
                if (diagnostic.FilePath is null)
                    Report(diagnostic.Code, diagnostic.Message, requestingModule, requestSpan);
                else
                    FletProviderDiagnosticMapper.Report(diagnostic, requestingModule.SyntaxTree.Text, _diagnostics);
            }
            return null;
        }

        _providerModules.Add(new FletProviderModuleInfo(provider.ModuleName, virtualPath, true, inputs));
        SyntaxTree tree = ParseModuleTree(result.Source, virtualPath);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false);
        _generatedModules.Add(module);
        _generatedModuleNames[module] = provider.ModuleName;
        module.GeneratedName = provider.ModuleName;
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    // ───────────────────────────── capabilities ─────────────────────────────

    /// <summary>
    /// Holds every library package's code (and the project's own, when its manifest declares <c>capabilities</c>
    /// or it is compiled as a package) to its capabilities: what it reaches through <c>include</c>, <c>import</c>,
    /// its manifest's <c>include</c> lines and <c>extern</c>. Froglet has no reflection, eval or dynamic import, so
    /// these declarations are everything a module can reach. Host code it imports — generated modules — counts
    /// with everything that code reaches. Another package's API is that package's own business: its code is held
    /// to its own grant. FLET1736.
    /// </summary>
    private void CheckCapabilities()
    {
        Dictionary<SourceModule, IReadOnlySet<string>> footprints = new(ReferenceEqualityComparer.Instance);
        foreach (SourceModule module in _dependencyOrder)
        {
            IReadOnlyList<string>? allowed = AllowedCapabilities(module);
            if (allowed is null)
                continue;

            HashSet<string> reported = new(StringComparer.Ordinal);
            foreach (ResolvedModuleImport import in module.Imports)
            {
                string? nativeModule = import.NativeFunction?.ModuleName ?? import.NativeEvent?.ModuleName;
                if (nativeModule is not null)
                {
                    string? capability = CapabilityOf(nativeModule);
                    if (capability is not null && !allowed.Contains(capability, StringComparer.Ordinal) &&
                        reported.Add(capability + "|" + nativeModule))
                    {
                        // The manifest line is quoted as written: 'include http' reaches module 'std.http'.
                        string written = AutoIncludesOf(module).FirstOrDefault(include =>
                            _host.CanonicalModuleName(include) == nativeModule) ?? nativeModule;
                        string what = import.IsAutomatic
                            ? $"module '{nativeModule}' (the 'include {written}' line of its manifest)"
                            : $"module '{nativeModule}'";
                        ReportCapability(module, capability, what, import.Span);
                    }
                    continue;
                }

                if (import.SourceModule is not { } target || AllowedCapabilities(target) is not null)
                    continue;
                foreach (string capability in Footprint(target, footprints, []))
                {
                    if (!allowed.Contains(capability, StringComparer.Ordinal) &&
                        reported.Add(capability + "|" + DisplayName(target)))
                    {
                        ReportCapability(module, capability, $"module '{DisplayName(target)}', which needs it,", import.Span);
                    }
                }
            }

            if (allowed.Contains(FletCapabilities.Ffi, StringComparer.Ordinal))
                continue;
            foreach (FunctionDeclarationSyntax extern_ in TopLevelExterns(module))
            {
                TextSpan span = extern_.ExternHeaderSpan;
                ReportCapability(module, FletCapabilities.Ffi,
                    $"native code (extern \"{extern_.ExternLibraryName}\" fun {extern_.Identifier.Text})", span);
            }
            foreach (ExternHandleDeclarationSyntax handle in TopLevelHandles(module))
            {
                ReportCapability(module, FletCapabilities.Ffi,
                    $"native code (extern \"{handle.LibraryName}\" handle {handle.Identifier.Text})", handle.Span);
            }
        }
    }

    /// <summary>
    /// Holds every module of the build — the project's own, every package's, direct or transitive — to the project's
    /// <c>forbid</c> lines: no host module of a forbidden capability, no forbidden host module, no <c>extern</c> under
    /// <c>forbid ffi</c>, no module of a forbidden package. Host-generated modules are charged where they are imported,
    /// with everything they reach. The installer refuses such packages before they are downloaded; this is the guard
    /// that holds whatever put the code here, on every backend, since every build goes through this graph. FLET1739.
    /// </summary>
    private void CheckForbidden()
    {
        FletProjectForbids forbids = _projectSettings.Manifest?.Forbids ?? FletProjectForbids.None;
        if (forbids.IsEmpty)
            return;

        HashSet<string> reportedPackages = new(StringComparer.Ordinal);
        Dictionary<SourceModule, (IReadOnlySet<string> Capabilities, IReadOnlySet<string> Modules)> reaches =
            new(ReferenceEqualityComparer.Instance);
        foreach (SourceModule module in _dependencyOrder)
        {
            if (_generatedModules.Contains(module))
                continue;
            if (module.Package is { } package && forbids.Package(package.Name) is { } packageForbid)
            {
                if (reportedPackages.Add(package.Name))
                {
                    ReportForbidden(module, packageForbid,
                        $"Package '{package.Name}' {package.Version} is part of this build", new TextSpan(0, 0));
                }
                continue;
            }

            HashSet<string> reported = new(StringComparer.Ordinal);
            foreach (ResolvedModuleImport import in module.Imports)
            {
                string? nativeModule = import.NativeFunction?.ModuleName ?? import.NativeEvent?.ModuleName;
                if (nativeModule is not null)
                {
                    CheckHostModule(module, nativeModule, null, import, forbids, reported);
                    continue;
                }
                if (import.SourceModule is not { } target || !_generatedModules.Contains(target))
                    continue;
                string generated = DisplayName(target);
                if (forbids.Module(generated) is { } generatedForbid && reported.Add("module|" + generated))
                    ReportForbidden(module, generatedForbid, $"{Who(module)} imports module '{generated}'", import.Span);
                (IReadOnlySet<string> capabilities, IReadOnlySet<string> modules) = GeneratedReach(target, reaches, []);
                foreach (string reached in modules.Order(StringComparer.Ordinal))
                    CheckHostModule(module, reached, generated, import, forbids, reported);
                foreach (string capability in FletCapabilities.Normalize(capabilities))
                {
                    if (forbids.Capability(capability) is { } capabilityForbid && reported.Add("capability|" + capability))
                    {
                        ReportForbidden(module, capabilityForbid,
                            $"{Who(module)} imports module '{generated}', which needs the '{capability}' capability " +
                            $"({FletCapabilities.Describe(capability)})", import.Span);
                    }
                }
            }

            if (forbids.Capability(FletCapabilities.Ffi) is not { } ffiForbid)
                continue;
            foreach (FunctionDeclarationSyntax extern_ in TopLevelExterns(module))
            {
                TextSpan span = TextSpan.FromBounds(extern_.ExternKeyword!.Span.Start,
                    extern_.ExternLibrary?.Span.End ?? extern_.ExternKeyword.Span.End);
                ReportForbidden(module, ffiForbid,
                    $"{Who(module)} declares native code (extern \"{extern_.ExternLibraryName}\" fun {extern_.Identifier.Text})",
                    span);
            }
        }
    }

    private void CheckHostModule(SourceModule module, string hostModule, string? through, ResolvedModuleImport import,
        FletProjectForbids forbids, HashSet<string> reported)
    {
        string via = through is null ? "" : $" through module '{through}'";
        string how = import.IsAutomatic && through is null ? " (an 'include' line of its manifest)" : "";
        if (forbids.Module(hostModule) is { } moduleForbid && reported.Add("module|" + hostModule))
            ReportForbidden(module, moduleForbid, $"{Who(module)} reaches module '{hostModule}'{via}{how}", import.Span);
        if (CapabilityOf(hostModule) is { } capability && forbids.Capability(capability) is { } capabilityForbid &&
            reported.Add("capability|" + capability))
        {
            ReportForbidden(module, capabilityForbid,
                $"{Who(module)} reaches module '{hostModule}'{via}{how}, which needs the '{capability}' capability " +
                $"({FletCapabilities.Describe(capability)})", import.Span);
        }
    }

    /// <summary>The host modules and capabilities a host-generated module reaches, through the generated modules it imports.</summary>
    private (IReadOnlySet<string> Capabilities, IReadOnlySet<string> Modules) GeneratedReach(
        SourceModule module,
        Dictionary<SourceModule, (IReadOnlySet<string> Capabilities, IReadOnlySet<string> Modules)> memo,
        HashSet<SourceModule> visiting)
    {
        if (memo.TryGetValue(module, out (IReadOnlySet<string>, IReadOnlySet<string>) known))
            return known;
        HashSet<string> capabilities = new(StringComparer.Ordinal);
        HashSet<string> modules = new(StringComparer.Ordinal);
        if (!visiting.Add(module))
            return (capabilities, modules);
        foreach (ResolvedModuleImport import in module.Imports)
        {
            string? nativeModule = import.NativeFunction?.ModuleName ?? import.NativeEvent?.ModuleName;
            if (nativeModule is not null)
            {
                modules.Add(nativeModule);
                if (CapabilityOf(nativeModule) is { } capability)
                    capabilities.Add(capability);
            }
            else if (import.SourceModule is { } target && _generatedModules.Contains(target))
            {
                modules.Add(DisplayName(target));
                (IReadOnlySet<string> innerCapabilities, IReadOnlySet<string> innerModules) = GeneratedReach(target, memo, visiting);
                capabilities.UnionWith(innerCapabilities);
                modules.UnionWith(innerModules);
            }
        }
        if (TopLevelExterns(module).Any())
            capabilities.Add(FletCapabilities.Ffi);
        visiting.Remove(module);
        memo[module] = (capabilities, modules);
        return (capabilities, modules);
    }

    private static string Who(SourceModule module) =>
        module.Package is { } package ? $"Package '{package.Name}' {package.Version}" : "This project";

    private void ReportForbidden(SourceModule module, FletForbid forbid, string what, TextSpan span)
    {
        string fix = module.Package is { } package
            ? $"remove the dependency that brings '{package.Name}' in ('frog list' shows the chain), or lift the ban by " +
              "editing that line"
            : "remove that code, or lift the ban by editing that line";
        Report(
            "FLET1739",
            $"{what}, but the project forbids it ({forbid.Origin}): {fix}. No command-line option overrides a 'forbid'.",
            module,
            span);
    }

    /// <summary>
    /// What a module may reach, or null when it is unrestricted: the project's own code (unless its manifest
    /// declares <c>capabilities</c>, or the project is compiled as a package) and host-generated code.
    /// </summary>
    private IReadOnlyList<string>? AllowedCapabilities(SourceModule module)
    {
        if (module.Package is { } package)
        {
            return package.Manifest.Package.Capabilities
                .Where(capability => package.GrantedCapabilities.Contains(capability, StringComparer.Ordinal))
                .ToArray();
        }
        if (_generatedModules.Contains(module))
            return null;
        FletProjectManifest? manifest = _projectSettings.Manifest;
        if (manifest is null)
            return null;
        return _projectSettings.HoldProjectToCapabilities || manifest.Package.DeclaresCapabilities
            ? manifest.Package.Capabilities
            : null;
    }

    /// <summary>Everything an unrestricted module reaches, through the unrestricted modules it imports.</summary>
    private IReadOnlySet<string> Footprint(
        SourceModule module,
        Dictionary<SourceModule, IReadOnlySet<string>> memo,
        HashSet<SourceModule> visiting)
    {
        if (memo.TryGetValue(module, out IReadOnlySet<string>? known))
            return known;
        if (!visiting.Add(module))
            return new HashSet<string>(StringComparer.Ordinal);

        HashSet<string> capabilities = new(StringComparer.Ordinal);
        foreach (ResolvedModuleImport import in module.Imports)
        {
            string? nativeModule = import.NativeFunction?.ModuleName ?? import.NativeEvent?.ModuleName;
            if (nativeModule is not null)
            {
                if (CapabilityOf(nativeModule) is { } capability)
                    capabilities.Add(capability);
            }
            else if (import.SourceModule is { } target && AllowedCapabilities(target) is null)
            {
                capabilities.UnionWith(Footprint(target, memo, visiting));
            }
        }
        if (TopLevelExterns(module).Any())
            capabilities.Add(FletCapabilities.Ffi);

        visiting.Remove(module);
        memo[module] = capabilities;
        return capabilities;
    }

    private string? CapabilityOf(string moduleName) =>
        _host.TryGetModuleInfo(moduleName, out FletModuleInfo? info) ? info?.Capability : null;

    private static IEnumerable<FunctionDeclarationSyntax> TopLevelExterns(SourceModule module)
    {
        // Externs exist only at module scope (FLET1854 refuses one in a block), so the top level is all of them —
        // the program's own: the glue of its handles binds the same libraries again (FletExternGlueSynthesis).
        int glue = FletExternGlueSynthesis.GlueStart(module.SyntaxTree);
        foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is FunctionDeclarationSyntax { IsExtern: true } function &&
                (glue < 0 || function.Span.Start < glue))
                yield return function;
        }
    }

    private static IEnumerable<ExternHandleDeclarationSyntax> TopLevelHandles(SourceModule module) =>
        module.SyntaxTree.Root.Statements
            .Select(statement => statement is ExportDeclarationSyntax export ? export.Declaration : statement)
            .OfType<ExternHandleDeclarationSyntax>();

    /// <summary>
    /// The package a language's code belongs to: the installed package whose folder holds the language, or else a
    /// package of the language's folder alone, with no capability and the project's capability-free auto-includes
    /// (<c>include std</c> and the like), so that its runtime reads like the project's code but reaches nothing more.
    /// </summary>
    private FletInstalledPackage LanguagePackage(string languageFolder)
    {
        string folder = Path.GetFullPath(languageFolder);
        foreach (FletInstalledPackage installed in _projectSettings.InstalledPackages.Packages)
        {
            if (IsInside(installed.RootDirectory, folder))
                return installed;
        }
        string key = CanonicalKey(folder);
        if (_languagePackages.TryGetValue(key, out FletInstalledPackage? known))
            return known;
        FletAutoInclude[] includes = _projectSettings.AutoIncludes
            .Where(include => CapabilityOf(include.ModuleName) is null)
            .ToArray();
        FletProjectManifest manifest = new(Path.Combine(folder, "language.json"), includes, [], startup: null);
        FletInstalledPackage package = new("language:" + Path.GetFileName(folder), "0.0.0", folder, [], manifest, []);
        _languagePackages[key] = package;
        return package;
    }

    private string DisplayName(SourceModule module) =>
        _generatedModuleNames.TryGetValue(module, out string? name)
            ? name
            : Path.GetFileNameWithoutExtension(module.SyntaxTree.Text.FilePath);

    private void ReportCapability(SourceModule module, string capability, string what, TextSpan span)
    {
        string need = $"the '{capability}' capability ({FletCapabilities.Describe(capability)})";
        // A forbidden capability is the forbid line's to report (FLET1739), with the line that lifts it.
        if (_projectSettings.Manifest?.Forbids.Capability(capability) is not null)
            return;
        if (module.Package is { } languagePackage && _languagePackages.ContainsValue(languagePackage))
        {
            Report(
                "FLET1736",
                $"The code of the language in '{languagePackage.RootDirectory}' (its runtime, or a hole of the file) " +
                $"reaches {what}, which needs {need}; a language that no installed package ships gets no capability. " +
                "Do that work in a .flet file of the project and hand its result to the language's file.",
                module,
                span);
            return;
        }
        if (module.Package is { } package)
        {
            if (package.Manifest.Package.OptionalCapabilities.Contains(capability, StringComparer.Ordinal))
            {
                Report(
                    "FLET1736",
                    $"Package '{package.Name}' {package.Version} reaches {what}, which needs {need}: the package declares " +
                    $"it optional ('{capability}?') and this project has not granted it, so only the parts of " +
                    $"'{package.Name}' that do without it can be used. Import those parts only, or grant it: " +
                    $"'frog install --allow-capability {capability}'.",
                    module,
                    span);
                return;
            }
            Report(
                "FLET1736",
                $"Package '{package.Name}' {package.Version} reaches {what}, which needs {need}, but the package does " +
                $"not declare it, so it cannot be compiled into this project. Its {FletProjectManifest.DefaultFileName} must list it " +
                $"('capabilities {capability}'); if you did not write '{package.Name}', remove it or report it to its author.",
                module,
                span);
            return;
        }

        FletPackageMetadata metadata = _projectSettings.Manifest!.Package;
        string fix = metadata.DeclaresCapabilities
            ? $"add '{capability}' to its 'capabilities' line"
            : $"add the line 'capabilities {capability}' (a library declares what its code reaches, and its users grant it)";
        string who = metadata.Name is { } name ? $"Package '{name}'" : "This project";
        Report(
            "FLET1736",
            $"{who} reaches {what}, which needs {need}, but its {FletProjectManifest.DefaultFileName} does not declare it; {fix}.",
            module,
            span);
    }

    private static bool IsInside(string root, string path)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
               !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !relative.StartsWith("../", StringComparison.Ordinal);
    }

    private static bool IsIdentifier(string value) =>
        value.Length > 0 &&
        (char.IsLetter(value[0]) || value[0] == '_') &&
        value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');

    private bool ReserveModuleAlias(
        SourceModule module,
        TextSpan span,
        string alias,
        HashSet<string> importedNames)
    {
        if (alias.Length == 0 || !importedNames.Add(alias) || !module.ModuleAliases.Add(alias))
        {
            Report("FLET1308", $"Import name '{alias}' is already declared.", module, span);
            return false;
        }
        return true;
    }

    private void AddIncludedImport(
        SourceModule module,
        TextSpan span,
        string? alias,
        string symbolName,
        SourceModule? sourceModule,
        string? sourceSymbolName,
        NativeFunctionDescriptor? nativeFunction,
        NativeEventDescriptor? nativeEvent,
        HashSet<string> importedNames)
    {
        string localName = alias is null ? symbolName : $"{alias}.{symbolName}";
        if (alias is not null)
        {
            module.Imports.Add(new ResolvedModuleImport(
                span,
                localName,
                sourceModule,
                sourceSymbolName,
                nativeFunction,
                nativeEvent,
                IsAutomatic: false));
            return;
        }

        AddResolvedImport(
            module,
            span,
            localName,
            sourceModule,
            sourceSymbolName,
            nativeFunction,
            nativeEvent,
            importedNames,
            isAutomatic: false);
    }

    private bool TryResolveNativeImport(
        SourceModule module,
        ImportDeclarationSyntax import,
        HashSet<string> importedNames)
    {
        if (!import.IsGrouped && !import.IsWildcard)
        {
            if (!_host.TryResolveFunction(import.QualifiedName, out NativeFunctionDescriptor? function) ||
                function is null)
            {
                return false;
            }

            AddResolvedImport(
                module,
                import.Span,
                import.ImportedName,
                null,
                null,
                function,
                null,
                importedNames,
                isAutomatic: false);
            return true;
        }

        string moduleName = import.ModuleQualifiedName;
        IReadOnlyList<NativeFunctionDescriptor> functions = _host.GetFunctionsForModule(moduleName);
        if (functions.Count == 0)
            return false;

        IEnumerable<string> symbols = import.IsWildcard
            ? functions.Select(function => function.Name).OrderBy(name => name, StringComparer.Ordinal)
            : GetRequestedSymbols(import);
        foreach (string symbolName in symbols)
        {
            NativeFunctionDescriptor? function = functions.FirstOrDefault(candidate => candidate.Name == symbolName);
            if (function is null)
            {
                Report(
                    "FLET1306",
                    $"Native module '{moduleName}' does not export '{symbolName}'.",
                    module,
                    import.Span);
                continue;
            }

            AddResolvedImport(
                module,
                import.Span,
                symbolName,
                null,
                null,
                function,
                null,
                importedNames,
                isAutomatic: false);
        }
        return true;
    }

    private void AddResolvedImport(
        SourceModule module,
        TextSpan span,
        string localName,
        SourceModule? sourceModule,
        string? sourceSymbolName,
        NativeFunctionDescriptor? nativeFunction,
        NativeEventDescriptor? nativeEvent,
        HashSet<string> importedNames,
        bool isAutomatic)
    {
        if (localName.Length == 0 || !importedNames.Add(localName))
        {
            Report("FLET1308", $"Import name '{localName}' is already declared.", module, span);
            return;
        }

        module.Imports.Add(new ResolvedModuleImport(
            span,
            localName,
            sourceModule,
            sourceSymbolName,
            nativeFunction,
            nativeEvent,
            isAutomatic));
    }

    private void ResolveAutoIncludes(SourceModule module, HashSet<string> importedNames)
    {
        HashSet<string> explicitNames = new(importedNames, StringComparer.Ordinal);
        HashSet<string> automaticNames = new(StringComparer.Ordinal);
        foreach (string includeName in AutoIncludesOf(module))
        {
            if (module.ExcludedAutoIncludes.Contains(_host.CanonicalModuleName(includeName)))
                continue;

            IReadOnlyList<NativeFunctionDescriptor> functions = _host.GetFunctionsForModule(includeName);
            foreach (NativeFunctionDescriptor function in functions.OrderBy(
                         function => function.Name,
                         StringComparer.Ordinal))
            {
                if (explicitNames.Contains(function.Name))
                    continue;

                if (!automaticNames.Add(function.Name))
                {
                    Report(
                        "FLET1308",
                        $"Auto-included function name '{function.Name}' is ambiguous.",
                        module,
                        new TextSpan(0, 0));
                    continue;
                }

                AddResolvedImport(
                    module,
                    new TextSpan(0, 0),
                    function.Name,
                    null,
                    null,
                    function,
                    null,
                    importedNames,
                    isAutomatic: true);
            }
        }
    }

    private void ValidateAutoIncludes()
    {
        foreach (FletAutoInclude include in _projectSettings.AutoIncludes)
        {
            if (_host.TryGetModuleInfo(include.ModuleName, out _))
                continue;

            _diagnostics.Report(
                "FLET1504",
                NotProvidedHere(include.ModuleName) is { } bundled
                    ? $"Auto-included native module '{include.ModuleName}' is not registered by the host. {bundled}"
                    : $"Auto-included native module '{include.ModuleName}' is not registered by the host.",
                include.Source,
                include.Span);
        }
    }

    private bool TryGetInstalledManifest(string featureName, out FletFeatureManifest? manifest)
    {
        if (_host.TryGetFeatureManifest(featureName, out manifest))
            return true;
        if (_extensions is not null &&
            _extensions.Packages.TryGetFeature(featureName, out FletResolvedFeature? feature))
        {
            manifest = feature!.Manifest;
            return true;
        }
        manifest = null;
        return false;
    }

    private void ValidateFeatureAuthorizations()
    {
        foreach (FletProjectFeatureAuthorization authorization in _projectSettings.AuthorizedFeatures)
        {
            if (TryGetInstalledManifest(authorization.Name, out _))
                continue;

            _diagnostics.Report(
                "FLET1601",
                $"Feature manifest '{authorization.Name}' is not installed in this host.",
                authorization.Source,
                authorization.Span);
        }
    }

    private void ResolveFeatures(SourceModule module)
    {
        HashSet<string> availableModules = module.SyntaxTree.Root.Statements
            .OfType<IncludeDeclarationSyntax>()
            .Select(include => _host.CanonicalModuleName(include.ModuleQualifiedName))
            .ToHashSet(StringComparer.Ordinal);
        foreach (string includeName in AutoIncludesOf(module))
        {
            if (!module.ExcludedAutoIncludes.Contains(_host.CanonicalModuleName(includeName)))
                availableModules.Add(_host.CanonicalModuleName(includeName));
        }

        foreach (UseDeclarationSyntax use in module.SyntaxTree.Root.Statements.OfType<UseDeclarationSyntax>())
        {
            string featureName = use.FeatureQualifiedName;
            if (module.ActiveFeatures.ContainsKey(featureName))
            {
                Report("FLET1606", $"Feature '{featureName}' is already active in this module.", module, use.Span);
                continue;
            }

            if (!TryGetInstalledManifest(featureName, out FletFeatureManifest? manifest) || manifest is null)
            {
                Report(
                    "FLET1601",
                    $"Feature manifest '{featureName}' is not installed in this host.",
                    module,
                    use.Span);
                continue;
            }

            FletProjectFeatureAuthorization? authorization = _projectSettings.AuthorizedFeatures
                .FirstOrDefault(candidate => string.Equals(candidate.Name, featureName, StringComparison.Ordinal));
            if (!_projectSettings.AuthorizeRegisteredFeatures && authorization is null)
            {
                Report(
                    "FLET1602",
                    $"Feature '{featureName}' is installed but not authorized by {FletProjectManifest.DefaultFileName}.",
                    module,
                    use.Span);
                continue;
            }

            // Running a package's code while compiling is never granted wholesale (FletExtensionPipeline).
            FletFeaturePermission grantedPermissions = _projectSettings.AuthorizeRegisteredFeatures
                ? manifest.Permissions & ~FletFeaturePermission.LoweringCode
                : authorization!.Permissions;
            FletFeaturePermission missingPermissions = manifest.Permissions & ~grantedPermissions;
            if (missingPermissions != FletFeaturePermission.None)
            {
                Report(
                    "FLET1603",
                    $"Feature '{featureName}' requires project permission(s): " +
                    $"{FletFeaturePermissionFacts.Format(missingPermissions)}.",
                    module,
                    use.Span);
                continue;
            }

            string? missingModule = manifest.RequiredModules.FirstOrDefault(
                required => !availableModules.Contains(_host.CanonicalModuleName(required)));
            if (missingModule is not null)
            {
                Report(
                    "FLET1604",
                    $"Feature '{featureName}' requires 'include {missingModule}'.",
                    module,
                    use.Span);
                continue;
            }

            FletFeatureManifest? incompatible = module.ActiveFeatures.Values.FirstOrDefault(active =>
                manifest.IncompatibleFeatures.Contains(active.Name, StringComparer.Ordinal) ||
                active.IncompatibleFeatures.Contains(manifest.Name, StringComparer.Ordinal));
            if (incompatible is not null)
            {
                Report(
                    "FLET1605",
                    $"Feature '{featureName}' is incompatible with active feature '{incompatible.Name}'.",
                    module,
                    use.Span);
                continue;
            }

            module.ActiveFeatures.Add(featureName, manifest);
            _activeFeatures.TryAdd(featureName, manifest);
        }
    }

    private static IEnumerable<string> GetRequestedSymbols(ImportDeclarationSyntax import) =>
        import.IsGrouped
            ? import.ImportedNames.Select(name => name.Text)
            : [import.ImportedName];

    private SourceModule? LoadImportedModule(
        string modulePath,
        SourceModule importingModule,
        ImportDeclarationSyntax import,
        FletInstalledPackage? package)
    {
        string key = CanonicalKey(modulePath);
        if (_modulesByPath.TryGetValue(key, out SourceModule? existing))
        {
            if (_visitStates.TryGetValue(key, out VisitState state) && state == VisitState.Visiting)
                Report("FLET1303", $"Import cycle detected through '{modulePath}'.", importingModule, import.Span);
            return existing;
        }

        string source;
        try
        {
            source = File.ReadAllText(modulePath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report("FLET1302", $"Unable to read imported module '{modulePath}'.", importingModule, import.Span);
            return null;
        }

        SyntaxTree tree = ParseModuleTree(source, modulePath, own: package is null);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false, package);
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    private SyntaxTree ParseModuleTree(string source, string modulePath, bool own = false)
    {
        // The program of the platform being checked (FROGLET_SPEC.md §15.4.3): the same text, its other platforms'
        // declarations and arms blanked out, its lines the file's.
        SourceText text = SourceText.From(source, modulePath);
        if (own && _extensions is not null)
            text = _extensions.Modules.Prepare(text, _diagnostics);
        if (_platforms is not null)
            text = _platforms.Select(text, ParseForPlatforms);
        SyntaxTree tree = _extensions is null
            ? SyntaxTree.Parse(text)
            : _extensions.ParseAndLower(text, _diagnostics);
        if (_captureValidationSyntax)
            _validationTrees[modulePath] = _extensions?.ParseWithSyntaxes(text) ?? tree;
        // json.decode<T>: the module again, with the decoders it asks for appended (FletJsonDecodeSynthesis); and a
        // component file's variants by the device's form (FletFormVariants).
        string? synthesized = FletSourceSynthesis.Generate(tree, _host.BuildTarget);
        string? forms = tree.Diagnostics.Count == 0 ? FletFormVariants.Generate(tree, _diagnostics) : null;
        if (synthesized is null && forms is null)
            return tree;
        SourceText augmented = text.Append("\n" + synthesized + forms);
        return _extensions is null
            ? SyntaxTree.Parse(augmented)
            : _extensions.ParseAndLower(augmented, _diagnostics);
    }

    private SourceModule? LoadIncludedModule(
        string modulePath,
        SourceModule includingModule,
        IncludeDeclarationSyntax include,
        FletInstalledPackage? package,
        FletProjectManifest? grammarOwner = null,
        bool external = false)
    {
        string key = CanonicalKey(modulePath);
        string? reader = include.ReaderName;
        string suffix = Path.GetExtension(modulePath);
        string? selected = reader ?? grammarOwner?.Modularity.Languages.GetValueOrDefault(suffix);
        if (selected is not null && package is null && !external &&
            _extensions?.Modules.Settings(includingModule.SyntaxTree.Text).Denied.Any(
                d => d.Name == selected || d.Name == suffix.TrimStart('.')) == true)
        {
            Report("FLET1759", $"Language '{selected}' is disabled for this include.", includingModule, include.Span);
            return null;
        }
        if (_modulesByPath.TryGetValue(key, out SourceModule? existing))
        {
            if (existing.Reader != selected)
            {
                Report("FLET1763", $"Conflicting language selections for '{modulePath}'.", includingModule, include.Span);
                return null;
            }
            if (_visitStates.TryGetValue(key, out VisitState state) && state == VisitState.Visiting)
                Report("FLET1303", $"Import cycle detected through '{modulePath}'.", includingModule, include.Span);
            return existing;
        }

        string source;
        try
        {
            source = File.ReadAllText(modulePath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report("FLET1302", $"Unable to read imported module '{modulePath}'.", includingModule, include.Span);
            return null;
        }

        IReadOnlyList<FletConstantExport> objects = [];
        bool mapped = selected is not null;
        if (mapped && _extensions is not null)
        {
            int before = _diagnostics.Count;
            source = _extensions.Modules.LowerFile(SourceText.From(source, modulePath), _diagnostics, grammarOwner, out objects, reader).ToString();
            if (_diagnostics.Count != before)
                return null;
        }
        SyntaxTree tree = ParseModuleTree(source, modulePath, own: !mapped && !external && package is null);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false, package);
        module.Reader = selected;
        foreach (var item in objects)
            module.ConstantExports.Add(item.Name, item);
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    /// <summary>
    /// Finds the file behind a dotted module path and the installed package owning it. The importing
    /// module's own source root wins (the project folder, or its package folder); otherwise a first
    /// segment naming an installed package resolves inside that package, provided the importer
    /// declares it as a dependency — the project its manifest's dependencies, a package its own.
    /// </summary>
    private bool TryLocateModule(
        SourceModule module,
        string[] segments,
        TextSpan span,
        out string path,
        out FletInstalledPackage? owner,
        TextSpan pathSpan = default)
    {
        owner = module.Package;
        string root = owner?.SourceDirectory ?? _sourceRoot!;
        // A per-platform file (name.ios.flet, name.phone.flet, name.native.flet, name.web.flet) stands for the module
        // in the program of the platforms it covers (FROGLET_SPEC.md §15.4.4); a component file (name.fletx) when the
        // module has no .flet file.
        if (!TryResolvePlatformFile(ModuleBasePath(Path.GetFullPath(Path.Combine(root, Path.Combine(segments)))), module,
                segments, pathSpan.Length > 0 ? pathSpan : span, out path))
            return false;
        if (File.Exists(path))
            return true;
        // Project mappings may supply the same API as a .flet module. Never select one by directory order.
        if (owner is null && _projectSettings.Manifest?.Modularity is { Languages.Count: > 0 } options)
        {
            string stem = Path.Combine(root, Path.Combine(segments));
            string[] matches = options.Languages.Keys.Select(ext => stem + ext).Where(File.Exists)
                .Order(StringComparer.Ordinal).ToArray();
            if (matches.Length > 1)
            {
                Report("FLET1763", $"Ambiguous module '{string.Join('.', segments)}': {string.Join(", ", matches)}.",
                    module, span);
                return false;
            }
            if (matches.Length == 1)
            {
                path = matches[0];
                return true;
            }
        }
        // A package (or the project, when it is one) may import its own modules by its full name, owner first:
        // frogengine.paged_list's files import frogengine.paged_list.codecs from <root>/paged_list/codecs.flet.
        string? ownName = owner?.Name ?? _projectSettings.Manifest?.Package.Name;
        if (FletPackageNaming.IsQualified(ownName) && segments.Length >= 2 &&
            ownName == segments[0] + "." + segments[1])
        {
            return TryResolvePlatformFile(
                ModuleBasePath(FletInstalledPackageSet.ModuleBasePath(root, ownName!, segments.Skip(2))), module, segments,
                pathSpan.Length > 0 ? pathSpan : span, out path);
        }
        FletInstalledPackageSet installed = _projectSettings.InstalledPackages;
        if (!installed.TryResolveImport(segments, out _, out _) && NotProvidedHere(string.Join('.', segments)) is { } notProvided)
        {
            Report("FLET1725", notProvided, module, pathSpan.Length > 0 ? pathSpan : span);
            return false;
        }
        if (!installed.TryResolveImport(segments, out FletInstalledPackage? target, out int consumed) || target is null ||
            ReferenceEquals(target, owner))
            return true;

        if (target.IsPack)
        {
            // A pack has no code: its packages are imported by their own names (Docs/DESIGN-PACKS.md §2).
            Report(
                "FLET1748",
                $"'{target.Name}' is a pack and has no code: import its packages " +
                $"({string.Join(", ", target.Dependencies)}) by their own names.",
                module,
                span);
            return false;
        }

        IReadOnlyList<string> visible = owner?.Dependencies ?? installed.DirectDependencies;
        if (!installed.Sees(visible, target.Name))
        {
            string moduleName = string.Join('.', segments);
            Report(
                "FLET1734",
                owner is null
                    ? $"Module '{moduleName}' comes from package '{target.Name}', which this project does not " +
                      $"depend on directly; add it with 'frog add {target.Name}'."
                    : $"Package '{owner.Name}' imports '{moduleName}' from package '{target.Name}' without " +
                      "declaring it as a dependency.",
                module,
                span);
            return false;
        }

        // A package whose manifest lists its API modules (`api { modules = [...] }`) lets its dependents import those
        // and no other: the rest are its implementation.
        if (target.Manifest.ApiModules is { Count: > 0 } apiModules)
        {
            string inside = string.Join('.', segments.Skip(consumed));
            if (!apiModules.Contains(inside, StringComparer.Ordinal))
            {
                string moduleName = string.Join('.', segments);
                string listed = string.Join(", ", apiModules.Select(name => name.Length == 0 ? target.Name : target.Name + "." + name));
                Report(
                    "FLET1312",
                    $"Module '{moduleName}' is not part of package '{target.Name}''s API: its manifest's 'api' block " +
                    $"lists {listed}.",
                    module,
                    pathSpan.Length > 0 ? pathSpan : span);
                path = string.Empty;
                return false;
            }
        }

        owner = target;
        // A package's own 'platforms' line says where it works (FROGLET_SPEC.md §15.4.7): the program of a platform it
        // excludes may not include or import it.
        if (_platforms is not null && target.Manifest.Platforms.Targeted is { } works && !works.Contains(_platforms.Platform))
        {
            Report(
                "FLET4123",
                $"Package '{target.Name}' is not available here: it works on {(works.IsEmpty ? "no platform" : works.ToString())} " +
                "('platforms' line of its manifest). Use it from a per-platform file, or a 'when platform' arm's code in one.",
                module,
                pathSpan.Length > 0 ? pathSpan : span);
            path = string.Empty;
            return false;
        }
        // The package's files sit under its short name: frogengine.paged_map.codecs and the old paged_map.codecs both
        // read <root>/paged_map/codecs.flet.
        return TryResolvePlatformFile(
            ModuleBasePath(FletInstalledPackageSet.ModuleBasePath(target.SourceDirectory, target.Name, segments.Skip(consumed))), module,
            segments, pathSpan.Length > 0 ? pathSpan : span, out path);
    }

    /// <summary>
    /// Why a module path that is neither registered nor a file names a bundled package's module
    /// (Docs/DESIGN-BUNDLED-PACKAGES.md §4.1): it ships with Froglet, but the host compiling this program does not
    /// provide it. Null when no bundled package claims the path.
    /// </summary>
    private string? NotProvidedHere(string moduleName)
    {
        if (Froglet.ProjectSystem.Bundled.FletBundledCatalog.Shipped.PackageOfModule(moduleName) is not { } package)
            return null;
        string build = _host.BuildTarget == FletBuildTarget.Web ? "web" : "native";
        string platform = _platforms?.Platform ?? _host.Platform;
        string runsOn = package.Platforms.Count > 0 ? $" It runs on {string.Join(", ", package.Platforms)}." : "";
        return $"Module '{moduleName}' ships with Froglet in package '{package.Name}', but the host compiling this " +
               $"program does not provide it (a {build} build for {platform}).{runsOn}";
    }

    /// <summary>
    /// The base file of the module at <paramref name="stem"/>: <c>stem.flet</c> when it or one of its per-platform
    /// files exists, else the component file <c>stem.fletx</c> (or its per-target file) when that one exists, else
    /// <c>stem.flet</c> (reported missing as before).
    /// </summary>
    private string ModuleBasePath(string stem)
    {
        string plain = stem + ".flet";
        if (File.Exists(plain) || HasPerPlatformFiles(stem, ".flet"))
            return plain;
        string markup = stem + ".fletx";
        return File.Exists(markup) || HasPerPlatformFiles(stem, ".fletx") ? markup : plain;
    }

    private static bool HasPerPlatformFiles(string stem, string extension)
    {
        string? directory = Path.GetDirectoryName(stem);
        if (directory is null || !Directory.Exists(directory))
            return false;
        string name = Path.GetFileName(stem);
        return Directory.EnumerateFiles(directory, name + ".*" + extension)
            .Any(file => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(file)[(name.Length + 1)..^extension.Length].IndexOf('.') < 0);
    }

    /// <summary>
    /// The file of the module <paramref name="basePath"/> for the platform being checked; false, after FLET4121, when
    /// the module has files for other platforms only.
    /// </summary>
    private bool TryResolvePlatformFile(
        string basePath,
        SourceModule module,
        string[] segments,
        TextSpan pathSpan,
        out string path)
    {
        // A component file (name.fletx) has per-target files only (name.native.fletx, FROGLET_SPEC.md §15.3).
        if (_platforms is null || basePath.EndsWith(".fletx", StringComparison.OrdinalIgnoreCase))
        {
            path = FletBuildTargets.ResolveSourceFile(basePath, _host.BuildTarget);
            return true;
        }
        string? resolved = _platforms.ResolveModuleFile(basePath, ParseForPlatforms, out (string First, string Second)? ambiguous);
        if (ambiguous is { } files)
        {
            Report(
                "FLET4128",
                $"Module '{string.Join('.', segments)}' has two files for this platform and neither is more precise: " +
                $"{files.First} and {files.Second}. Add {segments[^1]}.{_platforms.Platform}.flet, or remove one of them.",
                module,
                pathSpan);
            path = basePath;
            return false;
        }
        if (resolved is null)
        {
            string name = string.Join('.', segments);
            string last = segments[^1];
            Report(
                "FLET4121",
                $"Module '{name}' has no file for this platform: add {last}.{_platforms.Platform}.flet (or a file for " +
                $"its family, {last}.native.flet, {last}.flet), or remove {_platforms.Platform} from 'platforms'.",
                module,
                pathSpan);
            path = basePath;
            return false;
        }
        path = resolved;
        return true;
    }

    /// <summary>Parses a file with its own syntaxes, as platform selection reads it before selecting.</summary>
    private SyntaxTree ParseForPlatforms(SourceText source) =>
        _extensions is null ? SyntaxTree.Parse(source) : _extensions.ParseWithSyntaxes(source);

    private static TextSpan PathSpan(IReadOnlyList<SyntaxToken> segments, int count) =>
        segments.Count == 0 || count <= 0
            ? default
            : TextSpan.FromBounds(segments[0].Span.Start, segments[Math.Min(count, segments.Count) - 1].Span.End);

    /// <summary>A package module gets its own manifest's auto-includes; project modules the project's.</summary>
    private IEnumerable<string> AutoIncludesOf(SourceModule module) =>
        module.Package is { } package
            ? package.Manifest.AutoIncludes
            : _projectSettings.AutoIncludes.Select(include => include.ModuleName);

    private void ValidatePackageAutoIncludes(SourceModule module, FletInstalledPackage package)
    {
        if (!_validatedPackages.Add(package.Name))
            return;
        foreach (string include in package.Manifest.AutoIncludes)
        {
            if (_host.TryGetModuleInfo(include, out _))
                continue;
            Report(
                "FLET1735",
                $"Package '{package.Name}' auto-includes native module '{include}', which this host does not register.",
                module,
                new TextSpan(0, 0));
        }
    }

    private void Report(string code, string message, SourceModule module, TextSpan span)
    {
        // A diagnostic about the handle code the compiler appended lands on the handle it was written for.
        int glue = FletExternGlueSynthesis.GlueStart(module.SyntaxTree);
        if (glue >= 0 && span.Start >= glue &&
            FletExternGlueSynthesis.OwnerSpan(module.SyntaxTree.Text, glue, span.Start) is { } owner)
            span = owner;
        _diagnostics.Report(code, message, module.SyntaxTree.Text, span);
    }

    private static bool IsMemoryPath(string path) =>
        path.Length >= 2 && path[0] == '<' && path[^1] == '>';

    private static string CanonicalKey(string path) =>
        IsMemoryPath(path) ? path : Path.GetFullPath(path);

    private enum VisitState : byte
    {
        Visiting,
        Visited
    }
}
