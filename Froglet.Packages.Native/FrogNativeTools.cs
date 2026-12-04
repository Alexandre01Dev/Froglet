using System.Diagnostics;
using System.Text;
using Froglet.Packages;

namespace Froglet.Packages.Native;

/// <summary>
/// Finds the external programs frog builds with, the same way for <c>frog run --native</c> and for native libraries
/// built from sources: the C compiler is <c>--cc</c>, else <c>FROGLET_CC</c>, else <c>CC</c>, else the first of
/// clang, gcc and cc on <c>PATH</c>; cargo is <c>--cargo</c>, else <c>cargo</c> on <c>PATH</c>, else
/// <c>~/.cargo/bin/cargo</c>. A program named explicitly (<c>--cc</c>, <c>FROGLET_CC</c>, <c>--cargo</c>) that does
/// not exist is an error naming it, never a silent fallback to another one.
/// </summary>
public static class FrogNativeTools
{
    public const string CompilerVariable = "FROGLET_CC";

    /// <summary>The C compiler, or null when none was found; throws when an explicitly named one is missing.</summary>
    public static FrogTool? FindCCompiler(string? explicitCompiler = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitCompiler))
            return new FrogTool(ResolveNamed(explicitCompiler, "--cc"), "--cc");
        if (Environment.GetEnvironmentVariable(CompilerVariable) is { Length: > 0 } configured)
            return new FrogTool(ResolveNamed(configured, CompilerVariable), CompilerVariable);
        if (Environment.GetEnvironmentVariable("CC") is { Length: > 0 } cc && ResolveExecutable(cc) is { } ccPath)
            return new FrogTool(ccPath, "CC");
        foreach (string candidate in (string[])["clang", "gcc", "cc"])
        {
            if (ResolveExecutable(candidate) is { } path)
                return new FrogTool(path, "PATH");
        }
        return null;
    }

    public const string CxxCompilerVariable = "FROGLET_CXX";

    /// <summary>
    /// The C++ compiler: <c>--cxx</c>, else <c>FROGLET_CXX</c>, else <c>CXX</c>, else the C++ driver next to the C
    /// compiler (<c>clang</c> → <c>clang++</c>, <c>gcc</c> → <c>g++</c>), else the first of clang++, g++ and c++ on PATH.
    /// </summary>
    public static FrogTool? FindCxxCompiler(string? explicitCompiler = null, FrogTool? cCompiler = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitCompiler))
            return new FrogTool(ResolveNamed(explicitCompiler, "--cxx"), "--cxx");
        if (Environment.GetEnvironmentVariable(CxxCompilerVariable) is { Length: > 0 } configured)
            return new FrogTool(ResolveNamed(configured, CxxCompilerVariable), CxxCompilerVariable);
        if (Environment.GetEnvironmentVariable("CXX") is { Length: > 0 } cxx && ResolveExecutable(cxx) is { } cxxPath)
            return new FrogTool(cxxPath, "CXX");
        if (cCompiler is not null)
        {
            string name = Path.GetFileNameWithoutExtension(cCompiler.Path);
            string? sibling = name switch
            {
                "clang" => "clang++",
                "gcc" => "g++",
                "cc" => "c++",
                _ when name.StartsWith("clang-", StringComparison.Ordinal) => "clang++" + name["clang".Length..],
                _ => null
            };
            string? path = sibling is null ? null : Path.Combine(Path.GetDirectoryName(cCompiler.Path)!, sibling +
                (OperatingSystem.IsWindows() ? ".exe" : ""));
            if (path is not null && File.Exists(path))
                return new FrogTool(path, "next to " + cCompiler.Name);
        }
        foreach (string candidate in (string[])["clang++", "g++", "c++"])
        {
            if (ResolveExecutable(candidate) is { } path)
                return new FrogTool(path, "PATH");
        }
        return null;
    }

    /// <summary>Whether a compiler is clang (Apple's or LLVM's), from its <c>--version</c> line.</summary>
    public static bool IsClang(string versionLine) => versionLine.Contains("clang", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The machine a C or C++ compiler builds for, as it prints it for <c>-dumpmachine</c>: <c>x86_64-w64-mingw32</c>
    /// (MinGW's gcc), <c>x86_64-w64-windows-gnu</c> (clang for MinGW), <c>x86_64-pc-windows-msvc</c>,
    /// <c>x86_64-linux-gnu</c>; null when it says nothing. gcc and clang both answer it.
    /// </summary>
    public static async Task<string?> TargetAsync(string compiler, CancellationToken cancellationToken = default)
    {
        try
        {
            FrogProcessResult result = await FrogProcess.RunAsync(compiler, ["-dumpmachine"], Path.GetTempPath(),
                TimeSpan.FromSeconds(30), null, cancellationToken).ConfigureAwait(false);
            string line = result.Output.Split('\n', 2)[0].Trim();
            return result.ExitCode == 0 && line.Length > 0 ? line : null;
        }
        catch (FrogPackageException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="target"/> (<see cref="TargetAsync"/>) is MinGW's: Windows with the GNU runtime.</summary>
    public static bool IsMinGw(string? target) =>
        target is not null && (target.Contains("-mingw", StringComparison.OrdinalIgnoreCase) ||
                               target.Contains("-windows-gnu", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// What ends the link of a library or a program frog builds: <paramref name="libraries"/>, the libraries its code
    /// calls, and for a MinGW target (gcc, or clang for MinGW) <c>-static</c>. A MinGW toolchain otherwise links its own
    /// runtime dynamically (<c>libgcc_s_seh-1.dll</c>, which needs <c>libwinpthread-1.dll</c>; <c>libstdc++-6.dll</c>
    /// for C++), and Windows looks for those DLLs beside the binary, in System32 and on PATH, so the binary loads only
    /// where MinGW or Git's mingw64 happens to be on PATH (error 126 elsewhere), or where another DLL loaded them first.
    /// Linked in, they cost a few hundred kilobytes and cannot clash with another copy in the process; the binary needs
    /// the system's DLLs only, wherever it is moved. The libraries the code calls stay dynamic: <c>-Wl,-Bdynamic</c>
    /// before them, <c>-Wl,-Bstatic</c> after for the toolchain's own, which the driver appends last. Any other
    /// target (MSVC's, macOS, Linux) links as before.
    /// </summary>
    /// <example>
    /// <code>
    /// LinkArguments("x86_64-w64-mingw32", [])                     // ["-static"]
    /// LinkArguments("x86_64-w64-windows-gnu", ["-L.", "-lfoo"])   // ["-static", "-Wl,-Bdynamic", "-L.", "-lfoo", "-Wl,-Bstatic"]
    /// LinkArguments("x86_64-pc-windows-msvc", ["-lfoo"])          // ["-lfoo"]
    /// LinkArguments("x86_64-linux-gnu", ["-lfoo"])                // ["-lfoo"]
    /// </code>
    /// </example>
    public static IReadOnlyList<string> LinkArguments(string? target, IReadOnlyList<string> libraries) =>
        !IsMinGw(target) ? libraries
        : libraries.Count == 0 ? ["-static"]
        : ["-static", "-Wl,-Bdynamic", .. libraries, "-Wl,-Bstatic"];

    /// <summary>What to tell someone who has no C compiler.</summary>
    public static string MissingCompilerHint() =>
        (OperatingSystem.IsMacOS() ? "Install one with: xcode-select --install"
            : OperatingSystem.IsWindows() ? "Install LLVM (clang), or MinGW-w64 gcc"
            : "Install gcc or clang with your package manager") +
        $", or name one with --cc <path> or {CompilerVariable}.";

    /// <summary>cargo, or null when it is not installed; throws when <paramref name="explicitCargo"/> is missing.</summary>
    public static FrogTool? FindCargo(string? explicitCargo = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitCargo))
            return new FrogTool(ResolveNamed(explicitCargo, "--cargo"), "--cargo");
        if (ResolveExecutable("cargo") is { } path)
            return new FrogTool(path, "PATH");
        string home = Path.Combine(FrogPaths.UserHome, ".cargo", "bin", OperatingSystem.IsWindows() ? "cargo.exe" : "cargo");
        return File.Exists(home) ? new FrogTool(home, "~/.cargo/bin") : null;
    }

    /// <summary>The first line a tool prints for <c>--version</c>, part of what decides whether a build is reused.</summary>
    public static async Task<string> VersionAsync(FrogTool tool, CancellationToken cancellationToken)
    {
        try
        {
            FrogProcessResult result = await FrogProcess.RunAsync(tool.Path, ["--version"], Path.GetTempPath(),
                TimeSpan.FromSeconds(30), null, cancellationToken).ConfigureAwait(false);
            string text = result.Output.Length > 0 ? result.Output : result.Error;
            return text.Split('\n', 2)[0].Trim();
        }
        catch (FrogPackageException)
        {
            return "unknown";
        }
    }

    private static string ResolveNamed(string name, string origin) =>
        ResolveExecutable(name) ?? throw new FrogPackageException(
            $"The program '{name}' named by {origin} was not found.",
            origin == "--cargo"
                ? "Give the full path to cargo, or leave --cargo out to use the one on PATH."
                : origin is "--cxx" or CxxCompilerVariable
                    ? $"Give the full path to a C++ compiler, or leave {origin} out to use clang++, g++ or c++ from PATH."
                    : $"Give the full path to a C compiler, or leave {origin} out to use clang, gcc or cc from PATH.");

    /// <summary>An absolute path for <paramref name="name"/>: itself when it is a path, else the first match on PATH.</summary>
    public static string? ResolveExecutable(string name)
    {
        if (name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar))
        {
            string full = Path.GetFullPath(name);
            return File.Exists(full) ? full : null;
        }
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ""] : [""];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                string path = Path.Combine(directory, name + extension);
                if (File.Exists(path))
                    return path;
            }
        }
        return null;
    }
}

/// <summary>What a finished program printed.</summary>
public sealed record FrogProcessResult(int ExitCode, string Output, string Error);

/// <summary>Runs a program with an argument list (never a shell line), capturing its output, under a time limit.</summary>
public static class FrogProcess
{
    public static async Task<FrogProcessResult> RunAsync(
        string file,
        IEnumerable<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            info.Environment[name] = value;

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start '{file}'.");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new FrogPackageException($"Cannot start '{file}': {exception.Message}");
        }

        using (process)
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // It ended on its own in the meantime.
                }
                cancellationToken.ThrowIfCancellationRequested();
                throw new FrogPackageException(
                    $"'{Path.GetFileName(file)}' did not finish within {FrogFormat.Duration(timeout)} and was stopped.");
            }
            return new FrogProcessResult(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
    }
}
