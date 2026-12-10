using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Froglet.DebugAdapter;

/// <summary>Where a launch runs the program: the VM (debugged) or one of the tiers that only run it.</summary>
public enum LaunchBackend
{
    /// <summary>The bytecode VM, in this process, under the debugger.</summary>
    Vm,
    /// <summary>The typed .NET IL tier: <c>frog run --il</c>.</summary>
    Il,
    /// <summary>The C backend built by clang, gcc or cc: <c>frog run --native</c>.</summary>
    Native,
    /// <summary>The web build: <c>frog build --target web</c>, which writes JavaScript and runs nothing.</summary>
    Web
}

/// <summary>
/// What a launch on the IL, native or web backend runs: a <c>frog</c> command line. It is the layer every editor
/// shares (VS Code, JetBrains, Neovim): each sends <c>"backend"</c> in its launch request, and the adapter starts
/// <c>frog</c> as a child process, streams its output to the debug console, reports a native build as DAP progress
/// and stops it on terminate. None of these tiers has debugger hooks, so breakpoints stay unverified there.
/// </summary>
public sealed record BackendLaunch(
    LaunchBackend Backend,
    string? EntryFile,
    string WorkingDirectory,
    bool DevProfile = false,
    string? EntryFunction = null,
    IReadOnlyList<string>? ProgramArguments = null)
{
    /// <summary>The backend a launch request names (<c>"backend"</c>; <c>"vm"</c> when absent).</summary>
    public static bool TryParseBackend(string? text, out LaunchBackend backend, out string? problem)
    {
        problem = null;
        switch ((text ?? "vm").Trim().ToLowerInvariant())
        {
            case "" or "vm":
                backend = LaunchBackend.Vm;
                return true;
            case "il":
                backend = LaunchBackend.Il;
                return true;
            case "native" or "c":
                backend = LaunchBackend.Native;
                return true;
            case "web":
                backend = LaunchBackend.Web;
                return true;
            default:
                backend = LaunchBackend.Vm;
                problem = $"Unknown backend '{text}': choose vm, il, native or web.";
                return false;
        }
    }

    /// <summary>The words after <c>frog</c>: <c>run [file] --il|--native [--dev] [--entry f] [-- args]</c>, or
    /// <c>build --target web file</c>.</summary>
    public IReadOnlyList<string> FrogArguments()
    {
        List<string> words = [];
        if (Backend == LaunchBackend.Web)
        {
            if (EntryFile is null)
                throw new ArgumentException("The web backend builds one .flet file: give it as the program.");
            words.AddRange(["build", "--target", "web", EntryFile]);
            return words;
        }

        words.Add("run");
        if (EntryFile is not null)
            words.Add(EntryFile);
        words.Add(Backend switch
        {
            LaunchBackend.Il => "--il",
            LaunchBackend.Native => "--native",
            _ => throw new InvalidOperationException("The VM backend runs inside the adapter, not through frog run.")
        });
        if (DevProfile)
        {
            if (Backend != LaunchBackend.Native)
                throw new ArgumentException("\"profile\": \"dev\" (-O1) is the native backend's: drop it for " +
                    Backend.ToString().ToLowerInvariant() + ".");
            words.Add("--dev");
        }
        if (!string.IsNullOrWhiteSpace(EntryFunction))
            words.AddRange(["--entry", EntryFunction.Trim()]);
        if (ProgramArguments is { Count: > 0 } arguments)
        {
            words.Add("--");
            words.AddRange(arguments);
        }
        return words;
    }

    /// <summary>The <c>frog</c> this process is: its executable, or <c>dotnet frog.dll</c>.</summary>
    public static IReadOnlyList<string> CurrentFrog()
    {
        string? process = Environment.ProcessPath;
        string? assembly = Assembly.GetEntryAssembly()?.Location;
        if (process is null)
            return ["frog"];
        string name = Path.GetFileNameWithoutExtension(process);
        if (name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(assembly))
            return [process, assembly];
        return [process];
    }
}

/// <summary>
/// The phases of a native build, read from what <c>frog run --native</c> writes to standard error when it is not a
/// terminal (<c>· Compiling natively…</c>, then <c>compiled natively with clang in 41 s (release, …), cached</c>).
/// </summary>
public static class NativeBuildPhase
{
    /// <summary>Whether the line starts the build.</summary>
    public static bool Starts(string line) => line.Contains("Compiling natively", StringComparison.Ordinal);

    /// <summary>Whether the line ends a successful build.</summary>
    public static bool Ends(string line) => line.Contains("compiled natively with", StringComparison.Ordinal);
}

/// <summary>A <c>frog</c> child process whose output goes to the editor's debug console.</summary>
internal sealed class BackendProcess
{
    private readonly DapChannel _channel;
    private readonly bool _progress;
    private readonly object _gate = new();
    private Process? _process;
    private string? _progressId;
    private bool _stopped;

    public BackendProcess(DapChannel channel, bool clientReportsProgress)
    {
        _channel = channel;
        _progress = clientReportsProgress;
    }

    /// <summary>Starts the command and waits for it; returns its exit code (137 when stopped).</summary>
    public int Run(IReadOnlyList<string> command, string workingDirectory)
    {
        ProcessStartInfo start = new(command[0])
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string word in command.Skip(1))
            start.ArgumentList.Add(word);
        // The child is not a terminal: its loader prints plain lines, which become progress here.
        start.Environment["NO_COLOR"] = "1";

        Process process;
        lock (_gate)
        {
            if (_stopped)
                return 137;
            process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {command[0]}.");
            _process = process;
        }
        process.StandardInput.Close();
        Thread stdout = Pump(process.StandardOutput, "stdout");
        Thread stderr = Pump(process.StandardError, "stderr");
        process.WaitForExit();
        stdout.Join();
        stderr.Join();
        EndProgress(process.ExitCode == 0 ? null : "The build stopped.");
        lock (_gate)
            return _stopped ? 137 : process.ExitCode;
    }

    /// <summary>Stops the child and everything it started (the native program).</summary>
    public void Stop()
    {
        Process? process;
        lock (_gate)
        {
            _stopped = true;
            process = _process;
        }
        try
        {
            if (process is { HasExited: false })
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It exited in between.
        }
    }

    private Thread Pump(StreamReader reader, string category)
    {
        Thread thread = new(() =>
        {
            while (reader.ReadLine() is { } line)
            {
                if (category == "stderr" && NativeBuildPhase.Starts(line))
                {
                    StartProgress(line.TrimStart('·', ' ').TrimEnd('…', '.'));
                    if (_progress)
                        continue;
                }
                else if (category == "stderr" && NativeBuildPhase.Ends(line))
                {
                    EndProgress(line.Trim());
                }
                _channel.SendEvent("output", new JsonObject { ["category"] = category, ["output"] = line + "\n" });
            }
        }) { IsBackground = true, Name = "frog " + category };
        thread.Start();
        return thread;
    }

    private void StartProgress(string title)
    {
        if (!_progress)
            return;
        lock (_gate)
        {
            if (_progressId is not null)
                return;
            _progressId = "froglet-native-" + Guid.NewGuid().ToString("N")[..8];
        }
        _channel.SendEvent("progressStart", new JsonObject
        {
            ["progressId"] = _progressId,
            ["title"] = "Froglet",
            ["message"] = title + " (clang/gcc; a release build can take a minute)",
            ["cancellable"] = false
        });
    }

    private void EndProgress(string? message)
    {
        string? id;
        lock (_gate)
        {
            id = _progressId;
            _progressId = null;
        }
        if (id is null)
            return;
        JsonObject body = new() { ["progressId"] = id };
        if (message is not null)
            body["message"] = message;
        _channel.SendEvent("progressEnd", body);
    }
}
