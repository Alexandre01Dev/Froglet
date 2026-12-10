using System.Text;
using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;

namespace Froglet.DebugAdapter;

/// <summary>
/// One debugging session: a Debug Adapter Protocol client (an editor) on one side, one Froglet program running on
/// the bytecode VM on the other.
/// </summary>
/// <remarks>
/// <para>
/// Requests are handled one at a time on the thread that calls <see cref="Run"/>. The program runs on a thread of
/// its own; when it stops, that thread waits inside <see cref="FletDebugger"/> and this one answers the editor's
/// questions about the stop (stack, variables, watches) by reading the stopped state.
/// </para>
/// <para>
/// The debugger runs the program on the VM, the reference tier: the IL and native C tiers have no debugger hooks.
/// A launch that names another <c>"backend"</c> (il, native, web) runs it through <c>frog</c> instead, without
/// breakpoints (<see cref="BackendLaunch"/>), so every editor gets the same Run targets from this one adapter.
/// </para>
/// </remarks>
public sealed class FrogletDebugSession
{
    private const int ThreadId = 1;

    private readonly DapChannel _channel;
    private readonly object _handleGate = new();
    private readonly Dictionary<int, object> _handles = [];
    private readonly ManualResetEventSlim _configured = new(false);
    private readonly ManualResetEventSlim _programExited = new(false);
    private int _nextHandle = 1;
    private bool _linesStartAt1 = true;
    private bool _columnsStartAt1 = true;
    private LaunchedProgram? _program;
    private FletDebugger? _debugger;
    private Thread? _programThread;
    private volatile bool _terminating;
    private bool _exitSent;
    private bool _clientReportsProgress;
    private BackendLaunch? _backendLaunch;
    private BackendProcess? _backendProcess;

    /// <summary>Creates a session over two streams, usually the process's standard input and output.</summary>
    public FrogletDebugSession(Stream input, Stream output)
    {
        _channel = new DapChannel(input, output);
        Console = new DapOutputWriter(_channel, "console");
    }

    /// <summary>A writer to the editor's debug console, for messages from the adapter itself.</summary>
    public TextWriter Console { get; }

    /// <summary>
    /// The command that runs <c>frog</c>, for a launch on the IL, native or web backend: this process's own by
    /// default (<see cref="BackendLaunch.CurrentFrog"/>). Tests put another program here.
    /// </summary>
    public IReadOnlyList<string> FrogCommand { get; set; } = BackendLaunch.CurrentFrog();

    /// <summary>
    /// Runs the adapter on standard input and output. Anything else that writes to the console would corrupt the
    /// protocol, so the process's console writers are redirected to the editor's debug console first.
    /// </summary>
    public static int RunOnStandardStreams()
    {
        Stream input = System.Console.OpenStandardInput();
        Stream output = System.Console.OpenStandardOutput();
        FrogletDebugSession session = new(input, output);
        System.Console.SetOut(session.Console);
        System.Console.SetError(new DapOutputWriter(session._channel, "stderr"));
        return session.Run();
    }

    /// <summary>Handles requests until the editor disconnects or closes the stream. Returns the exit code.</summary>
    public int Run()
    {
        while (_channel.Read() is { } message)
        {
            if (message["type"]?.GetValue<string>() != "request")
                continue;

            string command = message["command"]?.GetValue<string>() ?? "";
            JsonObject arguments = message["arguments"] as JsonObject ?? [];
            try
            {
                if (!Handle(command, message, arguments))
                    return 0;
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or
                                                 FormatException or KeyNotFoundException)
            {
                _channel.SendError(message, exception.Message);
            }
        }

        Shutdown();
        return 0;
    }

    // Returns false once the session is over.
    private bool Handle(string command, JsonObject request, JsonObject arguments)
    {
        switch (command)
        {
            case "initialize":
                _linesStartAt1 = arguments["linesStartAt1"]?.GetValue<bool>() ?? true;
                _columnsStartAt1 = arguments["columnsStartAt1"]?.GetValue<bool>() ?? true;
                _clientReportsProgress = arguments["supportsProgressReporting"]?.GetValue<bool>() ?? false;
                _channel.SendResponse(request, Capabilities());
                return true;
            case "launch":
                Launch(request, arguments);
                return true;
            case "setBreakpoints":
                SetBreakpoints(request, arguments);
                return true;
            case "setExceptionBreakpoints":
                SetExceptionBreakpoints(request, arguments);
                return true;
            case "configurationDone":
                _channel.SendResponse(request);
                _configured.Set();
                return true;
            case "threads":
                _channel.SendResponse(request, new JsonObject
                {
                    ["threads"] = new JsonArray(new JsonObject
                    {
                        ["id"] = ThreadId,
                        ["name"] = _backendLaunch is null ? "Froglet (VM)" : $"Froglet ({BackendName(_backendLaunch.Backend)})"
                    })
                });
                return true;
            case "stackTrace":
                StackTrace(request, arguments);
                return true;
            case "scopes":
                Scopes(request, arguments);
                return true;
            case "variables":
                Variables(request, arguments);
                return true;
            case "evaluate":
                Evaluate(request, arguments);
                return true;
            case "exceptionInfo":
                ExceptionInfo(request);
                return true;
            case "continue":
                _channel.SendResponse(request, new JsonObject { ["allThreadsContinued"] = true });
                ResumeWith(debugger => debugger.Continue());
                return true;
            case "next":
                _channel.SendResponse(request);
                ResumeWith(debugger => debugger.StepOver());
                return true;
            case "stepIn":
                _channel.SendResponse(request);
                ResumeWith(debugger => debugger.StepIn());
                return true;
            case "stepOut":
                _channel.SendResponse(request);
                ResumeWith(debugger => debugger.StepOut());
                return true;
            case "pause":
                _debugger?.Pause();
                _channel.SendResponse(request);
                return true;
            case "terminate":
                Terminate();
                _channel.SendResponse(request);
                return true;
            case "disconnect":
                Terminate();
                _programExited.Wait(TimeSpan.FromSeconds(3));
                _channel.SendResponse(request);
                return false;
            case "source":
                _channel.SendError(request, "The source of this file is not available.");
                return true;
            default:
                _channel.SendError(request, $"The Froglet debug adapter does not support the '{command}' request.");
                return true;
        }
    }

    private static JsonObject Capabilities() => new()
    {
        ["supportsConfigurationDoneRequest"] = true,
        ["supportsEvaluateForHovers"] = true,
        ["supportsConditionalBreakpoints"] = true,
        ["supportsHitConditionalBreakpoints"] = true,
        ["supportsLogPoints"] = true,
        ["supportsTerminateRequest"] = true,
        ["supportsExceptionInfoRequest"] = true,
        ["supportTerminateDebuggee"] = true,
        ["exceptionBreakpointFilters"] = new JsonArray(
            new JsonObject
            {
                ["filter"] = "uncaught",
                ["label"] = "Uncaught errors",
                ["description"] = "Stop on an error no catch handles (FLET2xxx, FLET3xxx…).",
                ["default"] = true
            },
            new JsonObject
            {
                ["filter"] = "all",
                ["label"] = "All errors",
                ["description"] = "Also stop on an error a catch will handle.",
                ["default"] = false
            })
    };

    private void Launch(JsonObject request, JsonObject arguments)
    {
        string? program = arguments["program"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(program))
        {
            _channel.SendError(request, "The launch configuration needs a 'program': a .flet file or " +
                $"a project ({FletProjectManifest.DefaultFileName} or its folder).");
            return;
        }

        string? cwd = arguments["cwd"]?.GetValue<string>();
        bool noDebug = arguments["noDebug"]?.GetValue<bool>() ?? false;
        long maxInstructions = arguments["maxInstructions"]?.GetValue<long>() ?? 0;
        if (!LaunchTarget.TryResolve(program, cwd, out LaunchTarget? target, out string? problem))
        {
            _channel.SendError(request, problem!);
            return;
        }

        if (!BackendLaunch.TryParseBackend(arguments["backend"]?.GetValue<string>(), out LaunchBackend backend,
                out string? backendProblem))
        {
            _channel.SendError(request, backendProblem!);
            return;
        }
        if (backend != LaunchBackend.Vm)
        {
            LaunchOnBackend(request, arguments, target!, backend);
            return;
        }

        DapOutputWriter stdout = new(_channel, "stdout");
        DapOutputWriter stderr = new(_channel, "stderr");
        LaunchedProgram? launched = LaunchedProgram.Compile(target!, stdout, stderr, Console,
            out IReadOnlyList<Diagnostic> diagnostics);
        if (launched is null)
        {
            StringBuilder message = new("Compilation failed:\n");
            foreach (Diagnostic diagnostic in diagnostics)
                message.Append(diagnostic).Append('\n');
            stderr.Write(message.ToString());
            stderr.Flush();
            _channel.SendError(request, $"'{Path.GetFileName(target!.EntryFile)}' did not compile " +
                $"({diagnostics.Count} diagnostic(s)): see the debug console.");
            return;
        }

        _program = launched;
        launched.Options = new FletExecutionOptions
        {
            InstructionBudget = maxInstructions > 0 ? maxInstructions : long.MaxValue
        };

        if (!noDebug)
        {
            FletDebugger debugger = new(launched.Module);
            debugger.Stopped += OnStopped;
            debugger.Output += text => Console.Write(text);
            debugger.BreakpointChanged += OnBreakpointChanged;
            if (arguments["stopOnEntry"]?.GetValue<bool>() ?? false)
                debugger.StopOnEntry();
            launched.Machine.AttachDebugger(debugger);
            _debugger = debugger;
        }

        Console.Write(noDebug
            ? $"Froglet: {target!.Description} runs on the VM, without the debugger.\n"
            : $"Froglet: {target!.Description} runs on the VM (debugging always uses the VM, never the IL or " +
              "native C tier).\n");
        Console.Flush();

        _channel.SendResponse(request);
        _channel.SendEvent("initialized");

        _programThread = new Thread(RunProgram) { IsBackground = true, Name = "Froglet VM" };
        _programThread.Start();
    }

    /// <summary>
    /// A launch on the IL, native or web backend: <c>frog</c> runs it as a child process once the editor has sent
    /// its configuration. The debugger hooks are the VM's, so this launch only runs the program.
    /// </summary>
    private void LaunchOnBackend(JsonObject request, JsonObject arguments, LaunchTarget target, LaunchBackend backend)
    {
        string? profile = arguments["profile"]?.GetValue<string>()?.Trim().ToLowerInvariant();
        if (profile is not (null or "" or "release" or "dev"))
        {
            _channel.SendError(request, $"Unknown profile '{profile}': release (-O2, the default) or dev (-O1, a faster build).");
            return;
        }
        List<string> programArguments = [];
        if (arguments["args"] is JsonArray list)
            programArguments.AddRange(list.Select(item => item?.ToString() ?? ""));
        // A project runs from its folder with no file, so frog runs its startup entry (function or event) too.
        bool project = target.ProjectDirectory is not null;
        BackendLaunch launch = new(backend,
            project ? null : target.EntryFile,
            target.ProjectDirectory ?? Path.GetDirectoryName(target.EntryFile)!,
            profile == "dev",
            arguments["entry"]?.GetValue<string>(),
            programArguments);
        IReadOnlyList<string> words;
        try
        {
            if (backend == LaunchBackend.Web && project)
                launch = launch with { EntryFile = target.EntryFile };
            words = launch.FrogArguments();
        }
        catch (ArgumentException exception)
        {
            _channel.SendError(request, exception.Message);
            return;
        }

        _backendLaunch = launch;
        _backendProcess = new BackendProcess(_channel, _clientReportsProgress);
        IReadOnlyList<string> command = [.. FrogCommand, .. words];
        Console.Write($"Froglet: {target.Description} runs on the {BackendName(backend)} backend, without the " +
            "debugger (breakpoints stop the VM backend only).\n");
        Console.Write("  frog " + string.Join(' ', words.Select(Quote)) + "\n");
        Console.Flush();

        _channel.SendResponse(request);
        _channel.SendEvent("initialized");
        _programThread = new Thread(() => RunBackend(command, launch.WorkingDirectory))
        {
            IsBackground = true,
            Name = "frog " + BackendName(backend)
        };
        _programThread.Start();
    }

    private void RunBackend(IReadOnlyList<string> command, string workingDirectory)
    {
        _configured.Wait(TimeSpan.FromSeconds(30));
        int exitCode;
        try
        {
            exitCode = _terminating ? 137 : _backendProcess!.Run(command, workingDirectory);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            exitCode = 127;
            DapOutputWriter stderr = new(_channel, "stderr");
            stderr.Write($"Could not start frog ({command[0]}): {exception.Message}\n");
            stderr.Flush();
        }

        Console.Write(exitCode == 137 && _terminating
            ? "Program stopped.\n"
            : $"The program exited with code {exitCode}.\n");
        Console.Flush();
        SendExit(exitCode);
        _programExited.Set();
    }

    private static string BackendName(LaunchBackend backend) => backend switch
    {
        LaunchBackend.Il => "IL",
        LaunchBackend.Native => "native C",
        LaunchBackend.Web => "web",
        _ => "VM"
    };

    private static string Quote(string word) =>
        word.Length > 0 && !word.Any(char.IsWhiteSpace) && !word.Contains('"') ? word : "\"" + word.Replace("\"", "\\\"") + "\"";

    private void RunProgram()
    {
        LaunchedProgram program = _program!;
        // The editor sends its breakpoints between "initialized" and "configurationDone"; the program waits for
        // them so that a breakpoint on the first lines is not raced past.
        _configured.Wait(TimeSpan.FromSeconds(30));
        int exitCode;
        try
        {
            exitCode = program.Run(() => _terminating);
        }
        catch (FletDebugTerminatedException)
        {
            exitCode = 137;
            Console.Write("Program stopped by the debugger.\n");
        }
        catch (Exception exception)
        {
            exitCode = 70;
            DapOutputWriter stderr = new(_channel, "stderr");
            stderr.Write($"Internal debug adapter error: {exception}\n");
            stderr.Flush();
        }

        program.Flush();
        Console.Write($"The program exited with code {exitCode}.\n");
        Console.Flush();
        SendExit(exitCode);
        _programExited.Set();
    }

    private void SendExit(int exitCode)
    {
        lock (_handleGate)
        {
            if (_exitSent)
                return;
            _exitSent = true;
        }

        _channel.SendEvent("exited", new JsonObject { ["exitCode"] = exitCode });
        _channel.SendEvent("terminated");
    }

    private void Terminate()
    {
        _terminating = true;
        _configured.Set();
        _debugger?.Terminate();
        _program?.StopServing();
        _backendProcess?.Stop();
        if (_programThread is null)
        {
            SendExit(0);
            _programExited.Set();
        }
    }

    private void Shutdown()
    {
        Terminate();
        _programExited.Wait(TimeSpan.FromSeconds(3));
    }

    private void OnStopped(FletDebugStop stop)
    {
        lock (_handleGate)
            _handles.Clear();

        JsonObject body = new()
        {
            ["reason"] = stop.Reason switch
            {
                FletStopReason.Entry => "entry",
                FletStopReason.Breakpoint => "breakpoint",
                FletStopReason.Step => "step",
                FletStopReason.Pause => "pause",
                _ => "exception"
            },
            ["threadId"] = ThreadId,
            ["allThreadsStopped"] = true,
            ["preserveFocusHint"] = false
        };
        if (stop.Error is { } error)
        {
            body["description"] = $"Error {error.Code}";
            body["text"] = error.Message;
        }
        if (stop.HitBreakpointIds.Count > 0)
            body["hitBreakpointIds"] = new JsonArray(stop.HitBreakpointIds.Select(id => (JsonNode?)id).ToArray());

        Console.Flush();
        _program?.Flush();
        _channel.SendEvent("stopped", body);
    }

    private void ResumeWith(Action<FletDebugger> resume)
    {
        lock (_handleGate)
            _handles.Clear();
        if (_debugger is { } debugger)
            resume(debugger);
    }

    private void SetBreakpoints(JsonObject request, JsonObject arguments)
    {
        string? path = arguments["source"]?["path"]?.GetValue<string>();
        JsonArray requested = arguments["breakpoints"] as JsonArray ?? [];
        List<FletBreakpointRequest> requests = [];
        foreach (JsonNode? node in requested)
        {
            if (node is not JsonObject breakpoint)
                continue;
            requests.Add(new FletBreakpointRequest(
                FromClientLine(breakpoint["line"]?.GetValue<int>() ?? 1),
                breakpoint["condition"]?.GetValue<string>(),
                breakpoint["hitCondition"]?.GetValue<string>(),
                breakpoint["logMessage"]?.GetValue<string>()));
        }

        JsonArray results = [];
        if (_debugger is null || path is null)
        {
            foreach (FletBreakpointRequest breakpoint in requests)
            {
                results.Add(new JsonObject
                {
                    ["verified"] = false,
                    ["line"] = ToClientLine(breakpoint.Line),
                    ["message"] = _backendLaunch is { } launch
                        ? $"Breakpoints stop the VM backend; this launch runs on {BackendName(launch.Backend)}."
                        : "No program is being debugged."
                });
            }
        }
        else
        {
            foreach (FletBreakpointResult result in _debugger.SetBreakpoints(path, requests))
            {
                results.Add(BreakpointJson(result));
                // A breakpoint on a real line that is still refused has a condition problem: say it in the console
                // too, not only in a tooltip on the breakpoint.
                if (!result.Verified && result.Line is not null && result.Message is { } message)
                    ReportBreakpointProblem(path, result.Line.Value, message);
            }
        }

        _channel.SendResponse(request, new JsonObject { ["breakpoints"] = results });
    }

    private JsonObject BreakpointJson(FletBreakpointResult result)
    {
        JsonObject item = new() { ["id"] = result.Id, ["verified"] = result.Verified };
        if (result.Line is { } line)
            item["line"] = ToClientLine(line);
        if (result.Message is { } message)
            item["message"] = message;
        return item;
    }

    private void OnBreakpointChanged(FletBreakpointResult result)
    {
        if (!result.Verified && result.Message is { } message)
            ReportBreakpointProblem(null, result.Line ?? 0, message);
        _channel.SendEvent("breakpoint", new JsonObject
        {
            ["reason"] = "changed",
            ["breakpoint"] = BreakpointJson(result)
        });
    }

    private void ReportBreakpointProblem(string? path, int line, string message)
    {
        string where = path is null ? "" : $"{Path.GetFileName(path)}:{ToClientLine(line)}: ";
        _channel.SendEvent("output", new JsonObject
        {
            ["category"] = "important",
            ["output"] = where + message + "\n"
        });
    }

    private void SetExceptionBreakpoints(JsonObject request, JsonObject arguments)
    {
        HashSet<string> filters = (arguments["filters"] as JsonArray ?? [])
            .Select(node => node?.GetValue<string>() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        if (_debugger is { } debugger)
        {
            debugger.BreakOnUncaughtErrors = filters.Contains("uncaught") || filters.Contains("all");
            debugger.BreakOnCaughtErrors = filters.Contains("all");
        }

        _channel.SendResponse(request);
    }

    private void StackTrace(JsonObject request, JsonObject arguments)
    {
        FletDebugStop stop = RequireStop();
        int start = arguments["startFrame"]?.GetValue<int>() ?? 0;
        int levels = arguments["levels"]?.GetValue<int>() ?? 0;
        IEnumerable<FletDebugFrame> frames = stop.Frames.Skip(start);
        if (levels > 0)
            frames = frames.Take(levels);

        JsonArray result = [];
        foreach (FletDebugFrame frame in frames)
        {
            JsonObject item = new()
            {
                ["id"] = Allocate(frame),
                ["name"] = frame.FunctionName,
                ["line"] = ToClientLine(frame.Line),
                ["column"] = ToClientColumn(frame.Column)
            };
            if (frame.SourcePath is { } path)
                item["source"] = new JsonObject { ["name"] = Path.GetFileName(path), ["path"] = path };
            result.Add(item);
        }

        _channel.SendResponse(request, new JsonObject
        {
            ["stackFrames"] = result,
            ["totalFrames"] = stop.Frames.Count
        });
    }

    private void Scopes(JsonObject request, JsonObject arguments)
    {
        FletDebugFrame frame = Lookup<FletDebugFrame>(arguments["frameId"]?.GetValue<int>() ?? 0);
        IReadOnlyList<FletDebugVariable> locals = frame.GetLocals();
        IReadOnlyList<FletDebugVariable> globals = frame.GetGlobals();
        JsonArray scopes = [];
        if (frame.IsModule)
        {
            // A script's top-level variables are what its author thinks of as its locals: one scope, open first,
            // with the block-scoped variables and the module variables declared so far.
            IReadOnlyList<FletDebugVariable> variables = [.. locals, .. globals];
            scopes.Add(Scope("Module", "locals", variables));
        }
        else
        {
            scopes.Add(Scope("Locals", "locals", locals));
            scopes.Add(Scope("Globals", null, globals));
        }

        _channel.SendResponse(request, new JsonObject { ["scopes"] = scopes });
    }

    private JsonObject Scope(string name, string? hint, IReadOnlyList<FletDebugVariable> variables)
    {
        JsonObject scope = new()
        {
            ["name"] = name,
            ["variablesReference"] = Allocate(new VariableList(variables)),
            ["namedVariables"] = variables.Count,
            ["expensive"] = false
        };
        if (hint is not null)
            scope["presentationHint"] = hint;
        return scope;
    }

    private void Variables(JsonObject request, JsonObject arguments)
    {
        object container = Lookup<object>(arguments["variablesReference"]?.GetValue<int>() ?? 0);
        int start = arguments["start"]?.GetValue<int>() ?? 0;
        int count = arguments["count"]?.GetValue<int>() ?? 0;
        IReadOnlyList<FletDebugVariable> variables = container switch
        {
            VariableList list => list.Variables,
            FletDebugVariable variable => variable.GetChildren(start, count > 0 ? count : int.MaxValue),
            _ => []
        };

        JsonArray result = [];
        foreach (FletDebugVariable variable in variables)
            result.Add(Describe(variable));
        _channel.SendResponse(request, new JsonObject { ["variables"] = result });
    }

    private JsonObject Describe(FletDebugVariable variable)
    {
        JsonObject item = new()
        {
            ["name"] = variable.Name,
            ["value"] = variable.Value,
            ["type"] = variable.TypeName,
            ["variablesReference"] = variable.HasChildren ? Allocate(variable) : 0
        };
        if (variable.EvaluateName is { } evaluateName)
            item["evaluateName"] = evaluateName;
        if (variable.HasChildren)
        {
            if (variable.IsIndexed)
                item["indexedVariables"] = variable.ChildCount;
            else
                item["namedVariables"] = variable.ChildCount;
        }
        return item;
    }

    private void Evaluate(JsonObject request, JsonObject arguments)
    {
        // The evaluation console's request ({id, expr, scope?}, Docs/froglet/web.md "Dev eval") rides on DAP's evaluate:
        // `expr` stands for `expression`, `id` is echoed (the request's seq without one); scope is the stopped frame.
        string expression = arguments["expression"]?.GetValue<string>() ?? arguments["expr"]?.GetValue<string>() ?? "";
        JsonNode consoleId = arguments["id"]?.DeepClone() ?? JsonValue.Create(request["seq"]?.GetValue<int>() ?? 0);
        if (_debugger?.CurrentStop is not { } stop)
        {
            _channel.SendError(request, "The program must be paused to evaluate an expression.");
            return;
        }

        FletDebugFrame frame = arguments["frameId"]?.GetValue<int>() is { } frameId
            ? Lookup<FletDebugFrame>(frameId)
            : stop.Frames[0];
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        FletDebugEvaluation evaluation = frame.Evaluate(expression);
        double ms = Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, 3);
        if (!evaluation.IsSuccess)
        {
            _channel.SendError(request, evaluation.Error!,
                new JsonObject { ["id"] = consoleId, ["ok"] = false },
                new JsonObject
                {
                    ["message"] = evaluation.Error,
                    ["line"] = evaluation.ErrorLine,
                    ["column"] = evaluation.ErrorColumn
                });
            return;
        }

        FletDebugVariable value = evaluation.Value!;
        JsonObject body = new()
        {
            ["result"] = value.Value,
            ["type"] = value.TypeName,
            ["variablesReference"] = value.HasChildren ? Allocate(value) : 0,
            ["id"] = consoleId,
            ["ok"] = true,
            ["value"] = evaluation.Preview,
            ["ms"] = ms
        };
        if (value.HasChildren)
        {
            if (value.IsIndexed)
                body["indexedVariables"] = value.ChildCount;
            else
                body["namedVariables"] = value.ChildCount;
        }
        _channel.SendResponse(request, body);
    }

    private void ExceptionInfo(JsonObject request)
    {
        FletDebugStop stop = RequireStop();
        if (stop.Error is not { } error)
        {
            _channel.SendError(request, "The program is not stopped on an error.");
            return;
        }

        _channel.SendResponse(request, new JsonObject
        {
            ["exceptionId"] = error.Code,
            ["description"] = error.Message,
            ["breakMode"] = _debugger!.BreakOnCaughtErrors ? "always" : "unhandled",
            ["details"] = new JsonObject
            {
                ["message"] = error.Message,
                ["typeName"] = error.Code,
                ["stackTrace"] = string.Join("\n", stop.Frames.Select(frame =>
                    $"  at {frame.FunctionName} ({Path.GetFileName(frame.SourcePath)}:{frame.Line}:{frame.Column})"))
            }
        });
    }

    private FletDebugStop RequireStop() =>
        _debugger?.CurrentStop ?? throw new InvalidOperationException("The program is not paused.");

    private int Allocate(object value)
    {
        lock (_handleGate)
        {
            int handle = _nextHandle++;
            _handles[handle] = value;
            return handle;
        }
    }

    private T Lookup<T>(int handle) where T : class
    {
        lock (_handleGate)
        {
            if (_handles.TryGetValue(handle, out object? value) && value is T typed)
                return typed;
        }

        throw new InvalidOperationException("This value is no longer available: the program has resumed since.");
    }

    private int ToClientLine(int line) => _linesStartAt1 ? line : line - 1;

    private int FromClientLine(int line) => _linesStartAt1 ? line : line + 1;

    private int ToClientColumn(int column) => _columnsStartAt1 ? column : column - 1;

    private sealed record VariableList(IReadOnlyList<FletDebugVariable> Variables);
}

/// <summary>What a launch configuration names: a source file, or a project and its startup entry.</summary>
internal sealed record LaunchTarget(string EntryFile, FletProjectStartup? Startup, string Description,
    string? ProjectDirectory = null)
{
    public static bool TryResolve(string program, string? cwd, out LaunchTarget? target, out string? problem)
    {
        target = null;
        problem = null;
        string baseDirectory = string.IsNullOrWhiteSpace(cwd) ? Environment.CurrentDirectory : cwd;
        string path = Path.GetFullPath(Path.Combine(baseDirectory, program));

        string? manifestPath = null;
        if (Directory.Exists(path))
        {
            if (FletProjectManifest.FindIn(path) is { } candidate)
            {
                manifestPath = candidate;
            }
            else if (File.Exists(Path.Combine(path, "main.flet")))
            {
                target = new LaunchTarget(Path.Combine(path, "main.flet"), null, "main.flet");
                return true;
            }
            else
            {
                problem = $"'{path}' contains neither {FletProjectManifest.DefaultFileName} nor main.flet.";
                return false;
            }
        }
        else if (FletProjectManifest.IsManifestFileName(path))
        {
            manifestPath = path;
        }

        if (manifestPath is not null)
        {
            if (!File.Exists(manifestPath))
            {
                problem = $"The project '{manifestPath}' does not exist.";
                return false;
            }

            FletProjectManifestResult manifest = FletProjectManifest.Parse(File.ReadAllText(manifestPath, Encoding.UTF8),
                manifestPath);
            if (!manifest.IsSuccess || manifest.Manifest is null)
            {
                problem = "The project manifest has errors:\n" + string.Join("\n", manifest.Diagnostics);
                return false;
            }

            string directory = Path.GetDirectoryName(manifestPath)!;
            FletProjectStartup? startup = manifest.Manifest.Startup;
            string entry = startup is not null
                ? Path.GetFullPath(Path.Combine(directory, startup.FilePath))
                : Path.Combine(directory, "main.flet");
            if (!File.Exists(entry))
            {
                problem = $"Nothing to run: '{entry}' does not exist. Add a 'startup' line to " +
                    $"{FletProjectManifest.DefaultFileName}, or a main.flet.";
                return false;
            }

            string description = startup?.Kind switch
            {
                FletProjectStartupKind.Function => $"{Path.GetFileName(entry)}, then function {startup.Target}()",
                FletProjectStartupKind.Event => $"{Path.GetFileName(entry)}, then event {startup.Target}",
                _ => Path.GetFileName(entry)
            };
            target = new LaunchTarget(entry, startup, $"project {Path.GetFileName(directory)} ({description})", directory);
            return true;
        }

        if (!File.Exists(path))
        {
            problem = $"The file '{path}' does not exist.";
            return false;
        }

        if (!string.Equals(Path.GetExtension(path), ".flet", StringComparison.OrdinalIgnoreCase))
        {
            problem = $"The program must be a .flet file, a {FletProjectManifest.DefaultFileName}, or a project folder.";
            return false;
        }

        target = new LaunchTarget(path, null, Path.GetFileName(path));
        return true;
    }
}

/// <summary>A compiled program, its host and its virtual machine, run the way <c>froglet</c> runs it.</summary>
internal sealed class LaunchedProgram
{
    private readonly LaunchTarget _target;
    private readonly FletEventLoop _eventLoop;
    private readonly HttpFletModule _http;
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private readonly TextWriter _console;

    private LaunchedProgram(
        LaunchTarget target,
        FletEventLoop eventLoop,
        HttpFletModule http,
        Bytecode.BytecodeModule module,
        FletVirtualMachine machine,
        TextWriter stdout,
        TextWriter stderr,
        TextWriter console)
    {
        _target = target;
        _eventLoop = eventLoop;
        _http = http;
        Module = module;
        Machine = machine;
        _stdout = stdout;
        _stderr = stderr;
        _console = console;
    }

    public FletVirtualMachine Machine { get; }

    public Bytecode.BytecodeModule Module { get; }

    public FletExecutionOptions Options { get; set; } = new() { InstructionBudget = long.MaxValue };

    public static LaunchedProgram? Compile(
        LaunchTarget target,
        TextWriter stdout,
        TextWriter stderr,
        TextWriter console,
        out IReadOnlyList<Diagnostic> diagnostics)
    {
        FletEventLoop eventLoop = new();
        HttpFletModule http = new(eventLoop, console) { LogRequests = true };
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(stdout), exposeGlobally: true)
            .AddModule(http)
            .Build();
        string source = File.ReadAllText(target.EntryFile, Encoding.UTF8);
        FletCompilationResult compilation = FletCompilation.Create(source, target.EntryFile).Compile(host);
        diagnostics = compilation.Diagnostics;
        if (!compilation.IsSuccess)
        {
            http.Dispose();
            return null;
        }

        FletVirtualMachine machine = new(compilation.Module!, host);
        http.AttachRuntime(machine);
        return new LaunchedProgram(target, eventLoop, http, compilation.Module!, machine, stdout, stderr, console);
    }

    /// <summary>Runs the module, the project's startup entry, then serves until the last HTTP server stops.</summary>
    public int Run(Func<bool> terminating)
    {
        try
        {
            _http.HandlerExecutionOptions = Options;
            FletExecutionResult result = Machine.Execute(Options);
            if (result.IsSuccess && _target.Startup is { } startup)
            {
                result = startup.Kind switch
                {
                    FletProjectStartupKind.Function =>
                        Machine.InvokeFunction(startup.Target!, ReadOnlySpan<FletValue>.Empty, Options),
                    FletProjectStartupKind.Event =>
                        Machine.InvokeEvent(startup.Target!, ReadOnlySpan<FletValue>.Empty, Options),
                    _ => result
                };
            }

            if (!result.IsSuccess)
            {
                _stdout.Flush();
                _console.Flush();
                _stderr.Write($"{result.Error}\n");
                _stderr.Flush();
                return 2;
            }

            if (_http.IsServing && !terminating())
            {
                _console.Write("HTTP server running; stop debugging to stop it.\n");
                _console.Flush();
                _eventLoop.RunUntil(() => !_http.IsServing || terminating(), Timeout.InfiniteTimeSpan);
            }

            return 0;
        }
        finally
        {
            _http.Dispose();
        }
    }

    public void StopServing()
    {
        _http.StopAll();
        _eventLoop.Wake();
    }

    public void Flush()
    {
        _stdout.Flush();
        _stderr.Flush();
        _console.Flush();
    }
}
