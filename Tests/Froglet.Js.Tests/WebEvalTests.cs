using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Debugging;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// The evaluation console of a web app in dev mode (Docs/froglet/web.md, "Dev eval"): a dev build's agent runs what
/// <see cref="FletWebEvalSession"/> compiled, on dom-run.mjs's small DOM, and answers in the shape frog debug's evaluate
/// gives while paused, with the debugger's formatter.
/// </summary>
public sealed class WebEvalTests
{
    private static readonly Dictionary<string, string> App = new()
    {
        ["counter.fletx"] = """
            include std.dom;

            store {
                count: Int = 0
                seen: List<String> = []
            }
            """,
        ["app.fletx"] = """
            include std.dom;
            include counter as counter;

            record Point { x: Int, y: Int }

            var origin: Point = Point(x: 1, y: 2);
            var ratio: Float = 1.5;

            fun numbers(n: Int): List<Int> {
                var out: List<Int> = [];
                var i = 0;
                while (i < n) {
                    out.add(i);
                    i += 1;
                }
                return out;
            }

            export fun App(): Node {
                return <p id="n">{counter.count()}</p>;
            }

            export fun start() {
                document.body.append(App());
                counter.setCount(41);
            }
            """
    };

    [Fact]
    public async Task ADevBuild_EvaluatesInTheRunningPage_WithTheConsoleShape()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-webeval-").FullName;
        try
        {
            foreach ((string name, string text) in App)
                File.WriteAllText(Path.Combine(folder, name), text);
            string entry = Path.Combine(folder, "app.fletx");
            FletWebCompilationResult dev = FletWebCompiler.CompileFile(entry, null, dev: true);
            Assert.True(dev.IsSuccess, string.Join("\n", dev.Diagnostics));
            FletWebEvalSession session = FletWebEvalSession.Open(entry);

            string[] requests =
            [
                """{"id": 1, "expr": "counter.count() + 1"}""",
                """{"id": 2, "expr": "numbers(30)"}""",
                """{"id": 3, "expr": "origin"}""",
                """{"id": 4, "expr": "ratio * 2.0"}""",
                """{"id": 5, "expr": "10 / (counter.count() - 41)"}""",
                """{"id": 6, "expr": "count() * 2", "scope": "counter"}""",
                """{"id": 7, "expr": "[numbers(2), numbers(1)]"}"""
            ];
            Dictionary<int, JsonObject> answers = await Run(folder, dev, session, requests);

            AssertValue(answers[1], "42", "Int");
            AssertValue(answers[2], "[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, … (+10)]", "List<Int>");
            AssertValue(answers[3], "Point(x: 1, y: 2)", "Point");
            AssertValue(answers[4], "3.0", "Float");
            Assert.False(answers[5]["ok"]!.GetValue<bool>());
            Assert.Contains("Division by zero", answers[5]["error"]!["message"]!.GetValue<string>());
            Assert.Equal(1, answers[5]["error"]!["line"]!.GetValue<int>());
            AssertValue(answers[6], "82", "Int");
            AssertValue(answers[7], "[[0, 1], [0]]", "List<List<Int>>");
            Assert.All(answers.Values, answer => Assert.True(answer["ok"]!.GetValue<bool>() == false || answer["ms"]!.GetValue<double>() >= 0));

            // A compile error answers at once, placed inside the expression.
            FletWebEvalStep error = session.Prepare("""{"id": "e", "expr": "1 +\n  missing"}""");
            Assert.Null(error.PagePayload);
            JsonObject failed = JsonNode.Parse(error.Answer!)!.AsObject();
            Assert.Equal("e", failed["id"]!.GetValue<string>());
            Assert.False(failed["ok"]!.GetValue<bool>());
            Assert.Contains("missing", failed["error"]!["message"]!.GetValue<string>());
            Assert.Equal(2, failed["error"]!["line"]!.GetValue<int>());
            Assert.Equal(3, failed["error"]!["column"]!.GetValue<int>());

            FletWebEvalStep scope = session.Prepare("""{"id": 9, "expr": "1", "scope": "nowhere"}""");
            Assert.Contains("nowhere", scope.Answer);

            // The production build carries none of it: no agent, no eval, no compiler payload.
            FletWebCompilationResult production = FletWebCompiler.CompileFile(entry);
            Assert.True(production.IsSuccess, string.Join("\n", production.Diagnostics));
            foreach (string mark in new[] { "eval(", "froglet.eval", "$ev", "$pv", "fn:[" })
            {
                Assert.DoesNotContain(mark, production.JavaScript!, StringComparison.Ordinal);
                if (mark != "fn:[")
                    Assert.Contains(mark, dev.JavaScript!, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private const string Values = """
        record Point { x: Int, y: Int }
        record Line { from: Point, to: Point, tags: List<String> }
        struct Cart {
            Int items = 2;
            Float total = 12.5;
        }

        var anInt = 42;
        var aFloat = 1.5;
        var aString = "say \"hi\"\n";
        var aBool = true;
        var many: List<Int> = [];
        var k = 0;
        while (k < 30) {
            many.add(k * 3);
            k += 1;
        }
        var point = Point(x: 3, y: -4);
        var line = Line(from: Point(x: 0, y: 0), to: point, tags: ["a", "b"]);
        var nested: List<List<Int>> = [[1, 2], [3, 4, 5]];
        var cart = Cart();
        var nothing: String? = null;
        """;

    private static readonly string[] Names = ["anInt", "aFloat", "aString", "aBool", "many", "point", "line", "nested", "cart", "nothing"];

    /// <summary>The debugger paused and the web app in dev mode write the same text for the same values.</summary>
    [Fact]
    public async Task TheDebuggerAndAWebApp_PreviewTheSameValuesIdentically()
    {
        // The debugger: paused on the last line, each name evaluated in the frame.
        string vmPath = Path.Combine(Path.GetTempPath(), "froglet-webeval-vm", "main.flet");
        string vmSource = Values + "\nprint(anInt);\n";
        int lastLine = vmSource.Split('\n').Length - 1;
        StringWriter printed = new();
        FletHost vmHost = new FletHostBuilder().AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(printed), exposeGlobally: true).Build();
        FletCompilationResult compiled = FletCompilation.Create(vmSource, vmPath).Compile(vmHost);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        FletVirtualMachine machine = new(compiled.Module!, vmHost);
        FletDebugger debugger = new(compiled.Module!);
        using System.Collections.Concurrent.BlockingCollection<FletDebugStop> stops = [];
        debugger.Stopped += stops.Add;
        machine.AttachDebugger(debugger);
        Assert.True(debugger.SetBreakpoints(vmPath, [new FletBreakpointRequest(lastLine)])[0].Verified);
        Task run = Task.Factory.StartNew(() => machine.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue }),
            TaskCreationOptions.LongRunning);
        Assert.True(stops.TryTake(out FletDebugStop? stop, TimeSpan.FromSeconds(10)), "The program did not stop.");
        Dictionary<string, string> debugged = [];
        foreach (string name in Names)
        {
            FletDebugEvaluation evaluation = stop!.Frames[0].Evaluate(name);
            Assert.True(evaluation.IsSuccess, evaluation.Error);
            debugged[name] = evaluation.Preview!;
        }
        debugger.Continue();
        Assert.True(run.Wait(TimeSpan.FromSeconds(10)));

        // The web app in dev mode, the same declarations.
        string folder = Directory.CreateTempSubdirectory("froglet-webeval-same-").FullName;
        try
        {
            string entry = Path.Combine(folder, "values.flet");
            File.WriteAllText(entry, "include std.dom;\n" + Values +
                "\nexport fun start() {\n    onMessage(fun(channel: String, payload: String) {});\n}\n");
            FletWebCompilationResult dev = FletWebCompiler.CompileFile(entry, null, dev: true);
            Assert.True(dev.IsSuccess, string.Join("\n", dev.Diagnostics));
            FletWebEvalSession session = FletWebEvalSession.Open(entry);
            Dictionary<int, JsonObject> answers = await Run(folder, dev, session,
                Names.Select((name, index) => new JsonObject { ["id"] = index, ["expr"] = name }.ToJsonString()).ToArray());
            for (int index = 0; index < Names.Length; index++)
            {
                Assert.True(answers[index]["ok"]!.GetValue<bool>(), answers[index].ToJsonString());
                Assert.Equal(debugged[Names[index]], answers[index]["value"]!.GetValue<string>());
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        Assert.Equal("42", debugged["anInt"]);
        Assert.Equal("1.5", debugged["aFloat"]);
        Assert.Equal("\"say \\\"hi\\\"\\n\"", debugged["aString"]);
        Assert.Equal("true", debugged["aBool"]);
        Assert.EndsWith("54, 57, … (+10)]", debugged["many"]);
        Assert.Equal("Point(x: 3, y: -4)", debugged["point"]);
        Assert.Equal("Line(from: Point(x: 0, y: 0), to: Point(x: 3, y: -4), tags: [\"a\", \"b\"])", debugged["line"]);
        Assert.Equal("[[1, 2], [3, 4, 5]]", debugged["nested"]);
        Assert.Equal("Cart {items: 2, total: 12.5}", debugged["cart"]);
        Assert.Equal("null", debugged["nothing"]);
    }

    /// <summary>The 4 KB cap and the element limit of the shared formatter.</summary>
    [Fact]
    public void ThePreview_IsCappedAt4KB()
    {
        FletPreviewNode longText = new(FletPreviewKind.String, new string('x', 10_000));
        string text = FletValuePreview.Format(longText);
        Assert.Equal(FletValuePreview.MaxLength, text.Length);
        Assert.EndsWith("…", text);
    }

    private static void AssertValue(JsonObject answer, string value, string type)
    {
        Assert.True(answer["ok"]!.GetValue<bool>(), answer.ToJsonString());
        Assert.Equal(value, answer["value"]!.GetValue<string>());
        Assert.Equal(type, answer["type"]!.GetValue<string>());
        Assert.True(answer["ms"]!.GetValue<double>() >= 0);
    }

    /// <summary>Each request prepared, posted to the page on the console's channel, and the page's answers completed.</summary>
    private static async Task<Dictionary<int, JsonObject>> Run(string folder, FletWebCompilationResult build,
        FletWebEvalSession session, string[] requests)
    {
        JsonArray steps = [];
        Dictionary<int, JsonObject> answers = [];
        foreach (string request in requests)
        {
            FletWebEvalStep step = session.Prepare(request);
            if (step.Answer is not null)
            {
                JsonObject immediate = JsonNode.Parse(step.Answer)!.AsObject();
                answers[immediate["id"]!.GetValue<int>()] = immediate;
                continue;
            }
            steps.Add(new JsonObject { ["message"] = new JsonArray(FletWebEvalSession.Channel, step.PagePayload) });
        }
        string page = build.IsApplication
            ? FletPage.Generate("app", "app.fletx", [], build.Templates)
            : "<!DOCTYPE html><html><head></head><body></body></html>";
        string output = await FletxTests.RunPage(folder, page, build.JavaScript!, steps.ToJsonString());
        string prefix = "send: " + FletWebEvalSession.Channel + " ";
        foreach (string line in output.Split('\n').Where(line => line.StartsWith(prefix, StringComparison.Ordinal)))
        {
            JsonObject answer = JsonNode.Parse(session.Complete(line[prefix.Length..]))!.AsObject();
            answers[answer["id"]!.GetValue<int>()] = answer;
        }
        Assert.True(answers.Count == requests.Length, output);
        return answers;
    }
}
