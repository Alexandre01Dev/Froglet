namespace Froglet.Hosting;

public sealed class FletHost
{
    private readonly IReadOnlyDictionary<string, NativeFunctionDescriptor> _functionsByName;
    private readonly NativeFunctionDescriptor[] _functionsById;
    private readonly IReadOnlyDictionary<(string TypeName, string Name), NativeMemberDescriptor> _membersByType;
    private readonly IReadOnlyDictionary<string, NativeMemberDescriptor[]> _membersByName;
    private readonly IReadOnlySet<string> _nativeTypeNames;
    private readonly IReadOnlyDictionary<string, FletModuleInfo> _modules;
    private readonly IReadOnlyDictionary<string, NativeEventDescriptor> _eventsByName;
    private readonly IReadOnlyDictionary<string, FletFeatureManifest> _features;

    internal FletHost(
        IReadOnlyDictionary<string, NativeFunctionDescriptor> functionsByName,
        NativeFunctionDescriptor[] functionsById,
        IReadOnlyDictionary<(string TypeName, string Name), NativeMemberDescriptor> membersByType,
        IReadOnlyDictionary<string, NativeMemberDescriptor[]> membersByName,
        IReadOnlySet<string> nativeTypeNames,
        IReadOnlyDictionary<string, NativeEventDescriptor> eventsByName,
        IReadOnlyList<FletModuleInfo> modules,
        IReadOnlyDictionary<string, FletFeatureManifest> features)
    {
        _functionsByName = functionsByName;
        _functionsById = functionsById;
        _membersByType = membersByType;
        _membersByName = membersByName;
        _nativeTypeNames = nativeTypeNames;
        _eventsByName = eventsByName;
        _modules = modules.ToDictionary(module => module.Name, StringComparer.Ordinal);
        _features = features;
    }

    public bool TryResolveFunction(string name, out NativeFunctionDescriptor? descriptor) =>
        _functionsByName.TryGetValue(name, out descriptor);

    /// <summary>Gets the documented native functions registered by a module.</summary>
    public IReadOnlyList<NativeFunctionDescriptor> GetFunctionsForModule(string moduleName) =>
        _functionsById
            .Where(function => string.Equals(function.ModuleName, moduleName, StringComparison.Ordinal))
            .ToArray();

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
            .Where(member => string.Equals(member.ModuleName, moduleName, StringComparison.Ordinal))
            .OrderBy(member => member.TypeName, StringComparer.Ordinal)
            .ThenBy(member => member.Name, StringComparer.Ordinal)
            .ToArray();

    public bool IsKnownType(string typeName) =>
        Froglet.Runtime.FletTypeFacts.IsBuiltIn(typeName) || _nativeTypeNames.Contains(typeName);

    public bool TryGetModuleInfo(string moduleName, out FletModuleInfo? moduleInfo) =>
        _modules.TryGetValue(moduleName, out moduleInfo);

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

    /// <summary>Gets the native events registered by a module.</summary>
    public IReadOnlyList<NativeEventDescriptor> GetEventsForModule(string moduleName) =>
        _eventsByName.Values
            .Where(eventDescriptor => string.Equals(eventDescriptor.ModuleName, moduleName, StringComparison.Ordinal))
            .OrderBy(eventDescriptor => eventDescriptor.Name, StringComparer.Ordinal)
            .ToArray();
}
