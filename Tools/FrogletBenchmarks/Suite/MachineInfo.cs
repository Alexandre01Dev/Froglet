using System.Runtime;
using System.Runtime.InteropServices;

namespace FrogletBenchmarks.Suite;

/// <summary>What the report says about where it was measured — a figure without its machine means little.</summary>
internal sealed record MachineInfo(
    string Processor,
    int LogicalCores,
    string Memory,
    string OperatingSystem,
    string Architecture,
    string DotNet,
    string BuildConfiguration,
    string GarbageCollector,
    string CCompiler,
    string Commit)
{
    /// <summary>The Rust compiler and its flags, when the run had Rust columns.</summary>
    public string? RustCompiler { get; init; }

    /// <summary>The C++ compiler and its flags, when the run had a C++ column.</summary>
    public string? CppCompiler { get; init; }

    public static MachineInfo Collect(string? compiler, string workingDirectory) => new(
        Processor: Query("sysctl", ["-n", "machdep.cpu.brand_string"], workingDirectory)
            ?? LinuxField("/proc/cpuinfo", "model name")
            ?? Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")
            ?? "unknown processor",
        LogicalCores: Environment.ProcessorCount,
        Memory: Query("sysctl", ["-n", "hw.memsize"], workingDirectory) is { } bytes &&
                long.TryParse(bytes, out long memory)
            ? $"{memory / (1024L * 1024 * 1024)} GB"
            : LinuxField("/proc/meminfo", "MemTotal") is { } total &&
              long.TryParse(total.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0], out long kibibytes)
                ? $"{kibibytes / (1024L * 1024)} GB"
                : "unknown memory",
        OperatingSystem: OperatingSystemName(workingDirectory),
        Architecture: RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        DotNet: RuntimeInformation.FrameworkDescription,
        BuildConfiguration:
#if DEBUG
            "Debug — these figures are not meaningful; rerun with -c Release",
#else
            "Release",
#endif
        GarbageCollector: $"{(GCSettings.IsServerGC ? "server" : "workstation")} GC " +
            $"({GCSettings.LatencyMode.ToString().ToLowerInvariant()} latency mode)",
        CCompiler: compiler is null
            ? "none found"
            : Query(compiler, ["--version"], workingDirectory) is { } version
                ? SuiteRunner.FirstLine(version)
                : compiler,
        Commit: CommitDescription(workingDirectory));

    /// <summary>The value of the first <c>name: value</c> line of a Linux <c>/proc</c> file, or null elsewhere.</summary>
    private static string? LinuxField(string file, string name)
    {
        if (!System.OperatingSystem.IsLinux() || !File.Exists(file))
            return null;
        foreach (string line in File.ReadLines(file))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim() == name)
                return line[(colon + 1)..].Trim();
        }

        return null;
    }

    private static string OperatingSystemName(string workingDirectory)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) &&
            Query("sw_vers", ["-productVersion"], workingDirectory) is { } version)
        {
            string kernel = Query("uname", ["-sr"], workingDirectory) ?? RuntimeInformation.OSDescription;
            return $"macOS {version} ({kernel})";
        }

        return RuntimeInformation.OSDescription;
    }

    private static string CommitDescription(string workingDirectory)
    {
        if (Query("git", ["rev-parse", "--short", "HEAD"], workingDirectory) is not { } commit)
            return "not in a git checkout";
        string? changes = Query("git", ["status", "--porcelain", "--untracked-files=no"], workingDirectory);
        return string.IsNullOrWhiteSpace(changes) ? commit : $"{commit}, with uncommitted changes";
    }

    private static string? Query(string file, string[] arguments, string workingDirectory)
    {
        try
        {
            (int exitCode, string output, _) = NativeCRunner.Execute(file, arguments, workingDirectory);
            return exitCode == 0 ? output.Trim() : null;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return null;
        }
    }
}
