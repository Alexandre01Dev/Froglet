using Froglet.ProjectSystem;

namespace Froglet.Compilation.C;

/// <summary>
/// mimalloc, the other allocator of a native Froglet world (ThirdParty/mimalloc, Froglet/Native/froglet-rt-mem.h):
/// where its sources are, the compiler arguments that build the runtime on it, and which builds use it
/// (<see cref="Choose"/>). By default (<see cref="FletNativeAllocator.Auto"/>) a native executable built for Windows
/// uses mimalloc, faster there; a library and every other system use the C library's malloc, smaller at rest
/// (Docs/froglet/memory.md).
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

    /// <summary>The values of <c>allocator = …</c> in <c>project.pad</c>, as the diagnostic FLET1530 lists them.</summary>
    public const string ManifestValues = "auto, malloc or mimalloc";

    /// <summary>The manifest's spelling of an allocator (<c>auto</c>, <c>malloc</c>, <c>mimalloc</c>), or null.</summary>
    public static FletNativeAllocator? ParseManifestValue(string? value) => value switch
    {
        "auto" => FletNativeAllocator.Auto,
        "malloc" => FletNativeAllocator.Malloc,
        "mimalloc" => FletNativeAllocator.Mimalloc,
        _ => null
    };

    /// <summary>
    /// Whether a compiler's <c>-dumpmachine</c> triple (<c>FrogNativeTools.TargetAsync</c>) builds for Windows:
    /// MinGW's (<c>x86_64-w64-mingw32</c>, <c>x86_64-w64-windows-gnu</c>), MSVC's (<c>x86_64-pc-windows-msvc</c>) or
    /// Cygwin's. Without a triple, whether frog itself runs on Windows, which is where the compiler it found builds for.
    /// </summary>
    public static bool IsWindowsTarget(string? triple) => triple is null
        ? OperatingSystem.IsWindows()
        : triple.Contains("windows", StringComparison.OrdinalIgnoreCase) ||
          triple.Contains("mingw", StringComparison.OrdinalIgnoreCase) ||
          triple.Contains("cygwin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The allocator of one native build. The first that speaks wins: <c>--malloc malloc|mimalloc</c>
    /// (<paramref name="commandLine"/>; <c>system</c> is <c>malloc</c>'s old name), then <c>FROGLET_MIMALLOC</c>
    /// (<paramref name="environment"/>: <c>1</c> mimalloc, <c>0</c> malloc, anything else says nothing), then the
    /// manifest's <c>allocator</c> line, then <see cref="FletNativeAllocator.Auto"/>: mimalloc for an
    /// <see cref="FletNativeArtifact.Executable"/> built for Windows, malloc otherwise.
    /// </summary>
    /// <remarks>
    /// mimalloc that was asked for — on the command line, in the environment or in the manifest — but whose sources
    /// were not found is an error: the build would not be the one requested. Chosen by <c>auto</c>, it falls back to
    /// malloc, so that a frog without <c>mimalloc/</c> still builds every program.
    /// </remarks>
    public static FletAllocatorChoice Choose(
        string? commandLine,
        string? environment,
        FletNativeAllocator manifest,
        FletNativeArtifact artifact,
        bool windowsTarget,
        bool mimallocAvailable)
    {
        if (commandLine is not null && commandLine is not ("malloc" or "system" or "mimalloc"))
        {
            return new FletAllocatorChoice(FletNativeAllocator.Malloc, "--malloc",
                $"--malloc '{commandLine}' is not an allocator: malloc or mimalloc.");
        }
        (FletNativeAllocator requested, string source) = commandLine switch
        {
            "mimalloc" => (FletNativeAllocator.Mimalloc, "--malloc"),
            not null => (FletNativeAllocator.Malloc, "--malloc"),
            null => environment switch
            {
                "1" => (FletNativeAllocator.Mimalloc, "FROGLET_MIMALLOC=1"),
                "0" => (FletNativeAllocator.Malloc, "FROGLET_MIMALLOC=0"),
                _ => (manifest, manifest == FletNativeAllocator.Auto ? "auto" : "project.pad")
            }
        };
        if (requested == FletNativeAllocator.Auto)
        {
            bool fast = artifact == FletNativeArtifact.Executable && windowsTarget && mimallocAvailable;
            return new FletAllocatorChoice(fast ? FletNativeAllocator.Mimalloc : FletNativeAllocator.Malloc, source, null);
        }
        if (requested == FletNativeAllocator.Mimalloc && !mimallocAvailable)
        {
            return new FletAllocatorChoice(FletNativeAllocator.Malloc, source,
                $"{(source == "project.pad" ? "allocator = mimalloc" : source)}: mimalloc's sources were not found " +
                "(beside frog in mimalloc/, in FROGLET_MIMALLOC_DIR, or in the repository's ThirdParty/mimalloc).");
        }
        return new FletAllocatorChoice(requested, source, null);
    }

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

/// <summary>What a native build makes, for <see cref="FletCMimalloc.Choose"/>.</summary>
public enum FletNativeArtifact
{
    /// <summary>A program: <c>frog run --native</c>.</summary>
    Executable,

    /// <summary>A C library, static or shared: <c>frog build --lib</c>, which a host such as FrogLight loads.</summary>
    Library
}

/// <summary>
/// The allocator <see cref="FletCMimalloc.Choose"/> picked: <see cref="FletNativeAllocator.Malloc"/> or
/// <see cref="FletNativeAllocator.Mimalloc"/>, never <see cref="FletNativeAllocator.Auto"/>; what decided
/// (<c>--malloc</c>, <c>FROGLET_MIMALLOC=1</c>, <c>project.pad</c> or <c>auto</c>); and, when the request cannot be met,
/// why — the build then stops rather than use another allocator.
/// </summary>
public sealed record FletAllocatorChoice(FletNativeAllocator Allocator, string Source, string? Error)
{
    /// <summary>Whether the build compiles mimalloc in.</summary>
    public bool UsesMimalloc => Error is null && Allocator == FletNativeAllocator.Mimalloc;
}
