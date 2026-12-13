using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Froglet.Compilation.C;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// How hard the C compiler optimises a native program: <c>release</c> (<c>-O2</c>, the default of <c>frog run
/// --native</c>, as before parts and profiles) or <c>dev</c> (<c>-O1</c>, <c>--dev</c>).
/// </summary>
/// <remarks>
/// Measured with MinGW gcc 13.1 (Ryzen 7 5700X3D): <c>dev</c> compiles a medium program's parts about 30 % faster,
/// but its code ran up to 3.6 times slower on the benchmark suite's kernels (slices, structs, closures; 1.0 to 1.4
/// on most), so it is not the default: one runs <c>--native</c> for speed. <c>release</c>'s code cut into parts
/// ran as the whole unit's did (every kernel within the measure's noise, about 10 %).
/// </remarks>
internal sealed record NativeProfile(string Name, IReadOnlyList<string> Flags)
{
    public static NativeProfile Dev { get; } = new("dev", ["-std=c11", "-O1"]);

    /// <summary>
    /// <c>-O2</c> for this machine's processor: the program is built, cached and run here, so its loops may use the
    /// widest vectors the processor has (AVX2 doubled the Int sums of the numeric bench over SSE2). Contraction stays
    /// off: an <c>a * b + c</c> fused into one rounding would give a Float the virtual machine does not.
    /// </summary>
    public static NativeProfile Release { get; } =
        new("release", ["-std=c11", "-O2", "-march=native", "-ffp-contract=off"]);
}

/// <summary>What one native build did, for the line frog prints after it.</summary>
/// <param name="Units">The program's translation units (the runtime and other sources not counted).</param>
/// <param name="Compiled">The objects compiled, the runtime's included; the others came from the cache.</param>
internal sealed record NativeBuildReport(int ExitCode, string Error, int Units, int Compiled, int Jobs)
{
    /// <summary>"16 units, 3 compiled" or "1 unit, 2 compiled".</summary>
    public string Describe() => $"{Units} {(Units == 1 ? "unit" : "units")}, {Compiled} compiled";
}

/// <summary>
/// Builds a native program from the C the backend emitted: the unit cut into parts
/// (<see cref="FletCUnitSplitter"/>) compiled side by side, each part's object and the runtime's kept in a
/// cache keyed by their text, the compiler and its flags, then one link.
/// </summary>
/// <remarks>
/// <para>
/// One gcc process on one unit was nearly all of <c>frog run --native</c>'s time: about 20 s of a medium
/// program's 25. Its parts compile in parallel on every core, the runtime (<c>froglet-rt.c</c>) is compiled once
/// per compiler and flags rather than on every build, and after an edit only the parts whose text changed are
/// compiled again.
/// </para>
/// <para>
/// The objects live in <c>~/.frog/cache/native-objects</c>, one file per key, written beside its final name and
/// moved into place, so a build interrupted or racing another never leaves half an object under a key. The
/// folder keeps its newest <see cref="CacheLimit"/> objects.
/// </para>
/// <para>
/// <c>FROGLET_NATIVE_JOBS</c> sets how many compilers run at once (the processor count by default);
/// <c>FROGLET_NATIVE_JOBS=1</c> builds the unit whole, as before, in one process. <c>FROGLET_NATIVE_PART_KB</c>
/// fixes the size of a part in kilobytes instead of the bounds <see cref="FletCUnitSplitter"/> derives from the
/// unit and the jobs; it is for tests (1 gives about one function per part).
/// </para>
/// </remarks>
internal static class NativeProgramBuild
{
    /// <summary>The objects the cache keeps: about 400 builds of a medium program's sixteen parts.</summary>
    internal const int CacheLimit = 4096;

    private static readonly Lazy<string> RuntimeHeaderHash = new(() => Hex(FletCCompiler.RuntimeHeaderSource));

    /// <summary>How many compilers to run at once: <c>FROGLET_NATIVE_JOBS</c>, else one per processor.</summary>
    public static int Jobs()
    {
        string? configured = Environment.GetEnvironmentVariable("FROGLET_NATIVE_JOBS");
        if (int.TryParse(configured, out int jobs) && jobs >= 1)
            return Math.Min(jobs, 256);
        return Math.Max(1, Environment.ProcessorCount);
    }

    /// <summary>
    /// The bounds of a part's size: <see cref="FletCUnitSplitter"/>'s, or both <c>FROGLET_NATIVE_PART_KB</c>
    /// kilobytes, which tests set to 1 to put about one function in each part.
    /// </summary>
    internal static (int Minimum, int Maximum) PartBytes()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("FROGLET_NATIVE_PART_KB"), out int kilobytes) &&
            kilobytes is >= 1 and <= 64 * 1024)
            return (kilobytes * 1024, kilobytes * 1024);
        return (FletCUnitSplitter.DefaultMinimumPartBytes, FletCUnitSplitter.DefaultMaximumPartBytes);
    }

    /// <summary>
    /// Compiles <paramref name="source"/> and the runtime into <paramref name="binary"/>, inside
    /// <paramref name="directory"/>, which appears only once the build succeeded.
    /// </summary>
    /// <param name="extraSources">C files compiled with the same flags and linked in (mimalloc's single-file build).</param>
    /// <param name="extraFiles">Files written beside the units, by name (the Tracy header every unit includes); their
    /// text is part of every object's key.</param>
    public static async Task<NativeBuildReport> BuildAsync(string compiler, IReadOnlyList<string> flags,
        IReadOnlyList<string> linkerArguments, string directory, string binary, string source, int jobs,
        IReadOnlyList<string>? extraSources = null, IReadOnlyDictionary<string, string>? extraFiles = null)
    {
        // Built in a sibling folder and moved into place, so a failed or interrupted build never leaves a
        // half-written binary in the cache.
        string staging = directory + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            foreach ((string name, string text) in extraFiles ?? new Dictionary<string, string>())
                await File.WriteAllTextAsync(Path.Combine(staging, name), text);
            (int minimumPart, int maximumPart) = PartBytes();
            IReadOnlyList<string> parts = jobs > 1 && FletCUnitSplitter.TrySplit(source, jobs, minimumPart, maximumPart) is { } split
                ? split.Parts
                : [source];

            string identity = CompilerIdentity(compiler, flags);
            foreach ((string name, string text) in (extraFiles ?? new Dictionary<string, string>()).OrderBy(file => file.Key, StringComparer.Ordinal))
                identity += "\0" + name + "\0" + Hex(text);
            string objects = Path.Combine(FrogPaths.Cache, "native-objects");
            Directory.CreateDirectory(objects);

            List<(string Source, string Object)> units = [];
            units.Add(("froglet-rt.c", Path.Combine(objects, Key(identity, "runtime", FletCCompiler.RuntimeSource) + ".o")));
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            // Not cached: such a file includes others that its text alone does not identify.
            List<string> uncached = [];
            foreach (string extra in extraSources ?? [])
            {
                string extraObject = Path.Combine(staging, $"extra-{uncached.Count}.o");
                units.Add((Path.GetFullPath(extra), extraObject));
                uncached.Add(extraObject);
            }
            for (int index = 0; index < parts.Count; index++)
            {
                string name = parts.Count == 1 ? "program.c" : $"program-{index}.c";
                await File.WriteAllTextAsync(Path.Combine(staging, name), parts[index]);
                units.Add((name, Path.Combine(objects, Key(identity, "unit", parts[index]) + ".o")));
            }

            // The parts whose objects the cache lacks, largest first so the longest compile starts first.
            List<(string Source, string Object)> missing = units
                .Where(unit => uncached.Contains(unit.Object) || !Reuse(unit.Object))
                .OrderByDescending(unit => new FileInfo(Path.Combine(staging, unit.Source)).Length)
                .ToList();
            string? failure = null;
            using (SemaphoreSlim slots = new(Math.Max(1, jobs)))
            {
                await Task.WhenAll(missing.Select(async unit =>
                {
                    await slots.WaitAsync();
                    try
                    {
                        if (Volatile.Read(ref failure) is not null)
                            return;
                        string temporary = unit.Object + "." + Guid.NewGuid().ToString("N")[..12] + ".tmp";
                        (int code, string error) = await Execute(compiler,
                            [.. flags, "-I", staging, "-c", Path.Combine(staging, unit.Source), "-o", temporary], staging);
                        if (code != 0)
                        {
                            Interlocked.CompareExchange(ref failure, error.Length > 0 ? error : $"{Path.GetFileName(compiler)} exited with {code}", null);
                            TryDelete(temporary);
                            return;
                        }
                        if (uncached.Contains(unit.Object))
                            File.Move(temporary, unit.Object);
                        else
                            Publish(temporary, unit.Object);
                    }
                    finally
                    {
                        slots.Release();
                    }
                }));
            }
            if (failure is not null)
                return new NativeBuildReport(1, failure, parts.Count, missing.Count, jobs);

            string output = Path.Combine(staging, Path.GetFileName(binary));
            List<string> link = [.. flags, .. units.Select(unit => unit.Object), "-o", output, .. linkerArguments];
            if (!OperatingSystem.IsWindows())
                link.Add("-lm");
            (int exitCode, string linkError) = await Execute(compiler, link, staging);
            if (exitCode != 0)
                return new NativeBuildReport(exitCode, linkError, parts.Count, missing.Count, jobs);

            Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            Directory.Move(staging, directory);
            if (missing.Count > 0)
                Prune(objects, CacheLimit);
            return new NativeBuildReport(0, linkError, parts.Count, missing.Count, jobs);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// The compiler as the cache knows it: its path, size and date (an upgrade in place changes them), frog's
    /// version, the flags and the runtime header every unit includes.
    /// </summary>
    internal static string CompilerIdentity(string compiler, IReadOnlyList<string> flags)
    {
        StringBuilder identity = new();
        identity.Append(FrogVersion.Text).Append('\0').Append(compiler).Append('\0');
        string? resolved = Resolve(compiler);
        if (resolved is not null)
        {
            FileInfo file = new(resolved);
            identity.Append(file.Length).Append('\0').Append(file.LastWriteTimeUtc.Ticks).Append('\0');
        }
        identity.AppendJoin(' ', flags).Append('\0').Append(RuntimeHeaderHash.Value);
        return identity.ToString();
    }

    internal static string Key(string identity, string kind, string text) =>
        Hex(identity + "\0" + kind + "\0" + text)[..40];

    private static string Hex(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>The compiler's file: the path itself, else the first match on PATH.</summary>
    private static string? Resolve(string compiler)
    {
        if (File.Exists(compiler))
            return compiler;
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ""] : [""];
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (folder.Length == 0)
                continue;
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(folder, compiler + extension);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }

    /// <summary>Whether the object is cached, marking it as just used so that pruning keeps it.</summary>
    private static bool Reuse(string path)
    {
        if (!File.Exists(path))
            return false;
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (IOException)
        {
            // Another build is reading it: it is in use, which is all the date says.
        }
        catch (UnauthorizedAccessException)
        {
        }
        return true;
    }

    /// <summary>Moves a finished object under its key; if another build got there first, its copy is as good.</summary>
    private static void Publish(string temporary, string path)
    {
        try
        {
            File.Move(temporary, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            TryDelete(temporary);
        }
    }

    /// <summary>Keeps the newest <paramref name="limit"/> objects of the folder.</summary>
    internal static void Prune(string folder, int limit)
    {
        FileInfo[] files;
        try
        {
            files = new DirectoryInfo(folder).GetFiles("*.o");
        }
        catch (IOException)
        {
            return;
        }
        if (files.Length <= limit)
            return;
        foreach (FileInfo file in files.OrderByDescending(file => file.LastWriteTimeUtc).Skip(limit * 3 / 4))
            TryDelete(file.FullName);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static async Task<(int ExitCode, string Error)> Execute(string compiler, IReadOnlyList<string> arguments,
        string workingDirectory)
    {
        Froglet.Tiering.FletMsvcEnvironment.Ensure();
        ProcessStartInfo info = new(compiler)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {compiler}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string error = (await stderr) + (await stdout);
        if (process.ExitCode != 0 && Froglet.Tiering.FletMsvcEnvironment.HintFor(error) is { } hint)
            error += Environment.NewLine + hint;
        return (process.ExitCode, error);
    }
}
