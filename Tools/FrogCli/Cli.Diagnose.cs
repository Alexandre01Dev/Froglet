using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Froglet.Packages;
using Froglet.Packages.Native;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── Tracy: frog run --native --tracy, frog diagnose ─────────────────────────────

    /// <summary>What an instrumented native build needs of Tracy (Docs/froglet/tracy.md).</summary>
    /// <param name="SourceDirectory">The checkout of Tracy at the pinned release.</param>
    /// <param name="ClientObject">Tracy's client, compiled once and linked into every instrumented program.</param>
    /// <param name="ClientKey">What the client was built from, for the program's cache key.</param>
    /// <param name="StackDepth">Frames of call stack per memory event.</param>
    private sealed record TracyBuild(string SourceDirectory, string ClientObject, string ClientKey, int StackDepth);

    private const string TracyHeaderFileName = "froglet-tracy.h";

    private bool _diagnosing;

    /// <summary>Whether this run is an instrumented one: <c>--tracy</c>, or <c>frog diagnose</c>.</summary>
    private bool WantsTracy => _diagnosing || _args.Flag("tracy") || _args.Flag("tracy-wait");

    /// <summary>TRACY_NO_EXIT: the client keeps the program alive at its end until a viewer has read everything.</summary>
    private static readonly IReadOnlyDictionary<string, string> TracyWaitEnvironment =
        new Dictionary<string, string> { ["TRACY_NO_EXIT"] = "1" };

    /// <summary>
    /// <c>frog diagnose [file.flet] [--output folder] [--stack-depth n] [--seconds n]</c>: one run, instrumented,
    /// captured by Tracy's own capture tool, and written as a black box report folder with the capture in it.
    /// </summary>
    private Task<int> Diagnose()
    {
        if (_args.Flag("vm") || _args.Flag("il"))
            throw new CliUsageException("frog diagnose instruments the native build: it has no --vm or --il.");
        _diagnosing = true;
        return RunProject();
    }

    private int StackDepthOption()
    {
        if (_args.Value("stack-depth") is not { } text)
            return FrogTracy.DefaultStackDepth;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int depth) || depth > FrogTracy.MaxStackDepth)
            throw new CliUsageException($"--stack-depth needs a number of frames between 0 and {FrogTracy.MaxStackDepth}.");
        return depth;
    }

    private void AnnounceTracyRun() =>
        _out.Error(_out.Dim($"  instrumented for Tracy {FrogTracy.Version}: a viewer connects to 127.0.0.1:" +
            (Environment.GetEnvironmentVariable("TRACY_PORT") is { Length: > 0 } port ? port : FrogTracy.DefaultPort.ToString(CultureInfo.InvariantCulture)) +
            (_args.Flag("tracy-wait") ? "; the program waits for it at its end" : "") + ". A profiling build: never ship it."));

    private static bool IsClangDriver(string compiler) =>
        Path.GetFileNameWithoutExtension(compiler).Contains("clang", StringComparison.OrdinalIgnoreCase) || OperatingSystem.IsMacOS();

    /// <summary>
    /// Tracy's source at the pinned release and its client compiled, fetching and building what the cache lacks.
    /// Null after the reason was shown.
    /// </summary>
    private async Task<TracyBuild?> PrepareTracyBuild()
    {
        int depth = StackDepthOption();
        string? source = await EnsureTracySource();
        if (source is null)
            return null;
        FrogTool? cxx = FrogNativeTools.FindCxxCompiler(_args.Value("cxx"), FrogNativeTools.FindCCompiler(_args.Value("cc")));
        if (cxx is null)
        {
            Fail("No C++ compiler found", "Tracy's client is C++: an instrumented build needs clang++ or g++ " +
                "(--cxx, FROGLET_CXX or CXX choose one).", null);
            return null;
        }
        string[] flags = ["-std=c++17", "-O2", "-g", "-fno-omit-frame-pointer", .. FrogTracy.ClientDefines];
        string unit = Path.Combine(source, "public", "TracyClient.cpp");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FrogTracy.Commit + '\0' + cxx.Path + '\0' + string.Join(' ', flags) + '\0' + source)))[..16].ToLowerInvariant();
        string directory = Path.Combine(FrogTracy.CacheDirectory(FrogPaths.Cache), "client-" + key);
        string client = Path.Combine(directory, "TracyClient.o");
        if (!File.Exists(client))
        {
            Directory.CreateDirectory(directory);
            string staging = client + "." + Guid.NewGuid().ToString("N") + ".tmp";
            (int exitCode, string output) built;
            using (RiverLoader loader = new(_out, "Compiling Tracy's client"))
            {
                loader.Report(0.3, "Compiling Tracy's client", Path.GetFileName(cxx.Path));
                built = await RunTool(cxx.Path, [.. flags, "-c", unit, "-o", staging], directory);
                loader.Complete(success: built.exitCode == 0);
            }
            if (built.exitCode != 0)
            {
                File.Delete(staging);
                Fail("Tracy's client did not compile", Terminal.Truncate(built.output.Trim(), 4000),
                    $"It is {unit}, built with {cxx.Path}.");
                return null;
            }
            File.Move(staging, client, overwrite: true);
        }
        return new TracyBuild(source, client, key, depth);
    }

    /// <summary>
    /// The checkout of Tracy at the pinned release: <c>FROG_TRACY_DIR</c> when it is set (checked to hold that
    /// release), else frog's own, fetched once from the official repository and checked against the pinned commit.
    /// </summary>
    private async Task<string?> EnsureTracySource()
    {
        if (Environment.GetEnvironmentVariable(FrogTracy.DirectoryVariable) is { Length: > 0 } configured)
        {
            string given = Path.GetFullPath(configured);
            string? version = FrogTracy.VersionOf(given);
            if (version != FrogTracy.Version)
            {
                Fail($"{FrogTracy.DirectoryVariable} is not Tracy {FrogTracy.Version}",
                    version is null
                        ? $"'{given}' is not a checkout of Tracy (no public/common/TracyVersion.hpp)."
                        : $"'{given}' holds Tracy {version}; frog builds against {FrogTracy.Version}, and the viewer must be that release too.",
                    $"git clone --depth 1 --branch {FrogTracy.Tag} {FrogTracy.Repository}");
                return null;
            }
            return given;
        }

        string directory = Path.Combine(FrogTracy.CacheDirectory(FrogPaths.Cache), "src");
        if (FrogTracy.VersionOf(directory) == FrogTracy.Version)
            return directory;
        string? git = ResolveExecutable("git");
        if (git is null)
        {
            Fail("git is needed to fetch Tracy", $"An instrumented build uses Tracy {FrogTracy.Tag}, fetched from {FrogTracy.Repository}.",
                $"Install git, or set {FrogTracy.DirectoryVariable} to a checkout of that release.");
            return null;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
        string staging = directory + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            (int exitCode, string output) cloned;
            using (RiverLoader loader = new(_out, "Fetching Tracy " + FrogTracy.Tag))
            {
                loader.Report(0.3, "Fetching Tracy " + FrogTracy.Tag, "github.com/wolfpld/tracy");
                cloned = await RunTool(git, ["clone", "--quiet", "--depth", "1", "--branch", FrogTracy.Tag,
                    "-c", "advice.detachedHead=false", FrogTracy.Repository, staging], Path.GetDirectoryName(directory)!);
                loader.Complete(success: cloned.exitCode == 0);
            }
            if (cloned.exitCode != 0)
            {
                Fail("Tracy could not be fetched", Terminal.Truncate(cloned.output.Trim(), 2000),
                    $"Set {FrogTracy.DirectoryVariable} to a checkout of {FrogTracy.Tag} to work without the network.");
                return null;
            }
            (int exitCode, string output) head = await RunTool(git, ["rev-parse", "HEAD"], staging);
            if (head.exitCode != 0 || head.output.Trim() != FrogTracy.Commit)
            {
                Fail("The fetched Tracy is not the pinned release",
                    $"{FrogTracy.Tag} should be commit {FrogTracy.Commit}; the repository answered {head.output.Trim()}.",
                    "Nothing of it was kept.");
                return null;
            }
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            Directory.Move(staging, directory);
            _out.Error(_out.Dim($"  fetched Tracy {FrogTracy.Tag} ({FrogTracy.License}) into {FrogPaths.Display(directory)}"));
            return directory;
        }
        finally
        {
            if (Directory.Exists(staging))
                DeleteTree(staging);
        }
    }

    /// <summary>Deletes a folder git wrote: its pack files are read-only on Windows.</summary>
    private static void DeleteTree(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(directory, recursive: true);
    }

    /// <summary>
    /// A tool of the diagnosis: the one its variable names, else frog's own under its cache, built with cmake from
    /// <paramref name="cmakeSource"/> on first use. Null after the reason was shown.
    /// </summary>
    private async Task<string?> EnsureTracyTool(string name, string variable, string tracySource, string cmakeSource)
    {
        string file = name + (OperatingSystem.IsWindows() ? ".exe" : "");
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } configured)
        {
            if (File.Exists(configured))
                return Path.GetFullPath(configured);
            Fail($"{variable} names no file", $"'{configured}' does not exist.", null);
            return null;
        }
        string root = FrogTracy.CacheDirectory(FrogPaths.Cache);
        string installed = Path.Combine(root, "bin", file);
        if (File.Exists(installed))
            return installed;
        string? cmake = ResolveExecutable("cmake");
        if (cmake is null)
        {
            Fail("cmake is needed to build " + name, "frog diagnose builds Tracy's capture tool and its own export tool on first use.",
                $"Install cmake and a C++20 compiler, or set {variable} to a {name} of Tracy {FrogTracy.Version}.");
            return null;
        }
        string build = Path.Combine(root, "build-" + name);
        Stopwatch clock = Stopwatch.StartNew();
        (int exitCode, string output) result;
        using (RiverLoader loader = new(_out, "Building " + name))
        {
            loader.Report(0.1, "Building " + name, "cmake (a few minutes, once)");
            // NO_ISA_EXTENSIONS: no -march=native, so that the cache survives a change of CPU.
            result = await RunTool(cmake, ["-S", cmakeSource, "-B", build, "-DCMAKE_BUILD_TYPE=Release",
                "-DNO_ISA_EXTENSIONS=ON", "-DTRACY_DIR=" + tracySource], root);
            if (result.exitCode == 0)
            {
                loader.Report(0.3, "Building " + name, "compiling");
                (int exitCode, string output) compiled = await RunTool(cmake,
                    ["--build", build, "--config", "Release", "--parallel", "4", "--target", name], root);
                result = (compiled.exitCode, result.output + compiled.output);
            }
            loader.Complete(success: result.exitCode == 0);
        }
        string? produced = result.exitCode != 0 ? null
            : new[] { Path.Combine(build, file), Path.Combine(build, "Release", file) }.FirstOrDefault(File.Exists);
        if (produced is null)
        {
            string tail = result.output.Length > 4000 ? result.output[^4000..] : result.output;
            Fail(name + " did not build", tail.Trim(),
                $"The build folder is {build}. {variable} can name a {name} built elsewhere.");
            return null;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
        File.Copy(produced, installed, overwrite: true);
        Directory.Delete(build, recursive: true);
        _out.Error(_out.Dim($"  built {name} in {FrogFormat.Duration(clock.Elapsed)}, kept in {FrogPaths.Display(installed)}"));
        return installed;
    }

    /// <summary>frog's export tool's sources, written from the assembly into the cache; the folder cmake builds.</summary>
    private static string WriteExportSources()
    {
        string directory = Path.Combine(FrogTracy.CacheDirectory(FrogPaths.Cache), "export-src");
        Directory.CreateDirectory(directory);
        foreach (string name in (string[])["export.cpp", "CMakeLists.txt"])
        {
            using Stream stream = typeof(Cli).Assembly.GetManifestResourceStream("Froglet.Cli.TracyExport." + name)
                ?? throw new InvalidOperationException($"'{name}' is missing from the frog assembly.");
            using FileStream file = File.Create(Path.Combine(directory, name));
            stream.CopyTo(file);
        }
        return directory;
    }

    /// <summary>The export tool is frog's own: its cache entry is named after its source, so a new frog builds a new one.</summary>
    private static string ExportToolName()
    {
        using Stream stream = typeof(Cli).Assembly.GetManifestResourceStream("Froglet.Cli.TracyExport.export.cpp")
            ?? throw new InvalidOperationException("'export.cpp' is missing from the frog assembly.");
        return "frog-tracy-export-" + Convert.ToHexString(SHA256.HashData(stream))[..8].ToLowerInvariant();
    }

    private static async Task<(int ExitCode, string Output)> RunTool(string tool, IReadOnlyList<string> arguments, string directory)
    {
        ProcessStartInfo info = new(tool)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {tool}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await stderr) + (await stdout));
    }

    /// <summary>A TCP port nothing listens on, for this run's Tracy client: two diagnoses can run at once.</summary>
    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// The diagnosis itself: the instrumented program runs while tracy-capture records it into the report folder,
    /// then the capture is exported as trace.json and the report's text files are written.
    /// </summary>
    private async Task<int> DiagnoseNative(RunContext run)
    {
        int? seconds = null;
        if (_args.Value("seconds") is { } secondsText)
        {
            if (!int.TryParse(secondsText, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value == 0)
                throw new CliUsageException("--seconds needs a positive number of seconds.");
            seconds = value;
        }
        TracyBuild? tracy = await PrepareTracyBuild();
        if (tracy is null)
            return FailureExitCode;
        (string? binary, int refused) = await BuildNativeProgram(run, tracy);
        if (binary is null)
            return refused;
        string? capture = await EnsureTracyTool("tracy-capture", FrogTracy.CaptureVariable, tracy.SourceDirectory,
            Path.Combine(tracy.SourceDirectory, "capture"));
        if (capture is null)
            return FailureExitCode;
        string exportName = ExportToolName();
        string? export = Environment.GetEnvironmentVariable(FrogTracy.ExportVariable) is { Length: > 0 }
            ? await EnsureTracyTool("frog-tracy-export", FrogTracy.ExportVariable, tracy.SourceDirectory, "")
            : await EnsureExportTool(exportName, tracy.SourceDirectory);
        if (export is null)
            return FailureExitCode;

        string app = Path.GetFileNameWithoutExtension(run.Entry);
        string folder = _args.Value("output") is { } output
            ? Path.GetFullPath(output)
            : UniqueReportFolder(FrogTraceReports.Folder(), FrogTracy.ReportName(app, DateTime.Now));
        Directory.CreateDirectory(folder);
        string capturePath = Path.Combine(folder, FrogTracy.CaptureFileName);
        string tracePath = Path.Combine(folder, FrogTracy.TraceFileName);
        // A folder given twice: the old report's files must not pass for this run's.
        foreach (string old in (string[])[capturePath, tracePath, Path.Combine(folder, FrogTraceReports.MarkerFileName)])
            File.Delete(old);

        int port = FreePort();
        string portText = port.ToString(CultureInfo.InvariantCulture);
        ProcessStartInfo captureInfo = new(capture)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in (string[])["-o", capturePath, "-a", "127.0.0.1", "-p", portText, "-f"])
            captureInfo.ArgumentList.Add(argument);
        if (seconds is { } limit)
        {
            captureInfo.ArgumentList.Add("-s");
            captureInfo.ArgumentList.Add(limit.ToString(CultureInfo.InvariantCulture));
        }

        Console.Out.Flush();
        _out.Error(_out.Dim($"  diagnosing {Path.GetFileName(run.Entry)}: instrumented for Tracy {FrogTracy.Version}, captured on 127.0.0.1:{portText}"));
        using Process capturing = Process.Start(captureInfo) ?? throw new FrogPackageException($"Cannot start {capture}.");
        Task<string> captureOutput = capturing.StandardOutput.ReadToEndAsync();
        Task<string> captureError = capturing.StandardError.ReadToEndAsync();

        ProcessStartInfo programInfo = new(binary)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in _args.Passthrough)
            programInfo.ArgumentList.Add(argument);
        programInfo.Environment["TRACY_PORT"] = portText;
        // The program stays alive at its end until the capture has everything: a short run is over before the
        // capture tool connects.
        programInfo.Environment["TRACY_NO_EXIT"] = "1";

        List<FrogDiagnosisLine> lines = [];
        Stopwatch clock = Stopwatch.StartNew();
        using Process program = Process.Start(programInfo) ?? throw new FrogPackageException($"Cannot start {binary}.");
        using PosixSignalRegistration onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
        {
            // Ctrl+C ends the program; the capture tool then saves what it has, and the report is still written.
            signal.Cancel = true;
            Kill(program);
        });
        Task readOutput = Pump(program.StandardOutput, Console.Out, error: false, lines);
        Task readError = Pump(program.StandardError, Console.Error, error: true, lines);

        Task programExit = program.WaitForExitAsync();
        Task captureExit = capturing.WaitForExitAsync();
        bool captureLost = false;
        bool stopped = false;
        if (await Task.WhenAny(programExit, captureExit) == captureExit && !program.HasExited)
        {
            // The capture ended first: --seconds ran out, or the tool failed. Either way the program has nobody to
            // wait for; it is given a moment to end by itself, then stopped.
            captureLost = seconds is null;
            if (await Task.WhenAny(programExit, Task.Delay(TimeSpan.FromSeconds(2))) != programExit)
            {
                Kill(program);
                stopped = true;
            }
        }
        await programExit;
        await Task.WhenAll(readOutput, readError);
        clock.Stop();
        // A program frog stopped because --seconds ran out did not fail: its exit code is not the program's own.
        int exitCode = stopped && !captureLost ? 0 : program.ExitCode;
        Console.Out.Flush();

        // The program is gone: the capture tool sees the connection close and writes its file.
        if (await Task.WhenAny(captureExit, Task.Delay(TimeSpan.FromSeconds(120))) != captureExit)
            Kill(capturing);
        await captureExit;
        string captureLog = (await captureError) + (await captureOutput);
        if (captureLost || !File.Exists(capturePath) || new FileInfo(capturePath).Length == 0)
        {
            Fail("Tracy's capture tool recorded nothing",
                Terminal.Truncate(captureLog.Trim(), 2000),
                $"The program ended with exit code {exitCode}. Is another program using port {portText}?");
            return FailureExitCode;
        }

        FrogDiagnosisRun result = new(app, run.Entry, exitCode, clock.Elapsed, tracy.StackDepth, DateTime.Now);
        (int exportCode, string exportOutput) = await RunTool(export,
            [capturePath, tracePath, "--reason", FrogDiagnosisReport.Reason(exitCode)], folder);
        FrogDiagnosisLine[] ordered;
        lock (lines)
            ordered = [.. lines.OrderBy(line => line.Time)];
        FrogDiagnosisReport.Write(folder, result, ordered,
            exportCode == 0 ? null : "frog-tracy-export failed: " + exportOutput.Trim());

        _out.Error("");
        _out.Error(_out.Bold("Diagnosis written") + " " + _out.Dim(FrogPaths.Display(folder)));
        _out.Error($"  {FrogTracy.CaptureFileName,-14} open it in Tracy's viewer ({FrogTracy.Version})");
        _out.Error($"  {FrogTracy.TraceFileName,-14} " + (exportCode == 0 ? "for Scalpel and ui.perfetto.dev" : "NOT written: " + Terminal.Truncate(exportOutput.Trim(), 300)));
        _out.Error($"  {FrogTraceReports.SummaryFileName,-14} read it first: frog trace {app}");
        if (stopped)
            _out.Error(_out.Dim($"  the program was stopped after {seconds} s (--seconds)"));
        if (exitCode != 0)
            _out.Error(_out.Dim($"  the program ended with exit code {exitCode}"));
        return exportCode != 0 && exitCode == 0 ? FailureExitCode : exitCode;
    }

    private async Task<string?> EnsureExportTool(string name, string tracySource)
    {
        string root = FrogTracy.CacheDirectory(FrogPaths.Cache);
        string file = name + (OperatingSystem.IsWindows() ? ".exe" : "");
        string installed = Path.Combine(root, "bin", file);
        if (File.Exists(installed))
            return installed;
        // Built under the name cmake gives it, kept under the name that carries its source's hash.
        string? built = await EnsureTracyTool("frog-tracy-export", FrogTracy.ExportVariable, tracySource, WriteExportSources());
        if (built is null)
            return null;
        File.Move(built, installed, overwrite: true);
        return installed;
    }

    /// <summary>A report folder that does not exist yet: the name, then name-2, name-3… as the engine numbers its own.</summary>
    private static string UniqueReportFolder(string root, string name)
    {
        for (int index = 1; ; index++)
        {
            string candidate = Path.Combine(root, index == 1 ? name : name + "-" + index.ToString(CultureInfo.InvariantCulture));
            if (!Directory.Exists(candidate))
                return candidate;
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }

    /// <summary>Copies a stream of the program to the console line by line, keeping each line with its time.</summary>
    private static async Task Pump(StreamReader from, TextWriter to, bool error, List<FrogDiagnosisLine> lines)
    {
        while (await from.ReadLineAsync() is { } line)
        {
            to.WriteLine(line);
            lock (lines)
                lines.Add(new FrogDiagnosisLine(DateTime.Now, error, line));
        }
        to.Flush();
    }
}
