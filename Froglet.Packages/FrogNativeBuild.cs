using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A program a build runs (a C compiler, cargo), and where its path came from, for messages.</summary>
/// <param name="Path">The absolute path of the executable.</param>
/// <param name="Origin">How it was chosen: <c>--cc</c>, <c>FROGLET_CC</c>, <c>CC</c>, <c>PATH</c>…</param>
public sealed record FrogTool(string Path, string Origin)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>One native library to build from the sources a package carries.</summary>
/// <param name="Owner">The package (or the project itself) as people read it, for messages.</param>
/// <param name="Source">The declaration.</param>
/// <param name="PackageRoot">The absolute folder the declaration's paths are relative to.</param>
/// <param name="OutputPath">The absolute path the library will have once installed (macOS records it in the file).</param>
/// <param name="BuildDirectory">A folder kept between builds (cargo's target directory lives there).</param>
/// <param name="Frozen">The install is <c>--frozen</c>: cargo is held to the crate's own <c>Cargo.lock</c> too.</param>
/// <param name="AllowNetwork">
/// cargo may download the crates the wrapper's <c>Cargo.lock</c> pins (the user passed <c>--allow-network-build</c> or
/// said yes); otherwise it builds <c>--offline</c>.
/// </param>
public sealed record FrogNativeBuildRequest(
    string Owner,
    FletNativeSource Source,
    string PackageRoot,
    string OutputPath,
    string BuildDirectory,
    bool Frozen = false,
    bool AllowNetwork = false);

/// <summary>One program run of a build, with its exact argument list.</summary>
public sealed record FrogNativeBuildStep(FrogTool Tool, IReadOnlyList<string> Arguments);

/// <summary>A prepared build: the exact commands, and what decides whether an earlier build can be reused.</summary>
/// <param name="Steps">The commands, in order (compile each file, then link; or one cargo run).</param>
/// <param name="Stamp">A hash of each tool's identity and version, the flags and every input file.</param>
/// <param name="Inputs">The source files compiled or the crate's manifest, absolute.</param>
public sealed record FrogNativeBuildPlan(IReadOnlyList<FrogNativeBuildStep> Steps, string Stamp, IReadOnlyList<string> Inputs)
{
    /// <summary>The tool of the last step: the linker driver, or cargo.</summary>
    public FrogTool Tool => Steps[^1].Tool;
}

/// <summary>A finished build.</summary>
/// <param name="StagedFile">The built library, in the staging folder, ready to be moved to its output path.</param>
/// <param name="Summary">One line for people: what was built with what.</param>
/// <param name="Warnings">What the compiler or cargo printed as warnings.</param>
public sealed record FrogNativeBuildResult(string StagedFile, string Summary, IReadOnlyList<string> Warnings);

/// <summary>
/// Builds a native library from sources (C files, a Rust crate). The package library never starts a process itself
/// (installing runs no code), so a host that wants builds hands one of these to the installer
/// (<see cref="FrogNativeOptions.Builder"/>); <c>frog</c> uses <c>Froglet.Packages.Native.FrogNativeBuilder</c>.
/// Without one, a package that must be built is refused with a message saying so.
/// </summary>
public interface IFrogNativeBuilder
{
    /// <summary>
    /// The exact command for <paramref name="request"/>, writing into <paramref name="staging"/>, without running
    /// anything but the tool's <c>--version</c>: its stamp decides whether the library already in place is reused.
    /// </summary>
    Task<FrogNativeBuildPlan> PlanAsync(FrogNativeBuildRequest request, string staging, CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="plan"/>; the library ends up in <paramref name="staging"/>.</summary>
    Task<FrogNativeBuildResult> BuildAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan, string staging,
        CancellationToken cancellationToken);
}
