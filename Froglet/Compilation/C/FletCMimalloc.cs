namespace Froglet.Compilation.C;

/// <summary>
/// mimalloc, the optional allocator of a native Froglet world (ThirdParty/mimalloc, Froglet/Native/froglet-rt-mem.h):
/// where its sources are, and the compiler arguments that build the runtime on it. The default is the C library's
/// malloc, measured smaller at rest on Linux and Windows (Docs/froglet/memory.md); mimalloc is asked for.
/// </summary>
/// <remarks>
/// <para>
/// The sources are not embedded in this assembly — 1.5 MB that a browser build of Froglet would download for
/// nothing. They are found beside the tool (<c>&lt;tool&gt;/mimalloc</c>, which FrogCli and the tests copy there), in
/// <c>FROGLET_MIMALLOC_DIR</c>, or in the repository the tool runs from (<c>ThirdParty/mimalloc</c>). Where none is
/// found, a build uses the C library's <c>malloc</c>, which is what <c>-DFROGLET_SYSTEM_MALLOC</c> asks for anyway:
/// the runtime is the same, a world is only not given back in one piece.
/// </para>
/// <para>
/// mimalloc is compiled as its own single-file build, <c>src/static.c</c>, on the same command line as the runtime:
/// one more translation unit, about 3.5 s with gcc at -O2, 250 KB of code before the linker drops what is unused.
/// </para>
/// </remarks>
public static class FletCMimalloc
{
    /// <summary>The vendored version (ThirdParty/mimalloc/README-FROGLET.md).</summary>
    public const string Version = "3.7.2";

    /// <summary>The folder holding mimalloc's <c>include/</c> and <c>src/</c>, or null when none was found.</summary>
    public static string? SourceDirectory { get; } = Find();

    /// <summary>Whether a native build can use mimalloc here.</summary>
    public static bool IsAvailable => SourceDirectory is not null;

    /// <summary>
    /// What to add to a compiler command that builds the runtime (froglet-rt.c, or a library's one unit) so that its
    /// worlds live on mimalloc heaps: the macro, mimalloc's release mode, its symbols kept out of a library's exports,
    /// its headers and its single-file build. Empty when mimalloc was not found.
    /// </summary>
    public static IReadOnlyList<string> CompilerArguments() => SourceDirectory is { } directory
        ?
        [
            "-DFROGLET_MIMALLOC", "-DMI_BUILD_RELEASE", "-Dmi_decl_export=",
            "-I", Path.Combine(directory, "include"),
            Path.Combine(directory, "src", "static.c")
        ]
        : [];

    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("FROGLET_MIMALLOC_DIR") is { Length: > 0 } configured)
            return IsSourceTree(configured) ? Path.GetFullPath(configured) : null;
        string beside = Path.Combine(AppContext.BaseDirectory, "mimalloc");
        if (IsSourceTree(beside))
            return beside;
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "ThirdParty", "mimalloc");
            if (IsSourceTree(candidate))
                return candidate;
        }
        return null;
    }

    private static bool IsSourceTree(string directory) =>
        File.Exists(Path.Combine(directory, "src", "static.c")) &&
        File.Exists(Path.Combine(directory, "include", "mimalloc.h"));
}
