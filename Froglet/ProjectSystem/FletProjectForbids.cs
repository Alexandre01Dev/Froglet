namespace Froglet.ProjectSystem;

/// <summary>What one <c>forbid</c> line of a project manifest forbids.</summary>
public enum FletForbidKind
{
    /// <summary><c>forbid net fs</c>: a <see cref="FletCapabilities"/> name, for the project and every dependency.</summary>
    Capability,

    /// <summary><c>forbid module std.process</c>: a host module (and the modules under it), wherever it is reached.</summary>
    Module,

    /// <summary><c>forbid package left_pad</c>: a package, as a direct or a transitive dependency.</summary>
    Package
}

/// <summary>One forbidden name and the manifest line that forbids it.</summary>
/// <param name="Kind">What is forbidden.</param>
/// <param name="Name">The capability, module or package name.</param>
/// <param name="Line">The 1-based line of the manifest.</param>
/// <param name="Text">The statement as written, comment removed (<c>forbid net, fs</c>; <c>forbid net fs</c> in a line).</param>
public sealed record FletForbid(FletForbidKind Kind, string Name, int Line, string Text)
{
    /// <summary>
    /// The manifest's file name: <see cref="FletProjectManifest.DefaultFileName"/>, or
    /// <see cref="FletProjectManifest.LegacyFileName"/> while a project still has the old one.
    /// </summary>
    public string FileName { get; init; } = FletProjectManifest.DefaultFileName;

    /// <summary>Where it comes from, for messages: <c>line 4 of project.pad ('forbid net')</c>.</summary>
    public string Origin => $"line {Line} of {FileName} ('{Text}')";
}

/// <summary>
/// The project's <c>forbid</c> lines: capabilities, host modules and packages that neither the project's code nor any
/// of its dependencies, direct or transitive, may use. They are enforced where each can be seen first: <c>frog add</c>,
/// <c>frog install</c> and <c>frog update</c> refuse a package before downloading it, from the capabilities the registry
/// index carries (and again from the archive's manifest, before unpacking); the compiler refuses any code that reaches
/// what is forbidden, on every backend, because every build goes through the module graph (FLET1739, FLET1747).
/// Nothing lifts a <c>forbid</c> but editing the manifest: no command-line flag and no prompt grants a forbidden
/// capability. Only the root project's lines count; a dependency's own <c>forbid</c> lines are its own business when it
/// is built on its own.
/// </summary>
public sealed class FletProjectForbids
{
    public static FletProjectForbids None { get; } = new([]);

    internal FletProjectForbids(IReadOnlyList<FletForbid> entries)
    {
        Entries = entries;
    }

    /// <summary>Every forbidden name, in manifest order.</summary>
    public IReadOnlyList<FletForbid> Entries { get; }

    public bool IsEmpty => Entries.Count == 0;

    /// <summary>The forbidden capabilities, in documented order.</summary>
    public IReadOnlyList<string> Capabilities =>
        FletCapabilities.Normalize(Entries.Where(entry => entry.Kind == FletForbidKind.Capability).Select(entry => entry.Name));

    /// <summary>The line forbidding <paramref name="capability"/>, or null.</summary>
    public FletForbid? Capability(string capability) =>
        Entries.FirstOrDefault(entry => entry.Kind == FletForbidKind.Capability &&
                                        string.Equals(entry.Name, capability, StringComparison.Ordinal));

    /// <summary>
    /// The line forbidding host module <paramref name="moduleName"/>: one naming it, or a module it is under
    /// (<c>forbid module std.io</c> forbids <c>std.io.files</c>), or null. A line naming an older import path of a bundled
    /// module forbids that module (<c>forbid module http</c> forbids <c>std.http</c>).
    /// </summary>
    public FletForbid? Module(string moduleName) =>
        Entries.FirstOrDefault(entry => entry.Kind == FletForbidKind.Module &&
                                        (Covers(entry.Name, moduleName) ||
                                         Bundled.FletBundledCatalog.Shipped.ModuleOfAlias(entry.Name) is { } aliased &&
                                         Covers(aliased, moduleName)));

    private static bool Covers(string forbidden, string moduleName) =>
        string.Equals(forbidden, moduleName, StringComparison.Ordinal) ||
        moduleName.StartsWith(forbidden + ".", StringComparison.Ordinal);

    /// <summary>The line forbidding package <paramref name="name"/>, or null.</summary>
    public FletForbid? Package(string name) =>
        Entries.FirstOrDefault(entry => entry.Kind == FletForbidKind.Package &&
                                        string.Equals(entry.Name, name, StringComparison.Ordinal));

    /// <summary>The first line forbidding one of <paramref name="capabilities"/>, in documented order, or null.</summary>
    public FletForbid? FirstCapability(IEnumerable<string> capabilities)
    {
        foreach (string capability in FletCapabilities.Normalize(capabilities))
        {
            if (Capability(capability) is { } forbid)
                return forbid;
        }
        return null;
    }

    /// <summary>
    /// Why a package version may not enter the project, or null when it may: its name is forbidden, or it declares a
    /// forbidden capability. <paramref name="capabilities"/> is what the version declares (registry index or archive).
    /// </summary>
    public FletForbid? Refuses(string package, IEnumerable<string> capabilities) =>
        Package(package) ?? FirstCapability(capabilities);
}
