using Froglet.Runtime;

namespace Froglet.Hosting;

public sealed class FletHost
{
    private readonly object _nativeObjectGate = new();
    private readonly Dictionary<long, NativeObjectRegistration> _nativeObjectsByHandle = [];
    private readonly Dictionary<object, NativeObjectRegistration> _nativeObjectsByValue =
        new(ReferenceEqualityComparer.Instance);
    // Handles only ever grow. A released handle is never issued again, so a Froglet value still holding one fails to
    // resolve instead of silently reaching whatever object was registered after it.
    private long _lastNativeObjectHandle;
    private readonly IReadOnlyDictionary<string, NativeFunctionDescriptor> _functionsByName;
    private readonly NativeFunctionDescriptor[] _functionsById;
    private readonly IReadOnlyDictionary<(string TypeName, string Name), NativeMemberDescriptor> _membersByType;
    private readonly IReadOnlyDictionary<string, NativeMemberDescriptor[]> _membersByName;
    private readonly IReadOnlyDictionary<string, NativeTypeDescriptor> _nativeTypes;
    private readonly IReadOnlyDictionary<string, FletModuleInfo> _modules;
    private readonly IReadOnlyDictionary<string, NativeEventDescriptor> _eventsByName;
    private readonly IReadOnlyDictionary<string, FletFeatureManifest> _features;
    private readonly IReadOnlyDictionary<string, string> _moduleAliases;
    private readonly IReadOnlySet<string> _globalModules;

    internal FletHost(
        IReadOnlyDictionary<string, NativeFunctionDescriptor> functionsByName,
        NativeFunctionDescriptor[] functionsById,
        IReadOnlyDictionary<(string TypeName, string Name), NativeMemberDescriptor> membersByType,
        IReadOnlyDictionary<string, NativeMemberDescriptor[]> membersByName,
        IReadOnlyDictionary<string, NativeTypeDescriptor> nativeTypes,
        IReadOnlyDictionary<string, NativeEventDescriptor> eventsByName,
        IReadOnlyList<FletModuleInfo> modules,
        IReadOnlyDictionary<string, FletFeatureManifest> features,
        IReadOnlyDictionary<string, string> moduleAliases,
        IReadOnlySet<string>? globalModules = null)
    {
        _functionsByName = functionsByName;
        _functionsById = functionsById;
        _membersByType = membersByType;
        _membersByName = membersByName;
        _nativeTypes = nativeTypes;
        _eventsByName = eventsByName;
        _modules = modules.ToDictionary(module => module.Name, StringComparer.Ordinal);
        _features = features;
        _moduleAliases = moduleAliases;
        _globalModules = globalModules ?? new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>Modules registered with <c>exposeGlobally: true</c> on this host (such as <c>std</c>).</summary>
    public IReadOnlySet<string> GlobalModules => _globalModules;

    /// <summary>
    /// The host a worker's runtime runs on (FROGLET_SPEC.md §10.6): the same natives, modules and libraries, but no
    /// shared scheduler — the worker owns its queue and drains it on its own thread — a registry of native objects of
    /// its own, and, under a test clock, a test clock of its own that starts at the parent's time, so virtual time in a
    /// worker never moves the parent's.
    /// </summary>
    internal FletHost CreateWorkerHost() => new(
        _functionsByName,
        _functionsById,
        _membersByType,
        _membersByName,
        _nativeTypes,
        _eventsByName,
        _modules.Values.ToArray(),
        _features,
        _moduleAliases,
        _globalModules)
    {
        Packages = Packages,
        BundledLanguagePackages = BundledLanguagePackages,
        LoweringHandlers = LoweringHandlers,
        SourceModuleProviders = SourceModuleProviders,
        GeneratedModuleProviders = GeneratedModuleProviders,
        ManifestDirectiveProviders = ManifestDirectiveProviders,
        NativeLibraries = NativeLibraries,
        Analyzers = Analyzers,
        Scheduler = null,
        Clock = Clock.IsVirtual ? new FletTestClock(Clock.Now) : Clock,
        BuildTarget = BuildTarget,
        Target = Target,
        Platform = Platform,
        HostCapabilities = HostCapabilities,
        WorkerTier = WorkerTier
    };

    /// <summary>
    /// The host a plugin's machine runs on (std.plugins, Docs/froglet/plugins.md): the same natives and modules, the
    /// plugin's own <paramref name="grants"/>, no native library (a plugin never reaches <c>extern</c>), no scheduler
    /// and a registry of native objects of its own.
    /// </summary>
    internal FletHost CreatePluginHost(FletRuntimeGrants grants) => new(
        _functionsByName,
        _functionsById,
        _membersByType,
        _membersByName,
        _nativeTypes,
        _eventsByName,
        _modules.Values.ToArray(),
        _features,
        _moduleAliases,
        _globalModules)
    {
        Packages = Packages,
        LoweringHandlers = LoweringHandlers,
        SourceModuleProviders = SourceModuleProviders,
        GeneratedModuleProviders = GeneratedModuleProviders,
        NativeLibraries = null,
        Scheduler = null,
        Clock = Clock,
        BuildTarget = BuildTarget,
        Platform = Platform,
        HostCapabilities = HostCapabilities,
        WorkerTier = WorkerTier,
        Grants = grants
    };

    /// <summary>The platform programs compiled on this host are built for (<see cref="FletHostBuilder.ForTarget"/>).</summary>
    public FletBuildTarget BuildTarget { get; internal set; } = FletBuildTarget.Native;

    /// <summary>
    /// The platform programs compiled on this host are for (<see cref="FletHostBuilder.ForPlatform"/>,
    /// FROGLET_SPEC.md §15.4.2): code is generated for it, and the program of every platform the project targets is
    /// checked.
    /// </summary>
    public string Platform { get; internal set; } = FletPlatforms.DefaultFor(FletBuildTarget.Native);

    /// <summary>
    /// The target programs compiled on this host are selected for (FROGLET_SPEC.md §15.4.16): <c>native</c>,
    /// <c>web</c>, or <c>jvm</c> (<see cref="FletHostBuilder.ForJvm"/>, whose bytecode Tools/FletJvm compiles; the
    /// build target stays native).
    /// </summary>
    public string Target { get; internal set; } = FletPlatforms.Native;

    /// <summary>The (target, platform) pair of <see cref="FletPlatforms.Slots"/> this host's programs are selected for.</summary>
    public string Slot => FletPlatforms.SlotOf(Target, Platform);

    /// <summary>The host capabilities a project's <c>capability</c> lines may request (<see cref="FletHostBuilder.AddCapability"/>).</summary>
    public IReadOnlyList<string> HostCapabilities { get; internal set; } = Array.Empty<string>();

    /// <summary>Where the functions of workers execute, given to <see cref="FletHostBuilder.RunWorkersOn"/>.</summary>
    public FletWorkerTier WorkerTier { get; internal set; } = FletWorkerTier.VirtualMachine;

    /// <summary>The JSON language-extension packages installed on this host.</summary>
    public IReadOnlyList<Froglet.Extensions.FletPackage> Packages { get; internal set; } =
        Array.Empty<Froglet.Extensions.FletPackage>();

    /// <summary>
    /// The language extensions the toolchain's bundled packages ship (<c>Bundled/*/project.pad</c>, <c>extension = ...</c>),
    /// installed in every compilation on this host: <see cref="ProjectSystem.Bundled.FletBundledCatalog.Shipped"/>'s,
    /// unless <see cref="FletHostBuilder.UseBundledCatalog"/> gave another catalog.
    /// </summary>
    public IReadOnlyList<Froglet.Extensions.FletPackage> BundledLanguagePackages
    {
        get => _bundledLanguagePackages ??= ProjectSystem.Bundled.FletBundledCatalog.Shipped.LanguagePackages;
        internal set => _bundledLanguagePackages = value;
    }

    private IReadOnlyList<Froglet.Extensions.FletPackage>? _bundledLanguagePackages;

    /// <summary>The explicitly registered lowering handlers, by stable id.</summary>
    public IReadOnlyDictionary<string, Froglet.Extensions.IFletLoweringHandler> LoweringHandlers
    { get; internal set; } = new Dictionary<string, Froglet.Extensions.IFletLoweringHandler>(StringComparer.Ordinal);

    /// <summary>Source module providers by claimed file extension (case-insensitive, dot included).</summary>
    public IReadOnlyDictionary<string, IFletSourceModuleProvider> SourceModuleProviders { get; internal set; } =
        new Dictionary<string, IFletSourceModuleProvider>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Generated module providers by virtual module name.</summary>
    public IReadOnlyDictionary<string, IFletGeneratedModuleProvider> GeneratedModuleProviders { get; internal set; } =
        new Dictionary<string, IFletGeneratedModuleProvider>(StringComparer.Ordinal);

    /// <summary>Manifest directive providers, in registration order.</summary>
    public IReadOnlyList<Froglet.ProjectSystem.IFletManifestDirectiveProvider> ManifestDirectiveProviders
    { get; internal set; } = Array.Empty<Froglet.ProjectSystem.IFletManifestDirectiveProvider>();

    /// <summary>
    /// The native libraries <c>extern</c> functions may load, or <see langword="null"/> when this host has not
    /// opted in with <see cref="FletHostBuilder.AllowNativeLibraries"/>.
    /// </summary>
    public FletNativeLibraries? NativeLibraries { get; internal set; }

    /// <summary>
    /// The scheduler the host drains, given to <see cref="FletHostBuilder.UseScheduler"/>, or null when each runtime
    /// keeps a queue of its own and runs it before an entry point returns.
    /// </summary>
    public IFletScheduler? Scheduler { get; internal set; }

    /// <summary>
    /// The clock behind <c>now()</c> and <c>sleep(duration)</c>, given to <see cref="FletHostBuilder.UseClock"/>;
    /// real time unless the host chose a <see cref="FletTestClock"/>.
    /// </summary>
    public FletClock Clock { get; internal set; } = FletClock.System;

    /// <summary>
    /// What the running program may reach of the network, the files and the environment, given to
    /// <see cref="FletHostBuilder.UseGrants"/>; <see cref="FletRuntimeGrants.Unrestricted"/> unless the host chose.
    /// The host modules check it where each operation is done, on the VM and on IL alike.
    /// </summary>
    public FletRuntimeGrants Grants { get; internal set; } = FletRuntimeGrants.Unrestricted;

    /// <summary>Whether Froglet code on this host may declare and call <c>extern</c> functions.</summary>
    public bool AllowsNativeLibraries => NativeLibraries is not null;

    /// <summary>Host-registered analyzers, in deterministic registration order.</summary>
    public IReadOnlyList<IFletAnalyzer> Analyzers { get; internal set; } = Array.Empty<IFletAnalyzer>();

    /// <summary>Generated modules keyed by provider and root, reused while their input hash is unchanged.</summary>
    internal FletGeneratedModuleCache GeneratedModules { get; } = new();

    public bool TryResolveFunction(string name, out NativeFunctionDescriptor? descriptor) =>
        _functionsByName.TryGetValue(name, out descriptor);

    /// <summary>
    /// Calls a native function by its qualified name, as the virtual machine does for a program it runs: an
    /// exception from the function is FLET3001, an unknown name or an argument count out of range is FLET9001.
    /// For an embedder whose program runs apart from the host (a game's native mod, whose calls come over a pipe).
    /// The call has no runtime to lend, so a function that builds a collection is not one to call this way.
    /// </summary>
    public FletCallResult InvokeFunction(string qualifiedName, ReadOnlySpan<FletValue> arguments, string filePath = "")
    {
        if (!_functionsByName.TryGetValue(qualifiedName, out NativeFunctionDescriptor? function) ||
            function.IsGlobalValue || function.IsConstructor)
            return FletCallResult.Failure("FLET9001", $"'{qualifiedName}' is not a function of this host.");
        if (arguments.Length < function.MinimumArguments || arguments.Length > function.MaximumArguments)
            return FletCallResult.Failure("FLET9001", $"'{qualifiedName}' takes {function.MinimumArguments} to " +
                $"{function.MaximumArguments} argument(s), not {arguments.Length}.");
        FletCallContext context = new(this, filePath, default);
        try
        {
            return function.Implementation(ref context, arguments);
        }
        catch (Exception exception)
        {
            return FletCallResult.Failure("FLET3001", $"Native function '{qualifiedName}' failed: {exception.Message}");
        }
    }

    /// <summary>Gets the documented native functions registered by a module.</summary>
    public IReadOnlyList<NativeFunctionDescriptor> GetFunctionsForModule(string moduleName) =>
        _functionsById
            .Where(function =>
                string.Equals(function.ModuleName, CanonicalModuleName(moduleName), StringComparison.Ordinal))
            .ToArray();

    /// <summary>How many native functions are registered: the bound of a descriptor id.</summary>
    internal int GetFunctionCount() => _functionsById.Length;

    public NativeFunctionDescriptor GetFunction(int id)
    {
        if ((uint)id >= (uint)_functionsById.Length)
            throw new ArgumentOutOfRangeException(nameof(id));

        return _functionsById[id];
    }

    public bool TryResolveMember(
        string typeName,
        string name,
        out NativeMemberDescriptor? descriptor) =>
        _membersByType.TryGetValue((typeName, name), out descriptor);

    public IReadOnlyList<NativeMemberDescriptor> GetMemberCandidates(string name) =>
        _membersByName.TryGetValue(name, out NativeMemberDescriptor[]? members)
            ? members
            : Array.Empty<NativeMemberDescriptor>();

    /// <summary>Gets the documented native properties and methods registered by a module.</summary>
    public IReadOnlyList<NativeMemberDescriptor> GetMembersForModule(string moduleName) =>
        _membersByType.Values
            .Where(member => string.Equals(member.ModuleName, CanonicalModuleName(moduleName), StringComparison.Ordinal))
            .OrderBy(member => member.TypeName, StringComparer.Ordinal)
            .ThenBy(member => member.Name, StringComparer.Ordinal)
            .ToArray();

    public bool IsKnownType(string typeName) =>
        Froglet.Runtime.FletTypeFacts.IsBuiltIn(typeName) || _nativeTypes.ContainsKey(typeName);

    /// <summary>Gets the native types declared by a module, including empty types.</summary>
    public IReadOnlyList<NativeTypeDescriptor> GetTypesForModule(string moduleName) =>
        _nativeTypes.Values
            .Where(type => string.Equals(type.ModuleName, CanonicalModuleName(moduleName), StringComparison.Ordinal))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToArray();

    public bool TryGetModuleInfo(string moduleName, out FletModuleInfo? moduleInfo) =>
        _modules.TryGetValue(CanonicalModuleName(moduleName), out moduleInfo);

    /// <summary>
    /// The module an import path names on this host: itself, or for the older path of a renamed bundled module the
    /// module it stands for (<c>http</c> → <c>std.http</c>, Docs/DESIGN-BUNDLED-PACKAGES.md §4.3).
    /// </summary>
    public string CanonicalModuleName(string moduleName) =>
        _moduleAliases.GetValueOrDefault(moduleName, moduleName);

    /// <summary>The older import paths this host resolves, with the module each stands for.</summary>
    public IReadOnlyDictionary<string, string> ModuleAliases => _moduleAliases;

    public IReadOnlyList<FletModuleInfo> Modules => _modules.Values
        .OrderBy(module => module.Name, StringComparer.Ordinal)
        .ToArray();

    public bool TryResolveEvent(string name, out NativeEventDescriptor? descriptor) =>
        _eventsByName.TryGetValue(name, out descriptor);

    public bool TryGetFeatureManifest(string name, out FletFeatureManifest? manifest) =>
        _features.TryGetValue(name, out manifest);

    public IReadOnlyList<FletFeatureManifest> Features => _features.Values
        .OrderBy(feature => feature.Name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>Whether a native type's values are values of another native type too (its declared supertypes).</summary>
    public bool IsNativeSubtype(string typeName, string supertypeName) =>
        _nativeTypes.TryGetValue(typeName, out NativeTypeDescriptor? descriptor) &&
        descriptor.Supertypes.Contains(supertypeName, StringComparer.Ordinal);

    internal FletValue RegisterNativeObject<T>(string typeName, T value) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(value);
        if (!_nativeTypes.TryGetValue(typeName, out NativeTypeDescriptor? descriptor) ||
            !descriptor.IsObjectBacked)
        {
            throw new InvalidOperationException($"Native object type '{typeName}' is not registered.");
        }
        if (!descriptor.AcceptsObject(value))
        {
            throw new InvalidOperationException(
                $"CLR value '{typeof(T).FullName}' is not valid for native object type '{typeName}'.");
        }

        lock (_nativeObjectGate)
        {
            if (_nativeObjectsByValue.TryGetValue(value, out NativeObjectRegistration? existing))
            {
                if (!string.Equals(existing.TypeName, typeName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"The CLR object is already registered as native type '{existing.TypeName}'.");
                }
                return FletValue.FromNativeObject(typeName, existing.Handle);
            }

            long handle = checked(++_lastNativeObjectHandle);
            NativeObjectRegistration registration = new(typeName, handle, value);
            _nativeObjectsByHandle.Add(handle, registration);
            _nativeObjectsByValue.Add(value, registration);
            return FletValue.FromNativeObject(typeName, handle);
        }
    }

    internal T ResolveNativeObject<T>(string typeName, FletValue value) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        if (value.Kind != FletValueKind.NativeObject ||
            !string.Equals(value.NativeTypeName, typeName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Expected native object type '{typeName}'.");
        }

        lock (_nativeObjectGate)
        {
            if (!_nativeObjectsByHandle.TryGetValue(value.AsNativeHandle(), out NativeObjectRegistration? entry) ||
                !string.Equals(entry.TypeName, typeName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Native object handle '{value.AsNativeHandle()}' is not registered for type '{typeName}'.");
            }
            return entry.Value as T ?? throw new InvalidOperationException(
                $"Native object type '{typeName}' is not compatible with CLR type '{typeof(T).FullName}'.");
        }
    }

    /// <summary>How many CLR objects are registered as native objects right now.</summary>
    /// <remarks>
    /// A registration keeps its object alive for as long as it lasts, because a Froglet value holds only the
    /// handle. An object the host no longer needs is dropped with <see cref="ReleaseNativeObject(object)"/>.
    /// </remarks>
    public int NativeObjectCount
    {
        get
        {
            lock (_nativeObjectGate)
            {
                return _nativeObjectsByHandle.Count;
            }
        }
    }

    /// <summary>
    /// Drops the registration of a CLR object, so the host stops keeping it alive. Froglet values that still hold
    /// its handle fail to resolve from now on. Registering the same object again issues a new handle. The object
    /// itself is left alone: the host owns it, disposal included.
    /// </summary>
    /// <returns>Whether the object was registered.</returns>
    public bool ReleaseNativeObject(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (_nativeObjectGate)
        {
            if (!_nativeObjectsByValue.Remove(value, out NativeObjectRegistration? registration))
                return false;
            _nativeObjectsByHandle.Remove(registration.Handle);
            return true;
        }
    }

    /// <summary>
    /// Drops the registration a Froglet native-object value refers to, such as the argument of a
    /// <c>destroy</c> function. A value of another type, or a handle already released, releases nothing.
    /// </summary>
    /// <returns>Whether a registration was dropped.</returns>
    public bool ReleaseNativeObject(FletValue value)
    {
        if (value.Kind != FletValueKind.NativeObject)
            return false;
        lock (_nativeObjectGate)
        {
            if (!_nativeObjectsByHandle.TryGetValue(value.AsNativeHandle(), out NativeObjectRegistration? registration) ||
                !string.Equals(registration.TypeName, value.NativeTypeName, StringComparison.Ordinal))
            {
                return false;
            }

            _nativeObjectsByHandle.Remove(registration.Handle);
            _nativeObjectsByValue.Remove(registration.Value);
            return true;
        }
    }

    /// <summary>Gets the native events registered by a module.</summary>
    public IReadOnlyList<NativeEventDescriptor> GetEventsForModule(string moduleName) =>
        _eventsByName.Values
            .Where(eventDescriptor =>
                string.Equals(eventDescriptor.ModuleName, CanonicalModuleName(moduleName), StringComparison.Ordinal))
            .OrderBy(eventDescriptor => eventDescriptor.Name, StringComparer.Ordinal)
            .ToArray();

    private sealed record NativeObjectRegistration(string TypeName, long Handle, object Value);
}

/// <summary>Thread-safe memo of generated module results by (module, root directory, input hash).</summary>
internal sealed class FletGeneratedModuleCache
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string ModuleName, string Root), (string Hash, FletGeneratedModuleResult Result)>
        _entries = [];

    public FletGeneratedModuleResult GetOrGenerate(
        string moduleName,
        string? root,
        string contentHash,
        Func<FletGeneratedModuleResult> generate)
    {
        (string, string) key = (moduleName, root ?? string.Empty);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out (string Hash, FletGeneratedModuleResult Result) cached) &&
                string.Equals(cached.Hash, contentHash, StringComparison.Ordinal))
            {
                return cached.Result;
            }
        }

        FletGeneratedModuleResult result = generate();
        lock (_gate)
        {
            _entries[key] = (contentHash, result);
        }
        return result;
    }
}

/// <summary>Where the function a worker runs executes (<see cref="FletHostBuilder.RunWorkersOn"/>).</summary>
public enum FletWorkerTier
{
    /// <summary>On the worker's own virtual machine.</summary>
    VirtualMachine,

    /// <summary>On typed IL when the function lowers there, else on the worker's virtual machine.</summary>
    TypedIl
}
