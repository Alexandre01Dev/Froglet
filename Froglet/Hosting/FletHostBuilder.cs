namespace Froglet.Hosting;

public sealed class FletHostBuilder
{
    private IFletScheduler? _scheduler;
    private FletClock _clock = FletClock.System;
    private FletRuntimeGrants _grants = FletRuntimeGrants.Unrestricted;
    private FletWorkerTier _workerTier = FletWorkerTier.VirtualMachine;
    private readonly List<ModuleRegistration> _modules = [];
    private readonly List<FletFeatureManifest> _features = [];
    private readonly List<Froglet.Extensions.FletPackage> _packages = [];
    private IReadOnlyList<Froglet.Extensions.FletPackage>? _bundledLanguagePackages;
    private readonly Dictionary<string, Froglet.Extensions.IFletLoweringHandler> _loweringHandlers =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, IFletSourceModuleProvider> _sourceModuleProviders =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IFletGeneratedModuleProvider> _generatedModuleProviders =
        new(StringComparer.Ordinal);
    private readonly List<Froglet.ProjectSystem.IFletManifestDirectiveProvider> _manifestDirectiveProviders = [];
    private readonly List<IFletAnalyzer> _analyzers = [];
    private FletNativeLibraryOptions? _nativeLibraries;
    private FletBuildTarget _buildTarget = FletBuildTarget.Native;
    private string? _platform;
    private bool _jvm;
    private readonly List<string> _capabilities = [];

    /// <summary>
    /// Sends the continuations of every runtime built on this host to <paramref name="scheduler"/>, the host's own
    /// loop, instead of a queue each runtime drains itself before an entry point returns.
    /// </summary>
    /// <remarks>
    /// A host that already drains a scheduler — a game frame, an editor, a server's event loop — passes it here so
    /// that Froglet continuations and the host's other work run in one order on one thread. Such a host drains the
    /// scheduler itself and collects asynchronous failures with <see cref="Runtime.FletVirtualMachine.TakeAsyncFailures"/>.
    /// </remarks>
    public FletHostBuilder UseScheduler(IFletScheduler scheduler)
    {
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        return this;
    }

    /// <summary>
    /// The clock behind <c>now()</c> and <c>sleep(duration)</c> for every runtime built on this host:
    /// <see cref="FletClock.System"/> by default, or a <see cref="FletTestClock"/> so timed code runs instantly and
    /// deterministically.
    /// </summary>
    public FletHostBuilder UseClock(FletClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        return this;
    }

    /// <summary>
    /// What programs on this host may reach at run time (<see cref="FletRuntimeGrants"/>): the network endpoints,
    /// folders and environment variables the host modules let through. <see cref="FletRuntimeGrants.Unrestricted"/>
    /// by default, an embedder's own decision; <c>frog</c> passes the project's <c>capability</c> lines.
    /// </summary>
    public FletHostBuilder UseGrants(FletRuntimeGrants grants)
    {
        _grants = grants ?? throw new ArgumentNullException(nameof(grants));
        return this;
    }

    /// <summary>
    /// Where the function a worker runs executes (FROGLET_SPEC.md §10.6): on the virtual machine, the default, or on
    /// typed IL whenever it lowers there — typed code with no captures and no await — and on the virtual machine
    /// otherwise. The program means the same either way; typed IL runs compute kernels many times faster and does
    /// not count instructions against the budget.
    /// </summary>
    public FletHostBuilder RunWorkersOn(FletWorkerTier tier)
    {
        if (!Enum.IsDefined(tier))
            throw new ArgumentOutOfRangeException(nameof(tier));
        _workerTier = tier;
        return this;
    }

    /// <summary>
    /// Lets Froglet code on this host call native libraries through <c>extern</c> declarations.
    /// </summary>
    /// <remarks>
    /// This is the host half of a two-part opt-in, and it is off by default because native code runs with the
    /// host's privileges and outside every guarantee Froglet makes: a wrong signature or a bad pointer in the
    /// library crashes the process. A project governed by <c>project.pad</c> must also list each library
    /// it loads with a <c>native &lt;name&gt;</c> line. Calling this again adds to the same options.
    /// </remarks>
    /// <param name="configure">Maps logical library names to files and adds search directories.</param>
    public FletHostBuilder AllowNativeLibraries(Action<FletNativeLibraryOptions>? configure = null)
    {
        _nativeLibraries ??= new FletNativeLibraryOptions();
        configure?.Invoke(_nativeLibraries);
        return this;
    }

    /// <summary>
    /// Registers a provider turning files with its claimed extensions into typed constant modules for
    /// <c>include "path.ext" as alias</c>. <c>.flet</c> cannot be claimed.
    /// </summary>
    public FletHostBuilder AddSourceModuleProvider(IFletSourceModuleProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.Extensions is null || provider.Extensions.Count == 0)
            throw new ArgumentException("A source module provider must claim at least one extension.", nameof(provider));

        foreach (string extension in provider.Extensions)
        {
            if (string.IsNullOrWhiteSpace(extension) || extension[0] != '.' || extension.Length < 2 ||
                extension.IndexOfAny(['/', '\\', ' ']) >= 0)
            {
                throw new ArgumentException($"Invalid source module extension '{extension}'.", nameof(provider));
            }
            if (string.Equals(extension, ".flet", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The '.flet' extension belongs to Froglet itself.", nameof(provider));
            if (_sourceModuleProviders.ContainsKey(extension))
                throw new InvalidOperationException($"Extension '{extension}' is already claimed by another provider.");
        }

        foreach (string extension in provider.Extensions)
            _sourceModuleProviders.Add(extension, provider);
        return this;
    }

    /// <summary>
    /// The platform the program is built for (FROGLET_SPEC.md §15.3): <see cref="FletBuildTarget.Native"/> by default
    /// (the virtual machine, typed IL, <c>frog build --lib</c>), <see cref="FletBuildTarget.Web"/> for the JavaScript
    /// backend (<c>frog build --target web</c>). It decides what <c>std.platform</c> answers and which of a module's
    /// per-target files is compiled: <c>import ui.keys</c> reads <c>ui/keys.web.flet</c> instead of <c>ui/keys.flet</c>
    /// when the target is web and that file exists, so one source tree builds for every target and a target overrides
    /// only the files that differ.
    /// </summary>
    public FletHostBuilder ForTarget(FletBuildTarget target)
    {
        _buildTarget = target;
        _platform = null;
        _jvm = false;
        return this;
    }

    /// <summary>
    /// Selects programs for the jvm target (FROGLET_SPEC.md §15.4.16) on this machine's platform, or the one
    /// <see cref="ForPlatform"/> chose after: <c>@target(jvm)</c> variants, <c>when target</c>'s jvm arm, files whose
    /// <c>target</c> header names jvm. The bytecode is the native target's, which Tools/FletJvm compiles to class files.
    /// </summary>
    public FletHostBuilder ForJvm()
    {
        _buildTarget = FletBuildTarget.Native;
        _jvm = true;
        return this;
    }

    /// <summary>
    /// The platform programs compiled on this host are for (FROGLET_SPEC.md §15.4.2): <c>windows</c>, <c>macos</c>,
    /// <c>linux</c>, <c>android</c>, <c>ios</c> or <c>web</c>. It implies the target (<c>web</c> is
    /// <see cref="FletBuildTarget.Web"/>, every other platform native). Without it the platform is <c>web</c> for the
    /// web target and, natively, the operating system the compiler runs on. Every compilation checks the program of
    /// each platform the project's <c>platforms</c> line targets, and generates code for this one only.
    /// </summary>
    /// <example>
    /// <code>
    /// FletHost host = new FletHostBuilder()
    ///     .ForPlatform("android")    // the android program: greeter.android.flet, @platform(android) variants
    ///     .AddModule(new StandardFletModule(output), exposeGlobally: true)
    ///     .Build();
    /// // host.Platform is "android"; a project with 'platforms mobile' still has its ios program checked
    /// </code>
    /// </example>
    public FletHostBuilder ForPlatform(string platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        if (!FletPlatforms.IsPlatform(platform))
        {
            throw new ArgumentException(
                $"'{platform}' is not a platform: use {string.Join(", ", FletPlatforms.Platforms)}.", nameof(platform));
        }
        _buildTarget = FletPlatforms.TargetOf(platform);
        _platform = platform;
        if (_buildTarget == FletBuildTarget.Web)
            _jvm = false;
        return this;
    }

    /// <summary>
    /// Registers a host capability (FROGLET_SPEC.md §15.4.8): a name a project's <c>capability &lt;name&gt; …</c> line
    /// may request that is not a device capability, whose words only this host reads (LilyFrame's <c>fs</c>,
    /// <c>net</c>, <c>pty</c>…). A name neither table knows is FLET4201.
    /// </summary>
    public FletHostBuilder AddCapability(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Froglet.ProjectSystem.FletDeviceCapabilities.IsDeviceCapability(name))
            throw new ArgumentException($"'{name}' is a device capability, which Froglet itself knows.", nameof(name));
        if (!_capabilities.Contains(name, StringComparer.Ordinal))
            _capabilities.Add(name);
        return this;
    }

    /// <summary>Registers a provider generating a Froglet source module under a virtual module name.</summary>
    public FletHostBuilder AddGeneratedModuleProvider(IFletGeneratedModuleProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        string name = provider.ModuleName;
        if (string.IsNullOrWhiteSpace(name) || !name.Split('.').All(IsIdentifier))
            throw new ArgumentException($"Invalid generated module name '{name}'.", nameof(provider));
        if (!_generatedModuleProviders.TryAdd(name, provider))
            throw new InvalidOperationException($"Generated module '{name}' is already registered.");
        return this;
    }

    /// <summary>
    /// Registers a provider claiming manifest lines whose first word is its keyword (for example <c>web</c>).
    /// </summary>
    public FletHostBuilder AddManifestDirectiveProvider(Froglet.ProjectSystem.IFletManifestDirectiveProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!Froglet.ProjectSystem.FletProjectManifestLoader.IsClaimableKeyword(provider.Keyword))
            throw new ArgumentException($"Manifest keyword '{provider.Keyword}' cannot be claimed.", nameof(provider));
        if (_manifestDirectiveProviders.Any(existing =>
                string.Equals(existing.Keyword, provider.Keyword, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"Manifest keyword '{provider.Keyword}' is already claimed.");
        }
        _manifestDirectiveProviders.Add(provider);
        return this;
    }

    private static bool IsIdentifier(string value) =>
        value.Length > 0 &&
        (char.IsLetter(value[0]) || value[0] == '_') &&
        value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');

    /// <summary>Registers a diagnostic analyzer in deterministic registration order.</summary>
    public FletHostBuilder AddAnalyzer(IFletAnalyzer analyzer)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        if (_analyzers.Any(existing => ReferenceEquals(existing, analyzer)))
            throw new InvalidOperationException("The same analyzer instance is already registered.");
        _analyzers.Add(analyzer);
        return this;
    }

    public FletHostBuilder AddModule(IFletModule module, bool exposeGlobally = false)
    {
        ArgumentNullException.ThrowIfNull(module);
        _modules.Add(new ModuleRegistration(module, exposeGlobally));
        return this;
    }

    public FletHostBuilder AddFeature(FletFeatureManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        _features.Add(manifest);
        return this;
    }

    /// <summary>Installs a validated JSON language-extension package for compilations on this host.</summary>
    public FletHostBuilder AddPackage(Froglet.Extensions.FletPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        _packages.Add(package);
        return this;
    }

    /// <summary>
    /// Takes the bundled language extensions from <paramref name="catalog"/> instead of the toolchain's own catalog: how
    /// a test, or a toolchain under construction, installs a bundled package that does not ship yet.
    /// </summary>
    /// <example>
    /// <code>
    /// FletBundledCatalog catalog = FletBundledCatalog.Load(files); // "std.fixture/project.pad", "std.fixture/froglet-package.json"
    /// FletHost host = new FletHostBuilder().UseBundledCatalog(catalog).Build();
    /// </code>
    /// </example>
    public FletHostBuilder UseBundledCatalog(ProjectSystem.Bundled.FletBundledCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _bundledLanguagePackages = catalog.LanguagePackages;
        return this;
    }

    /// <summary>Registers the first-party lowering handlers shipped with Froglet, explicitly.</summary>
    public FletHostBuilder AddStandardLoweringHandlers() => this
        .AddLoweringHandler(new Froglet.Extensions.FletLazyInstanceLoweringHandler())
        .AddLoweringHandler(new Froglet.Extensions.FletGenerateEqualityLoweringHandler());

    /// <summary>
    /// Registers a versioned lowering handler by its stable id. Registration is always explicit:
    /// no reflection, no assembly scanning, and JSON manifests may only reference ids added here.
    /// </summary>
    public FletHostBuilder AddLoweringHandler(Froglet.Extensions.IFletLoweringHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (!_loweringHandlers.TryAdd(handler.Id, handler))
            throw new InvalidOperationException($"Lowering handler '{handler.Id}' is already registered.");
        return this;
    }

    public FletHost Build()
    {
        Dictionary<string, NativeFunctionDescriptor> functionsByName = new(StringComparer.Ordinal);
        List<NativeFunctionDescriptor> functionsById = [];
        Dictionary<(string TypeName, string Name), NativeMemberDescriptor> membersByType = [];
        Dictionary<string, List<NativeMemberDescriptor>> membersByName = new(StringComparer.Ordinal);
        Dictionary<string, NativeTypeDescriptor> nativeTypes = new(StringComparer.Ordinal);
        HashSet<string> moduleNames = new(StringComparer.Ordinal);
        HashSet<string> globalModules = new(StringComparer.Ordinal);
        List<FletModuleInfo> moduleInfos = [];
        Dictionary<string, NativeEventDescriptor> eventsByName = new(StringComparer.Ordinal);
        Dictionary<string, FletFeatureManifest> features = new(StringComparer.Ordinal);

        foreach (FletFeatureManifest feature in _features)
        {
            if (!features.TryAdd(feature.Name, feature))
                throw new InvalidOperationException($"Feature manifest '{feature.Name}' is already registered.");
        }

        // A native build's std.platform asks nativeplatform for the platform and the form (StandardPlatformModule.cs):
        // registered with std, as std.platform is generated with it.
        List<ModuleRegistration> registrations = [.. _modules];
        if (_buildTarget == FletBuildTarget.Native &&
            registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.Platform.StandardPlatformModule.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.Platform.NativePlatformModule(), false));
        // std.memory's natives (StandardMemoryModule.cs), the same way.
        if (_buildTarget == FletBuildTarget.Native &&
            registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.Memory.StandardMemoryModule.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.Memory.NativeMemoryModule(), false));
        // std.system's natives (StandardSystemModule.cs), refusing until a host installs its reader (or registers its own).
        if (_buildTarget == FletBuildTarget.Native &&
            registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.SystemInfo.SystemApi.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.SystemInfo.NativeSystemModule(), false));
        // std.project's natives (StandardProjectModule.cs), refusing until a host installs its runner.
        if (_buildTarget == FletBuildTarget.Native &&
            registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.Projects.ProjectApi.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.Projects.NativeProjectModule(), false));
        // std.unbound's natives (StandardUnboundModule.cs), refusing until a host installs its runner.
        if (_buildTarget == FletBuildTarget.Native &&
            registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.Unbound.UnboundApi.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.Unbound.NativeUnboundModule(), false));
        // std.math's natives (StandardMathModule.cs), on every target: the web build and the C backend give them
        // their own implementation.
        if (registrations.Any(registration => registration.Module.Info.Name == "std") &&
            !registrations.Any(registration =>
                registration.Module.Info.Name == StandardLibrary.Mathematics.StandardMathModule.NativeHostModule))
            registrations.Add(new ModuleRegistration(new StandardLibrary.Mathematics.NativeMathModule(), false));

        foreach (ModuleRegistration registration in registrations)
        {
            IFletModule module = registration.Module;
            if (!moduleNames.Add(module.Info.Name))
                throw new InvalidOperationException($"Module '{module.Info.Name}' is already registered.");
            if (registration.ExposeGlobally)
                globalModules.Add(module.Info.Name);
            if (module.Info.Platforms is { } platforms &&
                platforms.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries) is var names &&
                (names.Length == 0 || names.Any(name => !FletPlatforms.IsName(name) && !FletPlatforms.IsTargetName(name))))
            {
                throw new InvalidOperationException(
                    $"Module '{module.Info.Name}' names its platforms '{platforms}': use names of FROGLET_SPEC.md §15.4.1 " +
                    "(windows, macos, linux, android, ios, web, desktop, mobile, apple, unix, native) or targets of §15.4.16 (jvm).");
            }
            moduleInfos.Add(module.Info);

            FletModuleBuilder builder = new(module.Info);
            module.Register(builder);

            foreach (FletModuleBuilder.PendingNativeType type in builder.Types)
            {
                NativeTypeDescriptor descriptor = new(
                    module.Info.Name,
                    type.Name,
                    type.Summary,
                    type.ObjectAdapter,
                    type.Supertypes);
                if (!nativeTypes.TryAdd(type.Name, descriptor))
                {
                    throw new InvalidOperationException($"Native type '{type.Name}' is already registered.");
                }
            }

            foreach (FletModuleBuilder.PendingNativeFunction function in builder.Functions)
            {
                string qualifiedName = $"{module.Info.Name}.{function.Name}";
                NativeFunctionDescriptor descriptor = new(
                    functionsById.Count,
                    module.Info.Name,
                    function.Name,
                    qualifiedName,
                    function.MinimumArguments,
                    function.MaximumArguments,
                    function.RealTimeSafe,
                    function.MayAllocate,
                    function.Interface,
                    function.Implementation,
                    function.DeclaringTypeName,
                    function.StandardFunction,
                    function.IsGlobalValue);

                AddFunctionName(functionsByName, qualifiedName, descriptor);
                if (registration.ExposeGlobally)
                    AddFunctionName(functionsByName, function.Name, descriptor);
                functionsById.Add(descriptor);
            }

            foreach (FletModuleBuilder.PendingNativeMember member in builder.Members)
            {
                NativeMemberDescriptor descriptor = new(
                    module.Info.Name,
                    member.TypeName,
                    member.Name,
                    member.Kind,
                    member.MinimumArguments,
                    member.MaximumArguments,
                    member.RealTimeSafe,
                    member.MayAllocate,
                    member.Interface,
                    member.Implementation,
                    member.Setter);
                (string TypeName, string Name) key = (member.TypeName, member.Name);
                if (!membersByType.TryAdd(key, descriptor))
                {
                    throw new InvalidOperationException(
                        $"Native member '{member.TypeName}.{member.Name}' is already registered.");
                }

                if (!membersByName.TryGetValue(member.Name, out List<NativeMemberDescriptor>? candidates))
                {
                    candidates = [];
                    membersByName.Add(member.Name, candidates);
                }
                candidates.Add(descriptor);
            }

            foreach (FletModuleBuilder.PendingNativeEvent nativeEvent in builder.Events)
            {
                NativeEventDescriptor descriptor = new(module.Info.Name, nativeEvent.Name, nativeEvent.Interface);
                if (!eventsByName.TryAdd(nativeEvent.Name, descriptor))
                {
                    throw new InvalidOperationException(
                        $"Native event '{nativeEvent.Name}' is already registered by another module.");
                }
            }
        }

        // The older paths of renamed bundled modules (http for std.http, Docs/DESIGN-BUNDLED-PACKAGES.md §4.3) name the
        // same module, unless this host registers a module or a generated module of that name itself.
        Dictionary<string, string> moduleAliases = new(StringComparer.Ordinal);
        foreach ((string alias, string target) in ProjectSystem.Bundled.FletBundledCatalog.Shipped.ModuleAliases)
        {
            if (!moduleNames.Contains(target) || moduleNames.Contains(alias) || _generatedModuleProviders.ContainsKey(alias))
                continue;
            moduleAliases.Add(alias, target);
            foreach (NativeFunctionDescriptor function in functionsById)
            {
                if (string.Equals(function.ModuleName, target, StringComparison.Ordinal))
                    functionsByName.TryAdd(alias + function.QualifiedName[target.Length..], function);
            }
        }

        Dictionary<string, NativeMemberDescriptor[]> memberArrays = membersByName.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.Ordinal);
        FletHost host = new FletHost(
            functionsByName,
            functionsById.ToArray(),
            membersByType,
            memberArrays,
            nativeTypes,
            eventsByName,
            moduleInfos,
            features,
            moduleAliases,
            globalModules);
        foreach (string generatedName in _generatedModuleProviders.Keys)
        {
            if (moduleNames.Contains(generatedName))
            {
                throw new InvalidOperationException(
                    $"Generated module '{generatedName}' conflicts with a registered native module.");
            }
        }

        host.Scheduler = _scheduler;
        host.Clock = _clock;
        host.Grants = _grants;
        host.WorkerTier = _workerTier;
        host.BuildTarget = _buildTarget;
        host.Platform = _platform ?? FletPlatforms.DefaultFor(_buildTarget);
        host.Target = _jvm ? FletPlatforms.Jvm : _buildTarget == FletBuildTarget.Web ? FletPlatforms.Web : FletPlatforms.Native;
        host.HostCapabilities = _capabilities.ToArray();
        host.Packages = _packages.ToArray();
        if (_bundledLanguagePackages is not null)
            host.BundledLanguagePackages = _bundledLanguagePackages;
        host.SourceModuleProviders = new Dictionary<string, IFletSourceModuleProvider>(
            _sourceModuleProviders,
            StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IFletGeneratedModuleProvider> generatedModules = new(
            _generatedModuleProviders,
            StringComparer.Ordinal);
        // std.sync, std.actors, std.streams, std.workers and std.parallel come with std, as Froglet source a host does
        // not have to register (StandardLibrary/Sync, Actors, Streams, Workers and Parallel).
        if (moduleNames.Contains("std"))
        {
            generatedModules.TryAdd(StandardLibrary.Sync.StandardSyncModule.Name, new StandardLibrary.Sync.StandardSyncModule());
            generatedModules.TryAdd(
                StandardLibrary.Actors.StandardActorsModule.Name, new StandardLibrary.Actors.StandardActorsModule());
            generatedModules.TryAdd(
                StandardLibrary.Streams.StandardStreamsModule.Name, new StandardLibrary.Streams.StandardStreamsModule());
            generatedModules.TryAdd(
                StandardLibrary.Workers.StandardWorkersModule.Name, new StandardLibrary.Workers.StandardWorkersModule());
            generatedModules.TryAdd(
                StandardLibrary.Parallel.StandardParallelModule.Name, new StandardLibrary.Parallel.StandardParallelModule());
            generatedModules.TryAdd(
                StandardLibrary.Platform.StandardPlatformModule.Name,
                new StandardLibrary.Platform.StandardPlatformModule(_buildTarget));
            generatedModules.TryAdd(
                StandardLibrary.Memory.StandardMemoryModule.Name,
                new StandardLibrary.Memory.StandardMemoryModule(_buildTarget));
            // (std.system decodes its host's answers with std.json: a host without it offers no std.system, rather
            // than one that fails inside the module the compiler wrote.)
            if (moduleNames.Contains(StandardLibrary.Dom.StandardJsonModule.ModuleName))
                generatedModules.TryAdd(
                    StandardLibrary.SystemInfo.StandardSystemModule.Name,
                    new StandardLibrary.SystemInfo.StandardSystemModule(_buildTarget));
            if (moduleNames.Contains(StandardLibrary.Dom.StandardJsonModule.ModuleName))
                generatedModules.TryAdd(
                    StandardLibrary.Projects.StandardProjectModule.Name,
                    new StandardLibrary.Projects.StandardProjectModule(_buildTarget));
            generatedModules.TryAdd(
                StandardLibrary.Unbound.StandardUnboundModule.Name,
                new StandardLibrary.Unbound.StandardUnboundModule(_buildTarget));
            generatedModules.TryAdd(
                StandardLibrary.Mathematics.StandardMathModule.Name,
                new StandardLibrary.Mathematics.StandardMathModule());
            generatedModules.TryAdd(
                StandardLibrary.Permissions.StandardPermissionsModule.Name,
                new StandardLibrary.Permissions.StandardPermissionsModule());
            generatedModules.TryAdd(
                StandardLibrary.Store.StandardStoreModule.Name, new StandardLibrary.Store.StandardStoreModule());
            // (std.plugins is written over pluginhost's natives: a host that does not register them offers no std.plugins.)
            if (moduleNames.Contains(StandardLibrary.Plugins.PluginHostModule.Name))
                generatedModules.TryAdd(
                    StandardLibrary.Plugins.StandardPluginsModule.Name,
                    new StandardLibrary.Plugins.StandardPluginsModule());
        }
        host.GeneratedModuleProviders = generatedModules;
        host.ManifestDirectiveProviders = _manifestDirectiveProviders.ToArray();
        host.Analyzers = Array.AsReadOnly(_analyzers.ToArray());
        host.NativeLibraries = _nativeLibraries is null ? null : new FletNativeLibraries(_nativeLibraries);
        host.LoweringHandlers = new Dictionary<string, Froglet.Extensions.IFletLoweringHandler>(
            _loweringHandlers,
            StringComparer.Ordinal);
        return host;
    }

    private static void AddFunctionName(
        Dictionary<string, NativeFunctionDescriptor> functions,
        string name,
        NativeFunctionDescriptor descriptor)
    {
        if (!functions.TryAdd(name, descriptor))
            throw new InvalidOperationException($"Native function name '{name}' is already registered.");
    }

    private sealed record ModuleRegistration(IFletModule Module, bool ExposeGlobally);
}
