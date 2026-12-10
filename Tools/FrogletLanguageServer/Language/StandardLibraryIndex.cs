using Froglet.Hosting;

namespace Froglet.LanguageServer.Language;

/// <summary>A name the host makes available to every Froglet program.</summary>
public sealed record LibraryEntry(
    string Name,
    string ModuleName,
    LibraryEntryKind Kind,
    string Signature,
    string? Summary,
    string? ReturnTypeName,
    string? DeclaringTypeName);

/// <summary>What a <see cref="LibraryEntry"/> denotes.</summary>
public enum LibraryEntryKind
{
    Function,
    Method,
    Property,
    Type,
    Event,
    Module,
}

/// <summary>
/// The host's native surface, flattened once into something completion and hover can search.
/// </summary>
/// <remarks>
/// Built from the live <see cref="FletHost"/> rather than from generated <c>.fleti</c> files
/// on disk. That is the whole point of replacing the plugins' own indexing: what the editor
/// offers is what the compiler will actually accept, with no generation step in between that
/// could be stale.
/// </remarks>
public sealed class StandardLibraryIndex
{
    private StandardLibraryIndex(
        IReadOnlyList<LibraryEntry> globals,
        IReadOnlyDictionary<string, IReadOnlyList<LibraryEntry>> membersByType,
        IReadOnlyList<LibraryEntry> modules,
        IReadOnlySet<string> globalModules,
        IReadOnlyDictionary<string, string> moduleAliases)
    {
        Globals = globals;
        MembersByType = membersByType;
        Modules = modules;
        GlobalModules = globalModules;
        ModuleAliases = moduleAliases;
    }

    /// <summary>Functions, types and events callable without qualification.</summary>
    public IReadOnlyList<LibraryEntry> Globals { get; }

    /// <summary>Members, keyed by the name of the type that declares them.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<LibraryEntry>> MembersByType { get; }

    /// <summary>The modules the host exposes.</summary>
    public IReadOnlyList<LibraryEntry> Modules { get; }

    /// <summary>Modules exposed globally by the host without an explicit import or include.</summary>
    public IReadOnlySet<string> GlobalModules { get; }

    /// <summary>Aliases mapped to canonical module names (e.g. <c>json</c> -&gt; <c>std.json</c>).</summary>
    public IReadOnlyDictionary<string, string> ModuleAliases { get; }

    public static StandardLibraryIndex Build(FletHost host)
    {
        List<LibraryEntry> globals = [];
        List<LibraryEntry> modules = [];
        Dictionary<string, List<LibraryEntry>> members = new(StringComparer.Ordinal);

        foreach (FletModuleInfo module in host.Modules)
        {
            modules.Add(new LibraryEntry(
                module.Name, module.Name, LibraryEntryKind.Module, module.Name, null, null, null));

            foreach (NativeFunctionDescriptor function in host.GetFunctionsForModule(module.Name))
            {
                globals.Add(new LibraryEntry(
                    function.Name,
                    function.ModuleName,
                    LibraryEntryKind.Function,
                    function.Signature,
                    function.Summary,
                    function.ReturnTypeName,
                    function.DeclaringTypeName));
            }

            foreach (NativeTypeDescriptor type in host.GetTypesForModule(module.Name))
            {
                globals.Add(new LibraryEntry(
                    type.Name, type.ModuleName, LibraryEntryKind.Type, type.Name, type.Summary, null, null));
            }

            foreach (NativeMemberDescriptor member in host.GetMembersForModule(module.Name))
            {
                LibraryEntry entry = new(
                    member.Name,
                    member.ModuleName,
                    member.Kind == NativeMemberKind.Property ? LibraryEntryKind.Property : LibraryEntryKind.Method,
                    member.Signature,
                    member.Summary,
                    member.ReturnTypeName,
                    member.TypeName);

                if (!members.TryGetValue(member.TypeName, out List<LibraryEntry>? list))
                    members[member.TypeName] = list = [];

                list.Add(entry);
            }

            foreach (NativeEventDescriptor @event in host.GetEventsForModule(module.Name))
            {
                globals.Add(new LibraryEntry(
                    @event.Name, module.Name, LibraryEntryKind.Event, @event.Name, null, null, null));
            }
        }

        return new StandardLibraryIndex(
            globals,
            members.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<LibraryEntry>)pair.Value,
                StringComparer.Ordinal),
            modules,
            host.GlobalModules,
            host.ModuleAliases);
    }

    /// <summary>Finds a global by name, or <see langword="null"/>.</summary>
    public LibraryEntry? FindGlobal(string name) =>
        Globals.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));

    /// <summary>Finds any member with this name, across every type that declares one.</summary>
    public LibraryEntry? FindAnyMember(string name)
    {
        foreach (IReadOnlyList<LibraryEntry> entries in MembersByType.Values)
        {
            LibraryEntry? match = entries
                .FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));

            if (match is not null)
                return match;
        }

        return null;
    }
}
