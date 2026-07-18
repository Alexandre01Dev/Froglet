using System.Text;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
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
        FletFeatureRegistry features)
    {
        Entry = entry;
        Modules = modules;
        Sources = sources;
        EnforceAutoIncludes = enforceAutoIncludes;
        Features = features;
    }

    public SourceModule Entry { get; }

    public IReadOnlyList<SourceModule> Modules { get; }

    public IReadOnlyList<SourceText> Sources { get; }

    public bool EnforceAutoIncludes { get; }

    public FletFeatureRegistry Features { get; }
}

internal sealed class SourceModule
{
    public SourceModule(SyntaxTree syntaxTree, int sourceIndex, bool isEntry)
    {
        SyntaxTree = syntaxTree;
        SourceIndex = sourceIndex;
        IsEntry = isEntry;
    }

    public SyntaxTree SyntaxTree { get; }

    public int SourceIndex { get; }

    public bool IsEntry { get; }

    public Dictionary<string, StatementSyntax> Exports { get; } = new(StringComparer.Ordinal);

    public List<ResolvedModuleImport> Imports { get; } = [];

    public HashSet<string> ModuleAliases { get; } = new(StringComparer.Ordinal);

    public HashSet<string> ExcludedAutoIncludes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, FletFeatureManifest> ActiveFeatures { get; } = new(StringComparer.Ordinal);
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
    IReadOnlyList<Diagnostic> diagnostics)
{
    public SourceModuleGraph? Graph { get; } = graph;

    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;

    public bool IsSuccess => Graph is not null && Diagnostics.Count == 0;
}

internal sealed class SourceModuleGraphBuilder
{
    private readonly FletHost _host;
    private readonly FletProjectSettings _projectSettings;
    private readonly string? _sourceRoot;
    private readonly DiagnosticBag _diagnostics = new();
    private readonly Dictionary<string, SourceModule> _modulesByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VisitState> _visitStates = new(StringComparer.Ordinal);
    private readonly List<SourceModule> _dependencyOrder = [];
    private readonly List<SourceText> _sources = [];
    private readonly Dictionary<string, FletFeatureManifest> _activeFeatures = new(StringComparer.Ordinal);

    private readonly FletExtensionPipeline? _extensions;

    private SourceModuleGraphBuilder(
        SyntaxTree entryTree,
        FletHost host,
        FletProjectSettings projectSettings,
        FletExtensionPipeline? extensions)
    {
        _host = host;
        _projectSettings = projectSettings;
        _extensions = extensions;
        string entryPath = entryTree.Text.FilePath;
        if (!IsMemoryPath(entryPath))
            _sourceRoot = Path.GetDirectoryName(Path.GetFullPath(entryPath));

        _sources.Add(entryTree.Text);
    }

    public static SourceModuleGraphResult Build(
        SyntaxTree entryTree,
        FletHost host,
        FletProjectSettings projectSettings,
        FletExtensionPipeline? extensions = null)
    {
        SourceModuleGraphBuilder builder = new(entryTree, host, projectSettings, extensions);
        builder.ValidateAutoIncludes();
        builder.ValidateFeatureAuthorizations();
        if (builder._diagnostics.Count > 0)
            return new SourceModuleGraphResult(null, builder._diagnostics.ToArray());

        SourceModule entry = builder.LoadEntry(entryTree);
        if (builder._diagnostics.Count > 0)
            return new SourceModuleGraphResult(null, builder._diagnostics.ToArray());

        SourceModuleGraph graph = new(
            entry,
            builder._dependencyOrder,
            builder._sources,
            projectSettings.EnforceAutoIncludes,
            new FletFeatureRegistry(builder._activeFeatures.Values));
        return new SourceModuleGraphResult(graph, Array.Empty<Diagnostic>());
    }

    private SourceModule LoadEntry(SyntaxTree entryTree)
    {
        string key = CanonicalKey(entryTree.Text.FilePath);
        SourceModule entry = CreateModule(entryTree, isEntry: true);
        _modulesByPath.Add(key, entry);
        VisitModule(entry, key);
        return entry;
    }

    private SourceModule CreateModule(SyntaxTree syntaxTree, bool isEntry)
    {
        int sourceIndex = isEntry ? 0 : _sources.Count;
        if (!isEntry)
            _sources.Add(syntaxTree.Text);

        SourceModule module = new(syntaxTree, sourceIndex, isEntry);
        ScanDeclarations(module);
        return module;
    }

    private void ScanDeclarations(SourceModule module)
    {
        foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
        {
            if (statement is ExportDeclarationSyntax export)
            {
                string? exportName = export.Declaration switch
                {
                    FunctionDeclarationSyntax function => function.Identifier.Text,
                    EventContractDeclarationSyntax eventContract => eventContract.Identifier.Text,
                    ClassDeclarationSyntax classDeclaration => classDeclaration.Identifier.Text,
                    InterfaceDeclarationSyntax interfaceDeclaration => interfaceDeclaration.Identifier.Text,
                    _ => null
                };
                if (exportName is not null)
                {
                    if (!module.Exports.TryAdd(exportName, export.Declaration))
                    {
                        Report(
                            "FLET1304",
                            $"Export '{exportName}' is already declared.",
                            module,
                            export.Declaration.Span);
                    }
                    continue;
                }

                if (module.IsEntry && export.Declaration is VariableDeclarationSyntax)
                {
                    continue;
                }

                Report(
                    "FLET1305",
                    "Only functions, event contracts, classes, structs, and interfaces can be exported " +
                    "between source modules; variables can be exported from the entry module for C# interop.",
                    module,
                    export.Span);
                continue;
            }

            if (!module.IsEntry &&
                statement is not ImportDeclarationSyntax and
                not IncludeDeclarationSyntax and
                not UseDeclarationSyntax and
                not ExcludeDeclarationSyntax and
                not FunctionDeclarationSyntax and
                not EventContractDeclarationSyntax and
                not ClassDeclarationSyntax and
                not InterfaceDeclarationSyntax)
            {
                string message = statement is EventDeclarationSyntax
                    ? "Event declarations are only allowed in the entry module."
                    : "Imported modules cannot execute top-level statements yet.";
                Report("FLET1307", message, module, statement.Span);
            }
        }
    }

    private void VisitModule(SourceModule module, string key)
    {
        _visitStates[key] = VisitState.Visiting;
        HashSet<string> importedNames = new(StringComparer.Ordinal);

        foreach (ExcludeDeclarationSyntax exclude in
                 module.SyntaxTree.Root.Statements.OfType<ExcludeDeclarationSyntax>())
        {
            module.ExcludedAutoIncludes.Add(exclude.ModuleQualifiedName);
        }

        foreach (ImportDeclarationSyntax import in module.SyntaxTree.Root.Statements.OfType<ImportDeclarationSyntax>())
            ResolveImport(module, import, importedNames);

        foreach (IncludeDeclarationSyntax include in
                 module.SyntaxTree.Root.Statements.OfType<IncludeDeclarationSyntax>())
        {
            ResolveInclude(module, include, importedNames);
        }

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

        if (TryResolveNativeImport(module, import, importedNames))
            return;
        if (_sourceRoot is null)
        {
            Report(
                "FLET1301",
                "Source imports require an entry file path.",
                module,
                import.Span);
            return;
        }

        string[] moduleSegments = import.IsGrouped || import.IsWildcard
            ? import.PathSegments.Select(segment => segment.Text).ToArray()
            : import.PathSegments.Take(import.PathSegments.Count - 1).Select(segment => segment.Text).ToArray();
        string moduleName = string.Join('.', moduleSegments);
        string modulePath = Path.GetFullPath(
            Path.Combine(_sourceRoot, Path.Combine(moduleSegments) + ".flet"));
        SourceModule? target = LoadImportedModule(modulePath, module, import);
        if (target is null)
            return;

        IEnumerable<string> symbols = import.IsWildcard
            ? target.Exports.Keys.OrderBy(name => name, StringComparer.Ordinal)
            : GetRequestedSymbols(import);
        foreach (string symbolName in symbols)
        {
            if (!target.Exports.ContainsKey(symbolName))
            {
                Report(
                    "FLET1306",
                    $"Module '{moduleName}' does not export '{symbolName}'.",
                    module,
                    import.Span);
                continue;
            }

            AddResolvedImport(
                module,
                import.Span,
                symbolName,
                target,
                symbolName,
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
        if (alias is not null && !ReserveModuleAlias(module, include, alias, importedNames))
            return;

        if (_host.TryGetModuleInfo(moduleName, out _))
        {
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

        if (_sourceRoot is null)
        {
            Report(
                "FLET1301",
                "Source includes require an entry file path.",
                module,
                include.Span);
            return;
        }

        string modulePath = Path.GetFullPath(
            Path.Combine(_sourceRoot, Path.Combine(include.PathSegments.Select(segment => segment.Text).ToArray())) +
            ".flet");
        SourceModule? target = LoadIncludedModule(modulePath, module, include);
        if (target is null)
            return;

        foreach (string symbolName in target.Exports.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            AddIncludedImport(
                module,
                include.Span,
                alias,
                symbolName,
                target,
                symbolName,
                null,
                null,
                importedNames);
        }
    }

    private bool ReserveModuleAlias(
        SourceModule module,
        IncludeDeclarationSyntax include,
        string alias,
        HashSet<string> importedNames)
    {
        if (alias.Length == 0 || !importedNames.Add(alias) || !module.ModuleAliases.Add(alias))
        {
            Report("FLET1308", $"Import name '{alias}' is already declared.", module, include.Span);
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
        foreach (FletAutoInclude include in _projectSettings.AutoIncludes)
        {
            if (module.ExcludedAutoIncludes.Contains(include.ModuleName))
                continue;

            IReadOnlyList<NativeFunctionDescriptor> functions = _host.GetFunctionsForModule(include.ModuleName);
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
                $"Auto-included native module '{include.ModuleName}' is not registered by the host.",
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
            .Select(include => include.ModuleQualifiedName)
            .ToHashSet(StringComparer.Ordinal);
        foreach (FletAutoInclude include in _projectSettings.AutoIncludes)
        {
            if (!module.ExcludedAutoIncludes.Contains(include.ModuleName))
                availableModules.Add(include.ModuleName);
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
                    $"Feature '{featureName}' is installed but not authorized by froglet.fletproj.",
                    module,
                    use.Span);
                continue;
            }

            FletFeaturePermission grantedPermissions = _projectSettings.AuthorizeRegisteredFeatures
                ? manifest.Permissions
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
                required => !availableModules.Contains(required));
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
        ImportDeclarationSyntax import)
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

        SyntaxTree tree = ParseModuleTree(source, modulePath);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false);
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    private SyntaxTree ParseModuleTree(string source, string modulePath)
    {
        if (_extensions is null || !_extensions.HasInstalledExtensions)
            return SyntaxTree.Parse(source, modulePath);
        return _extensions.ParseAndLower(SourceText.From(source, modulePath), _diagnostics);
    }

    private SourceModule? LoadIncludedModule(
        string modulePath,
        SourceModule includingModule,
        IncludeDeclarationSyntax include)
    {
        string key = CanonicalKey(modulePath);
        if (_modulesByPath.TryGetValue(key, out SourceModule? existing))
        {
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

        SyntaxTree tree = ParseModuleTree(source, modulePath);
        if (tree.Diagnostics.Count > 0)
        {
            _diagnostics.AddRange(tree.Diagnostics);
            return null;
        }

        SourceModule module = CreateModule(tree, isEntry: false);
        _modulesByPath.Add(key, module);
        VisitModule(module, key);
        return module;
    }

    private void Report(string code, string message, SourceModule module, TextSpan span) =>
        _diagnostics.Report(code, message, module.SyntaxTree.Text, span);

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
