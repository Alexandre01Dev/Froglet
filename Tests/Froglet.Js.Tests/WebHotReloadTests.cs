using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Js.Web;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// Hot reload of a web app in dev mode (Docs/froglet/web.md, "Hot reload"): the page reads its stores, loads the new
/// dev build <see cref="FletWebEvalSession.PrepareReload"/> made, puts the values back by field name, starts it, and
/// says on the dev channel whether everything was kept. Run on dom-run.mjs's small DOM, as WebEvalTests.
/// </summary>
public sealed class WebHotReloadTests
{
    private const string Store = """
        include std.dom;

        export record Point { x: Int, y: Int }

        store {
            count: Int = 0
            name: String = "none"
            spot: Point = Point(x: 0, y: 0)
        }
        """;

    private const string App = """
        include std.dom;
        include counter as counter;

        export fun App(): Node {
            return <p id="n">{str(counter.count()) + " " + counter.name() + " " + str(counter.spot().x)}</p>;
        }

        export fun start() {
            document.body.append(App());
        }
        """;

    // The state the console sets in the running page before the reload.
    private static readonly string[] SetState =
    [
        """{"id": 1, "expr": "setCount(41)", "scope": "counter"}""",
        """{"id": 2, "expr": "setName(\"frog\")", "scope": "counter"}""",
        """{"id": 3, "expr": "setSpot(Point(x: 7, y: 8))", "scope": "counter"}"""
    ];

    [Fact]
    public async Task TheSameSource_KeepsEveryValue()
    {
        (JsonObject reloaded, string page) = await Reload(Store, App);
        Assert.True(reloaded["statePreserved"]!.GetValue<bool>(), reloaded.ToJsonString());
        Assert.Null(reloaded["reason"]);
        Assert.Contains("\"41 frog 7\"", page);
    }

    [Fact]
    public async Task AnAddedField_TakesItsDefault_AndTheOthersAreKept()
    {
        string store = Store.Replace("    spot: Point", "    level: Int = 3\n    spot: Point", StringComparison.Ordinal);
        string app = App.Replace("str(counter.spot().x)}", "str(counter.spot().x) + \" \" + str(counter.level())}", StringComparison.Ordinal);
        (JsonObject reloaded, string page) = await Reload(store, app);
        // Nothing was lost: an added field alone is an ordinary edit.
        Assert.True(reloaded["statePreserved"]!.GetValue<bool>(), reloaded.ToJsonString());
        Assert.Null(reloaded["reason"]);
        Assert.Contains("\"41 frog 7 3\"", page);
    }

    [Fact]
    public async Task ARemovedField_IsIgnored_AndTheOthersAreKept()
    {
        string store = Store.Replace("name: String = \"none\"", "", StringComparison.Ordinal);
        string app = App.Replace(" + \" \" + counter.name()", "", StringComparison.Ordinal);
        Assert.DoesNotContain("name", store);
        (JsonObject reloaded, string page) = await Reload(store, app);
        Assert.True(reloaded["statePreserved"]!.GetValue<bool>(), reloaded.ToJsonString());
        Assert.Null(reloaded["reason"]);
        Assert.Contains("\"41 7\"", page);
    }

    [Fact]
    public async Task AFieldWhoseTypeChanged_RestartsFromItsDefault_WithAReason()
    {
        string store = Store.Replace("count: Int = 0", "count: String = \"zero\"", StringComparison.Ordinal);
        string app = App.Replace("str(counter.count())", "counter.count()", StringComparison.Ordinal);
        (JsonObject reloaded, string page) = await Reload(store, app);
        Assert.False(reloaded["statePreserved"]!.GetValue<bool>(), reloaded.ToJsonString());
        Assert.Equal("field count: type changed", reloaded["reason"]!.GetValue<string>());
        Assert.Contains("\"zero frog 7\"", page);
        Assert.Contains("warn: froglet: hot reload: field count: type changed", page);
    }

    [Fact]
    public async Task ARecordWhoseShapeChanged_ResetsTheFieldsHoldingIt_AndTheReasonsAreJoined()
    {
        string store = Store.Replace("count: Int = 0", "count: Float = 0.5", StringComparison.Ordinal)
            .Replace("record Point { x: Int, y: Int }", "record Point { x: Int, y: Int, z: Int }", StringComparison.Ordinal)
            .Replace("Point(x: 0, y: 0)", "Point(x: 0, y: 0, z: 0)", StringComparison.Ordinal);
        (JsonObject reloaded, string page) = await Reload(store, App);
        Assert.False(reloaded["statePreserved"]!.GetValue<bool>(), reloaded.ToJsonString());
        Assert.Equal("field count: type changed; field spot: the record Point changed", reloaded["reason"]!.GetValue<string>());
        Assert.Contains("\"0.5 frog 0\"", page);
    }

    [Fact]
    public void TheProductionBuild_HasNoHotReload()
    {
        string folder = Directory.CreateTempSubdirectory("froglet-hotreload-prod-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "counter.fletx"), Store);
            File.WriteAllText(Path.Combine(folder, "app.fletx"), App);
            string entry = Path.Combine(folder, "app.fletx");
            FletWebCompilationResult dev = FletWebCompiler.CompileFile(entry, null, dev: true);
            FletWebCompilationResult production = FletWebCompiler.CompileFile(entry);
            Assert.True(dev.IsSuccess, string.Join("\n", dev.Diagnostics));
            Assert.True(production.IsSuccess, string.Join("\n", production.Diagnostics));
            foreach (string mark in new[] { "__froglet_dev", "$dst", "$ddef", "$drl", "$drs", "reloaded", "import(" })
            {
                Assert.DoesNotContain(mark, production.JavaScript!, StringComparison.Ordinal);
                Assert.Contains(mark, dev.JavaScript!, StringComparison.Ordinal);
            }
            // The dev build describes the store's fields by name and type.
            Assert.Contains("[\"count\",\"Int\",", dev.JavaScript!, StringComparison.Ordinal);
            Assert.Contains("\"Point\":[R", dev.JavaScript!, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// The app (counter.fletx's <see cref="Store"/> and app.fletx's <see cref="App"/>) built for dev and running, its
    /// state set from the console, then reloaded with <paramref name="newStore"/> and <paramref name="newApp"/>: the
    /// page's reload notice, and the page's output (its console, then its tree after the reload).
    /// </summary>
    private static async Task<(JsonObject Reloaded, string Output)> Reload(string newStore, string newApp)
    {
        string folder = Directory.CreateTempSubdirectory("froglet-hotreload-").FullName;
        try
        {
            string entry = Path.Combine(folder, "app.fletx");
            File.WriteAllText(Path.Combine(folder, "counter.fletx"), Store);
            File.WriteAllText(entry, App);
            FletWebCompilationResult build = FletWebCompiler.CompileFile(entry, null, dev: true);
            Assert.True(build.IsSuccess, string.Join("\n", build.Diagnostics));
            FletWebEvalSession session = FletWebEvalSession.Open(entry);
            JsonArray steps = [];
            foreach (string request in SetState)
            {
                FletWebEvalStep step = session.Prepare(request);
                Assert.True(step.PagePayload is not null, step.Answer);
                steps.Add(new JsonObject { ["message"] = new JsonArray(FletWebEvalSession.Channel, step.PagePayload) });
            }

            // The edit, then the reload the host posts.
            File.WriteAllText(Path.Combine(folder, "counter.fletx"), newStore);
            File.WriteAllText(entry, newApp);
            FletWebReloadStep reload = session.PrepareReload(entry);
            Assert.True(reload.IsSuccess, string.Join("\n", reload.Diagnostics));
            steps.Add(new JsonObject { ["message"] = new JsonArray(FletWebEvalSession.Channel, reload.PagePayload) });
            steps.Add(new JsonObject { ["until"] = "\"type\":\"reloaded\"" });
            steps.Add(new JsonObject { ["dump"] = true });

            string page = FletPage.Generate("app", "app.fletx", [], build.Templates);
            string output = await FletxTests.RunPage(folder, page, build.JavaScript!, steps.ToJsonString());
            string prefix = "send: " + FletWebEvalSession.Channel + " ";
            JsonObject? reloaded = null;
            foreach (string line in output.Split('\n').Where(line => line.StartsWith(prefix, StringComparison.Ordinal)))
            {
                string payload = line[prefix.Length..];
                string completed = session.Complete(payload);
                JsonObject message = JsonNode.Parse(completed)!.AsObject();
                // A reload notice has no ok (an answer's type is its value's).
                if (message["ok"] is null)
                {
                    Assert.Equal(payload, completed);
                    reloaded = message;
                }
                else
                {
                    Assert.True(message["ok"]!.GetValue<bool>(), message.ToJsonString());
                }
            }
            Assert.True(reloaded is not null, output);
            Assert.Equal("reloaded", reloaded!["type"]!.GetValue<string>());
            Assert.DoesNotContain("error:", output, StringComparison.Ordinal);

            // From the reload on, the console compiles against the new program.
            FletWebEvalStep after = session.Prepare("""{"id": 9, "expr": "count()", "scope": "counter"}""");
            Assert.True(after.PagePayload is not null, after.Answer);

            // Only the tree after the reload: the page was dumped once, after it.
            return (reloaded, output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
