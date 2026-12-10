using Froglet.ProjectSystem;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Froglet.DebugAdapter;
using Xunit;

namespace Froglet.Tests;

/// <summary>Drives <see cref="FrogletDebugSession"/> the way an editor does, over the Debug Adapter Protocol.</summary>
public sealed class DebugAdapterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "froglet-dap-" + Guid.NewGuid().ToString("N"));

    public DebugAdapterTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder is harmless.
        }
    }

    private const string Program = """
        record Point { x: Float, y: Float }
        fun scale(p: Point, factor: Float): Point {
            var scaled = p with { x: p.x * factor };
            return scaled;
        }
        var origin = Point(x: 2.0, y: 3.0);
        var bigger = scale(origin, 10.0);
        print("x = ${bigger.x}");
        """;

    [Fact]
    public void Session_LaunchesOnTheVm_StopsAtABreakpoint_InspectsAndSteps()
    {
        string file = Write("main.flet", Program);
        using FakeEditor editor = FakeEditor.Start();

        JsonObject initialize = editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        Assert.True(initialize["body"]!["supportsEvaluateForHovers"]!.GetValue<bool>());
        Assert.Equal(["uncaught", "all"], initialize["body"]!["exceptionBreakpointFilters"]!.AsArray()
            .Select(filter => filter!["filter"]!.GetValue<string>()));

        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");
        Assert.Contains("runs on the VM (debugging always uses the VM", editor.ConsoleText());

        JsonObject breakpoints = editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = file },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 3 })
        });
        JsonNode bound = breakpoints["body"]!["breakpoints"]![0]!;
        Assert.True(bound["verified"]!.GetValue<bool>());
        Assert.Equal(3, bound["line"]!.GetValue<int>());
        editor.Request("setExceptionBreakpoints", new JsonObject { ["filters"] = new JsonArray("uncaught") });
        editor.Request("configurationDone");

        JsonObject stopped = editor.WaitForEvent("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());

        JsonArray frames = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]!["stackFrames"]!.AsArray();
        Assert.Equal(["scale", "(module)"], frames.Select(frame => frame!["name"]!.GetValue<string>()));
        Assert.Equal([3, 7], frames.Select(frame => frame!["line"]!.GetValue<int>()));
        Assert.Equal(file, frames[0]!["source"]!["path"]!.GetValue<string>());
        int frameId = frames[0]!["id"]!.GetValue<int>();

        JsonArray scopes = editor.Request("scopes", new JsonObject { ["frameId"] = frameId })["body"]!["scopes"]!.AsArray();
        Assert.Equal(["Locals", "Globals"], scopes.Select(scope => scope!["name"]!.GetValue<string>()));
        JsonArray locals = editor.Variables(scopes[0]!["variablesReference"]!.GetValue<int>());
        Assert.Equal(["p", "factor"], locals.Select(local => local!["name"]!.GetValue<string>()));
        Assert.Equal("Point", locals[0]!["type"]!.GetValue<string>());
        Assert.Equal("Point(x: 2.0, y: 3.0)", locals[0]!["value"]!.GetValue<string>());

        JsonArray fields = editor.Variables(locals[0]!["variablesReference"]!.GetValue<int>());
        Assert.Equal(["x = 2.0 (Float)", "y = 3.0 (Float)"], fields.Select(field =>
            $"{field!["name"]} = {field["value"]} ({field["type"]})"));
        Assert.Equal("p.x", fields[0]!["evaluateName"]!.GetValue<string>());

        JsonObject watch = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "p.x * factor",
            ["frameId"] = frameId,
            ["context"] = "watch"
        });
        Assert.Equal("20.0", watch["body"]!["result"]!.GetValue<string>());
        Assert.Equal("Float", watch["body"]!["type"]!.GetValue<string>());

        JsonObject refused = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "scale(p, 2.0)",
            ["frameId"] = frameId,
            ["context"] = "watch"
        }, expectSuccess: false);
        Assert.Contains("Calls are not allowed", refused["message"]!.GetValue<string>());

        editor.Request("next", new JsonObject { ["threadId"] = 1 });
        Assert.Equal("step", editor.WaitForEvent("stopped")["body"]!["reason"]!.GetValue<string>());
        JsonArray afterStep = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]!["stackFrames"]!.AsArray();
        Assert.Equal(4, afterStep[0]!["line"]!.GetValue<int>());

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        JsonObject exited = editor.WaitForEvent("exited");
        Assert.Equal(0, exited["body"]!["exitCode"]!.GetValue<int>());
        editor.WaitForEvent("terminated");
        Assert.Contains("x = 20", editor.OutputText("stdout"));
        editor.Request("disconnect");
    }

    [Fact]
    public void Session_StopsOnAnUncaughtError_AndReportsIt()
    {
        string file = Write("crash.flet", """
            var items = [1, 2, 3];
            var index = 7;
            print(items[index]);
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");
        editor.Request("configurationDone");

        JsonObject stopped = editor.WaitForEvent("stopped");
        Assert.Equal("exception", stopped["body"]!["reason"]!.GetValue<string>());
        JsonObject info = editor.Request("exceptionInfo", new JsonObject { ["threadId"] = 1 });
        Assert.StartsWith("FLET2", info["body"]!["exceptionId"]!.GetValue<string>());
        JsonArray frames = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]!["stackFrames"]!.AsArray();
        Assert.Equal(3, frames[0]!["line"]!.GetValue<int>());

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        Assert.Equal(2, editor.WaitForEvent("exited")["body"]!["exitCode"]!.GetValue<int>());
        Assert.Contains("FLET2", editor.OutputText("stderr"));
        editor.Request("disconnect");
    }

    /// <summary>
    /// evaluate while paused answers in the evaluation console's shape (the web app's dev eval gives the same):
    /// {id, ok, value, type, ms} beside DAP's result, {id, ok: false, error: {message, line, column}} beside DAP's error.
    /// </summary>
    [Fact]
    public void Session_EvaluateAnswersInTheConsoleShape_WithALocal()
    {
        string file = Write("console.flet", """
            record Point { x: Int, y: Int }
            fun run(): Void {
                var many: List<Int> = [];
                var i = 0;
                while (i < 30) {
                    many.add(i);
                    i += 1;
                }
                var p = Point(x: 1, y: 2);
                print(many.length + p.x);
            }
            run();
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");
        editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = file },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 10 })
        });
        editor.Request("configurationDone");
        editor.WaitForEvent("stopped");
        int frameId = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })
            ["body"]!["stackFrames"]![0]!["id"]!.GetValue<int>();

        JsonObject local = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "many.length + p.x", ["frameId"] = frameId, ["id"] = "a1"
        })["body"]!.AsObject();
        Assert.Equal("a1", local["id"]!.GetValue<string>());
        Assert.True(local["ok"]!.GetValue<bool>());
        Assert.Equal("31", local["value"]!.GetValue<string>());
        Assert.Equal("Int", local["type"]!.GetValue<string>());
        Assert.True(local["ms"]!.GetValue<double>() >= 0);
        Assert.Equal("31", local["result"]!.GetValue<string>());
        Assert.Equal(0, local["variablesReference"]!.GetValue<int>());

        // `expr` stands for `expression`; a list is previewed as the console shows it.
        JsonObject list = editor.Request("evaluate", new JsonObject { ["expr"] = "many", ["frameId"] = frameId, ["id"] = 2 })
            ["body"]!.AsObject();
        Assert.Equal(2, list["id"]!.GetValue<int>());
        Assert.Equal("[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, … (+10)]",
            list["value"]!.GetValue<string>());
        Assert.Equal("List<Int>", list["type"]!.GetValue<string>());
        Assert.True(list["variablesReference"]!.GetValue<int>() > 0);
        JsonObject point = editor.Request("evaluate", new JsonObject { ["expression"] = "p", ["frameId"] = frameId })
            ["body"]!.AsObject();
        Assert.Equal("Point(x: 1, y: 2)", point["value"]!.GetValue<string>());

        JsonObject failed = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "p.x +\n  p.missing", ["frameId"] = frameId, ["id"] = 3
        }, expectSuccess: false)["body"]!.AsObject();
        Assert.Equal(3, failed["id"]!.GetValue<int>());
        Assert.False(failed["ok"]!.GetValue<bool>());
        Assert.Contains("missing", failed["error"]!["message"]!.GetValue<string>());
        Assert.Equal(2, failed["error"]!["line"]!.GetValue<int>());
        Assert.Equal(3, failed["error"]!["column"]!.GetValue<int>());
        Assert.NotNull(failed["error"]!["format"]);

        JsonObject syntax = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "p.x + )", ["frameId"] = frameId
        }, expectSuccess: false)["body"]!.AsObject();
        Assert.False(syntax["ok"]!.GetValue<bool>());
        Assert.Equal(1, syntax["error"]!["line"]!.GetValue<int>());
        Assert.True(syntax["error"]!["column"]!.GetValue<int>() > 1);

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        editor.WaitForEvent("terminated");
    }

    /// <summary>A ref local shows the value behind it in Locals, written as the evaluation console writes values.</summary>
    [Fact]
    public void Session_LocalsShowTheValueBehindARef()
    {
        string file = Write("refs.flet", """
            struct Cart {
                Float total = 0.0;
            }
            fun report(ref c: Cart, ref n: Int): Void {
                print(n);
            }
            fun run(): Void {
                Cart cart = Cart();
                cart.total = 40.0;
                var count = 3;
                report(ref cart, ref count);
            }
            run();
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");
        editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = file },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 5 })
        });
        editor.Request("configurationDone");
        editor.WaitForEvent("stopped");
        int frameId = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })
            ["body"]!["stackFrames"]![0]!["id"]!.GetValue<int>();
        JsonArray scopes = editor.Request("scopes", new JsonObject { ["frameId"] = frameId })["body"]!["scopes"]!.AsArray();
        JsonArray locals = editor.Variables(scopes[0]!["variablesReference"]!.GetValue<int>());
        Dictionary<string, JsonNode> byName = locals.ToDictionary(local => local!["name"]!.GetValue<string>(), local => local!);
        Assert.Equal("ref → Cart {total: 40.0}", byName["c"]["value"]!.GetValue<string>());
        Assert.Equal("ref → 3", byName["n"]["value"]!.GetValue<string>());
        // The value behind the ref expands as the value itself.
        JsonArray fields = editor.Variables(byName["c"]["variablesReference"]!.GetValue<int>());
        Assert.Equal("40.0", Assert.Single(fields)!["value"]!.GetValue<string>());

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        editor.WaitForEvent("terminated");
    }

    [Fact]
    public void Session_FieldConditionStopsOnlyWhenTrue_AndBadConditionsAreReported()
    {
        string file = Write("cart.flet", """
            struct Cart {
                Float total = 0.0;
            }
            fun report(ref c: Cart, i: Int): Void {
                print(i);
            }
            fun run(): Void {
                Cart c = Cart();
                for (i in 0..4) {
                    c.total = c.total + 40.0;
                    report(ref c, i);
                }
            }
            run();
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");

        JsonArray bound = editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = file },
            ["breakpoints"] = new JsonArray(
                new JsonObject { ["line"] = 5, ["condition"] = "c.total > 150.0" },
                new JsonObject { ["line"] = 10, ["condition"] = "c.total >" },
                new JsonObject { ["line"] = 11, ["condition"] = "c.missing > 1.0" })
        })["body"]!["breakpoints"]!.AsArray();
        Assert.Equal([true, false, true], bound.Select(breakpoint => breakpoint!["verified"]!.GetValue<bool>()));
        Assert.Contains("condition", bound[1]!["message"]!.GetValue<string>());
        editor.Request("configurationDone");

        JsonObject stopped = editor.WaitForEvent("stopped");
        Assert.Equal("breakpoint", stopped["body"]!["reason"]!.GetValue<string>());
        int frameId = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })
            ["body"]!["stackFrames"]![0]!["id"]!.GetValue<int>();
        JsonObject i = editor.Request("evaluate", new JsonObject { ["expression"] = "i", ["frameId"] = frameId });
        Assert.Equal("3", i["body"]!["result"]!.GetValue<string>());

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        Assert.Equal(0, editor.WaitForEvent("exited")["body"]!["exitCode"]!.GetValue<int>());
        editor.WaitForEvent("terminated");

        JsonObject changed = editor.WaitForEvent("breakpoint");
        Assert.Equal(bound[2]!["id"]!.GetValue<int>(), changed["body"]!["breakpoint"]!["id"]!.GetValue<int>());
        Assert.False(changed["body"]!["breakpoint"]!["verified"]!.GetValue<bool>());
        string important = editor.OutputText("important");
        Assert.Contains("'c.total >' is invalid", important);
        Assert.Contains("'c.missing > 1.0' on line 11 could not be evaluated", important);
        editor.Request("disconnect");
    }

    [Fact]
    public void Session_LaunchesAProjectThroughItsManifest()
    {
        Write(FletProjectManifest.DefaultFileName, """
            include std
            startup game.flet function main
            """);
        Write("game.flet", """
            var greeting = "hello";
            fun main() {
                var shout = greeting + "!";
                print(shout);
            }
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = _directory });
        editor.WaitForEvent("initialized");
        Assert.Contains("then function main()", editor.ConsoleText());
        editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = Path.Combine(_directory, "game.flet") },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 4 })
        });
        editor.Request("configurationDone");

        editor.WaitForEvent("stopped");
        JsonArray frames = editor.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]!["stackFrames"]!.AsArray();
        Assert.Equal(["main"], frames.Select(frame => frame!["name"]!.GetValue<string>()));
        JsonObject shout = editor.Request("evaluate", new JsonObject
        {
            ["expression"] = "shout",
            ["frameId"] = frames[0]!["id"]!.GetValue<int>(),
            ["context"] = "hover"
        });
        Assert.Equal("\"hello!\"", shout["body"]!["result"]!.GetValue<string>());

        editor.Request("continue", new JsonObject { ["threadId"] = 1 });
        Assert.Equal(0, editor.WaitForEvent("exited")["body"]!["exitCode"]!.GetValue<int>());
        Assert.Contains("hello!", editor.OutputText("stdout"));
        editor.Request("disconnect");
    }

    [Fact]
    public void Session_TerminatesARunningProgram()
    {
        string file = Write("spin.flet", """
            var spins = 0;
            while (true) {
                spins = spins + 1;
            }
            """);
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        editor.Request("launch", new JsonObject { ["program"] = file });
        editor.WaitForEvent("initialized");
        editor.Request("configurationDone");
        Thread.Sleep(50);
        editor.Request("pause", new JsonObject { ["threadId"] = 1 });
        Assert.Equal("pause", editor.WaitForEvent("stopped")["body"]!["reason"]!.GetValue<string>());
        editor.Request("terminate");
        editor.WaitForEvent("terminated");
        editor.Request("disconnect");
    }

    [Fact]
    public void Session_RefusesAMissingProgram()
    {
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        JsonObject launch = editor.Request("launch", new JsonObject { ["program"] = Path.Combine(_directory, "nope.flet") },
            expectSuccess: false);
        Assert.Contains("does not exist", launch["message"]!.GetValue<string>());
    }

    [Fact]
    public void BackendLaunch_BuildsTheFrogCommandOfEachBackend()
    {
        string file = Path.Combine(_directory, "main.flet");
        Assert.Equal(["run", file, "--il"], new BackendLaunch(LaunchBackend.Il, file, _directory).FrogArguments());
        Assert.Equal(["run", file, "--native", "--dev", "--entry", "main", "--", "a b", "2"],
            new BackendLaunch(LaunchBackend.Native, file, _directory, DevProfile: true, EntryFunction: "main",
                ProgramArguments: ["a b", "2"]).FrogArguments());
        Assert.Equal(["run", "--native"], new BackendLaunch(LaunchBackend.Native, null, _directory).FrogArguments());
        Assert.Equal(["build", "--target", "web", file], new BackendLaunch(LaunchBackend.Web, file, _directory).FrogArguments());
        Assert.Throws<ArgumentException>(() =>
            new BackendLaunch(LaunchBackend.Il, file, _directory, DevProfile: true).FrogArguments());

        Assert.True(BackendLaunch.TryParseBackend(null, out LaunchBackend vm, out _));
        Assert.Equal(LaunchBackend.Vm, vm);
        Assert.True(BackendLaunch.TryParseBackend("Native", out LaunchBackend native, out _));
        Assert.Equal(LaunchBackend.Native, native);
        Assert.False(BackendLaunch.TryParseBackend("jvm", out _, out string? problem));
        Assert.Contains("vm, il, native or web", problem);
    }

    [Fact]
    public void NativeBuildPhase_ReadsFrogsPlainProgressLines()
    {
        Assert.True(NativeBuildPhase.Starts("· Compiling natively…"));
        Assert.True(NativeBuildPhase.Ends("  compiled natively with clang.exe in 41 s (release, 16 units, 3 compiled), cached"));
        Assert.False(NativeBuildPhase.Starts("total 45"));
    }

    [Fact]
    public void Session_RunsANativeLaunchThroughFrog_AndStreamsItsOutput()
    {
        string file = Write("main.flet", "print(\"hi\");");
        using FakeEditor editor = FakeEditor.Start(session =>
            // A program that prints the words it gets stands in for frog.
            session.FrogCommand = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "echo"] : ["/bin/echo"]);
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet", ["supportsProgressReporting"] = true });
        editor.Request("launch", new JsonObject
        {
            ["program"] = file,
            ["backend"] = "native",
            ["profile"] = "dev",
            ["args"] = new JsonArray("one")
        });
        editor.WaitForEvent("initialized");
        Assert.Contains("runs on the native C backend", editor.ConsoleText());
        JsonObject breakpoints = editor.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = file },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 1 })
        });
        Assert.False(breakpoints["body"]!["breakpoints"]![0]!["verified"]!.GetValue<bool>());
        editor.Request("configurationDone");
        Assert.Equal(0, editor.WaitForEvent("exited")["body"]!["exitCode"]!.GetValue<int>());
        editor.WaitForEvent("terminated");
        string stdout = editor.OutputText("stdout");
        Assert.Contains("run", stdout);
        Assert.Contains("--native --dev -- one", stdout);
        editor.Request("disconnect");
    }

    [Fact]
    public void Session_RefusesAnUnknownBackend()
    {
        string file = Write("main.flet", "print(1);");
        using FakeEditor editor = FakeEditor.Start();
        editor.Request("initialize", new JsonObject { ["adapterID"] = "froglet" });
        JsonObject launch = editor.Request("launch", new JsonObject { ["program"] = file, ["backend"] = "jvm" },
            expectSuccess: false);
        Assert.Contains("Unknown backend", launch["message"]!.GetValue<string>());
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private sealed class FakeEditor : IDisposable
    {
        private readonly PipeStream _toAdapter = new();
        private readonly PipeStream _fromAdapter = new();
        private readonly BlockingCollection<JsonObject> _messages = [];
        private readonly ConcurrentQueue<JsonObject> _events = new();
        private readonly List<JsonObject> _seenEvents = [];
        private Thread? _adapter;
        private Thread? _reader;
        private int _sequence;

        public static FakeEditor Start(Action<FrogletDebugSession>? configure = null)
        {
            FakeEditor editor = new();
            FrogletDebugSession session = new(editor._toAdapter, editor._fromAdapter);
            configure?.Invoke(session);
            editor._adapter = new Thread(() =>
            {
                session.Run();
                editor._fromAdapter.Complete();
            }) { IsBackground = true };
            editor._adapter.Start();
            editor._reader = new Thread(editor.ReadLoop) { IsBackground = true };
            editor._reader.Start();
            return editor;
        }

        public JsonObject Request(string command, JsonObject? arguments = null, bool expectSuccess = true)
        {
            int sequence = ++_sequence;
            JsonObject request = new() { ["seq"] = sequence, ["type"] = "request", ["command"] = command };
            if (arguments is not null)
                request["arguments"] = arguments;
            byte[] body = Encoding.UTF8.GetBytes(request.ToJsonString());
            _toAdapter.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            _toAdapter.Write(body);

            while (true)
            {
                JsonObject message = Next();
                if (message["type"]!.GetValue<string>() == "event")
                {
                    _seenEvents.Add(message);
                    continue;
                }

                if (message["request_seq"]!.GetValue<int>() != sequence)
                    continue;
                Assert.True(message["success"]!.GetValue<bool>() == expectSuccess,
                    $"{command}: {message.ToJsonString()}");
                return message;
            }
        }

        public JsonArray Variables(int reference) =>
            Request("variables", new JsonObject { ["variablesReference"] = reference })["body"]!["variables"]!.AsArray();

        public JsonObject WaitForEvent(string name)
        {
            int seen = _seenEvents.FindIndex(message => message["event"]!.GetValue<string>() == name);
            if (seen >= 0)
            {
                JsonObject found = _seenEvents[seen];
                _seenEvents.RemoveRange(0, seen + 1);
                return found;
            }

            while (true)
            {
                JsonObject message = Next();
                if (message["type"]!.GetValue<string>() != "event")
                    continue;
                if (message["event"]!.GetValue<string>() == name)
                    return message;
                _seenEvents.Add(message);
            }
        }

        public string ConsoleText() => OutputText("console");

        public string OutputText(string category) => string.Concat(_events
            .Where(message => message["event"]!.GetValue<string>() == "output" &&
                message["body"]!["category"]!.GetValue<string>() == category)
            .Select(message => message["body"]!["output"]!.GetValue<string>()));

        private JsonObject Next()
        {
            Assert.True(_messages.TryTake(out JsonObject? message, TimeSpan.FromSeconds(10)), "The adapter went quiet.");
            return message!;
        }

        private void ReadLoop()
        {
            while (true)
            {
                string? header = ReadLine();
                if (header is null)
                    break;
                if (!header.StartsWith("Content-Length:", StringComparison.Ordinal))
                    continue;
                int length = int.Parse(header["Content-Length:".Length..].Trim());
                ReadLine();
                byte[] body = new byte[length];
                int read = 0;
                while (read < length)
                {
                    int count = _fromAdapter.Read(body, read, length - read);
                    if (count == 0)
                        return;
                    read += count;
                }

                JsonObject message = JsonNode.Parse(body)!.AsObject();
                if (message["type"]!.GetValue<string>() == "event")
                    _events.Enqueue(message);
                _messages.Add(message);
            }
        }

        private string? ReadLine()
        {
            StringBuilder line = new();
            while (true)
            {
                int next = _fromAdapter.ReadByte();
                if (next < 0)
                    return null;
                if (next == '\n')
                    return line.ToString().TrimEnd('\r');
                line.Append((char)next);
            }
        }

        public void Dispose()
        {
            _toAdapter.Complete();
            _adapter?.Join(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>A one-way in-memory pipe: writes append, reads block until data arrives or the pipe completes.</summary>
    private sealed class PipeStream : Stream
    {
        private readonly object _gate = new();
        private readonly Queue<byte> _buffer = new();
        private bool _completed;

        public void Complete()
        {
            lock (_gate)
            {
                _completed = true;
                Monitor.PulseAll(_gate);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            lock (_gate)
            {
                while (_buffer.Count == 0 && !_completed)
                    Monitor.Wait(_gate);
                int read = 0;
                while (read < count && _buffer.Count > 0)
                    buffer[offset + read++] = _buffer.Dequeue();
                return read;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (_gate)
            {
                for (int index = 0; index < count; index++)
                    _buffer.Enqueue(buffer[offset + index]);
                Monitor.PulseAll(_gate);
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush()
        {
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
