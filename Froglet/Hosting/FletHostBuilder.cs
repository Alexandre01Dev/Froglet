namespace Froglet.Hosting;

public sealed class FletHostBuilder
{
    private readonly List<ModuleRegistration> _modules = [];
    private readonly List<FletFeatureManifest> _features = [];
    private readonly List<Froglet.Extensions.FletPackage> _packages = [];
    private readonly Dictionary<string, Froglet.Extensions.IFletLoweringHandler> _loweringHandlers =
        new(StringComparer.Ordinal);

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
        List<FletModuleInfo> moduleInfos = [];
        Dictionary<string, NativeEventDescriptor> eventsByName = new(StringComparer.Ordinal);
        Dictionary<string, FletFeatureManifest> features = new(StringComparer.Ordinal);

        foreach (FletFeatureManifest feature in _features)
        {
            if (!features.TryAdd(feature.Name, feature))
                throw new InvalidOperationException($"Feature manifest '{feature.Name}' is already registered.");
        }

        foreach (ModuleRegistration registration in _modules)
        {
            IFletModule module = registration.Module;
            if (!moduleNames.Add(module.Info.Name))
                throw new InvalidOperationException($"Module '{module.Info.Name}' is already registered.");
            moduleInfos.Add(module.Info);

            FletModuleBuilder builder = new(module.Info);
            module.Register(builder);

            foreach (FletModuleBuilder.PendingNativeType type in builder.Types)
            {
                NativeTypeDescriptor descriptor = new(
                    module.Info.Name,
                    type.Name,
                    type.Summary,
                    type.ObjectAdapter);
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
                    function.DeclaringTypeName);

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
            features);
        host.Packages = _packages.ToArray();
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
