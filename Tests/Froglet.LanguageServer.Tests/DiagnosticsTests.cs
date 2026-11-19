using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Increment 3: diagnostics published while the user types.
/// </summary>
/// <remarks>
/// The documents live in a scratch directory with no project manifest, so the analysis runs
/// against the default standard library — the same configuration <c>FrogletCli</c> uses on a
/// loose file, which is what makes the expected messages here the compiler's own.
/// </remarks>
public sealed class DiagnosticsTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-diag-").FullName;
    private readonly ITestOutputHelper _output;

    public DiagnosticsTests(ITestOutputHelper output) => _output = output;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // A test left a handle open; the temp directory is the operating system's problem.
        }
    }

    private string PathFor(string name) => Path.Combine(_workspace, name);

    private static JsonObject OpenParams(string uri, string text, int version = 1) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = "froglet",
            ["version"] = version,
            ["text"] = text,
        },
    };

    private static JsonObject ChangeParams(string uri, string text, int version) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version },
        ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = text } },
    };

    private static Task<JsonElement> WaitForDiagnosticsAsync(
        LspTestClient client, string uri, Func<JsonElement, bool>? on = null) =>
        client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters =>
                parameters.GetProperty("uri").GetString() == uri
                && (on is null || on(parameters.GetProperty("diagnostics"))));

    [Fact]
    public async Task A_syntax_error_is_reported_with_its_exact_range_code_and_message()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("faute.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "fun f( {\n"));

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() > 0);
        JsonElement first = parameters.GetProperty("diagnostics")[0];

        Assert.Equal("FLET1103", first.GetProperty("code").GetString());
        Assert.Equal("Expected IdentifierToken, found OpenBraceToken.", first.GetProperty("message").GetString());
        Assert.Equal("froglet", first.GetProperty("source").GetString());
        // 1 is DiagnosticSeverity.Error.
        Assert.Equal(1, first.GetProperty("severity").GetInt32());

        // "fun f( {" — the brace is at zero-based character 7 of line 0.
        JsonElement range = first.GetProperty("range");
        Assert.Equal(0, range.GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(7, range.GetProperty("start").GetProperty("character").GetInt32());
        Assert.True(range.GetProperty("end").GetProperty("character").GetInt32() > 7);
    }

    [Fact]
    public async Task A_semantic_error_is_reported_too_not_only_syntax()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("semantique.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "var x = 1\nprint(y)\n"));

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() > 0);
        JsonElement first = parameters.GetProperty("diagnostics")[0];

        Assert.Equal("FLET1202", first.GetProperty("code").GetString());
        Assert.Equal("Undefined name 'y'.", first.GetProperty("message").GetString());
        Assert.Equal(1, first.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(6, first.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Ranges_are_right_even_after_accents_and_emoji_on_the_same_line()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        // If any part of the chain counted UTF-8 bytes, the squiggle would land several
        // columns to the left of `inconnu` — five bytes of drift for « héros 🐸 ».
        const string source = "print(\"« héros 🐸 »\", inconnu)\n";
        int expected = source.IndexOf("inconnu", StringComparison.Ordinal);

        string uri = DocumentUri.FromPath(PathFor("accents.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, source));

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() > 0);
        JsonElement first = parameters.GetProperty("diagnostics")[0];

        Assert.Equal("Undefined name 'inconnu'.", first.GetProperty("message").GetString());
        Assert.Equal(expected, first.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Fixing_the_code_clears_the_squiggles()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("corrige.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "print(y)\n"));
        await WaitForDiagnosticsAsync(client, uri, diagnostics => diagnostics.GetArrayLength() > 0);

        await client.NotifyAsync("textDocument/didChange", ChangeParams(uri, "print(\"ça va\")\n", 2));

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() == 0);

        // Publishing an empty list is the only way to erase what was drawn before.
        Assert.Equal(0, parameters.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task Diagnostics_follow_the_buffer_not_the_file_on_disk()
    {
        string path = PathFor("disque.flet");
        await File.WriteAllTextAsync(path, "print(\"parfaitement valide\")\n");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        // The file on disk compiles; the buffer does not. The user must see the buffer's error.
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "print(pas_defini)\n"));

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() > 0);

        Assert.Equal(
            "Undefined name 'pas_defini'.",
            parameters.GetProperty("diagnostics")[0].GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_clean_document_publishes_an_empty_list()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("propre.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "print(\"bonjour\")\n"));

        JsonElement parameters = await WaitForDiagnosticsAsync(client, uri);

        Assert.Equal(0, parameters.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task Closing_a_document_clears_its_diagnostics()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("ferme.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "print(z)\n"));
        await WaitForDiagnosticsAsync(client, uri, diagnostics => diagnostics.GetArrayLength() > 0);

        await client.NotifyAsync("textDocument/didClose", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        JsonElement parameters = await WaitForDiagnosticsAsync(
            client, uri, diagnostics => diagnostics.GetArrayLength() == 0);

        Assert.Equal(0, parameters.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task Typing_quickly_does_not_run_one_analysis_per_keystroke()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(PathFor("frappe.flet"));
        const string target = "print(\"héros 🐸\")";

        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, string.Empty));

        // Type the line one character at a time, as fast as the pipe allows.
        for (int length = 1; length <= target.Length; length++)
            await client.NotifyAsync("textDocument/didChange", ChangeParams(uri, target[..length], length + 1));

        await WaitForDiagnosticsAsync(
            client, uri,
            diagnostics => diagnostics.GetArrayLength() == 0);

        JsonElement analysis = await client.RequestAsync(
            "froglet/introspect/analysis", new JsonObject { ["uri"] = uri });

        int runs = analysis.GetProperty("runs").GetInt32();
        // Debouncing is the whole point: analysing every intermediate state would be work
        // whose results are stale before they are published.
        Assert.True(runs < target.Length, $"{runs} analyses for {target.Length} keystrokes");
        Assert.True(runs >= 1, "at least the settled state must have been analysed");
    }

    [Fact]
    public async Task Analysis_of_a_representative_file_stays_under_the_fifty_millisecond_target()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        // A real example from the repository, not a toy.
        string source = await File.ReadAllTextAsync(
            Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "hello.flet"));

        string uri = DocumentUri.FromPath(PathFor("representatif.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, source));
        await WaitForDiagnosticsAsync(client, uri);

        // Re-analyse a few times so the first run's JIT warm-up is not the measurement.
        for (int version = 2; version <= 6; version++)
        {
            await client.NotifyAsync("textDocument/didChange",
                ChangeParams(uri, source + $"\n// {version}\n", version));
            await WaitForDiagnosticsAsync(client, uri);
        }

        JsonElement analysis = await client.RequestAsync(
            "froglet/introspect/analysis", new JsonObject { ["uri"] = uri });

        double last = analysis.GetProperty("lastMilliseconds").GetDouble();
        Assert.True(last < 50, $"the last analysis took {last:F1} ms, over the 50 ms target");
    }

    [Fact]
    public async Task The_very_first_analysis_of_a_session_is_already_under_budget()
    {
        // A fresh process, one file, one analysis — no warm-up loop hiding the cost of
        // building the standard library host. This measured 71 ms before the server started
        // warming up during initialize, which is exactly the keystroke a user notices.
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string source = await File.ReadAllTextAsync(
            Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "hello.flet"));

        string uri = DocumentUri.FromPath(PathFor("premier.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, source));
        await WaitForDiagnosticsAsync(client, uri);

        JsonElement analysis = await client.RequestAsync(
            "froglet/introspect/analysis", new JsonObject { ["uri"] = uri });

        Assert.Equal(1, analysis.GetProperty("runs").GetInt32());
        double first = analysis.GetProperty("lastMilliseconds").GetDouble();
        Assert.True(first < 50, $"the first analysis of the session took {first:F1} ms");
    }

    [Fact]
    public async Task Representative_analysis_timing_is_reported_across_repetitions()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        // A real example from the repository, not a toy.
        string source = await File.ReadAllTextAsync(
            Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "hello.flet"));

        string uri = DocumentUri.FromPath(PathFor("representatif.flet"));
        List<double> timings = [];

        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, source));
        await WaitForDiagnosticsAsync(client, uri);
        timings.Add(await ReadAnalysisTimeAsync(client, uri, expectedRuns: 1));

        for (int version = 2; version <= 6; version++)
        {
            await client.NotifyAsync("textDocument/didChange",
                ChangeParams(uri, source + $"\n// {version}\n", version));
            await WaitForDiagnosticsAsync(client, uri);
            timings.Add(await ReadAnalysisTimeAsync(client, uri, expectedRuns: version));
        }

        Assert.Equal(6, timings.Count);
        Assert.All(timings, timing => Assert.True(double.IsFinite(timing) && timing >= 0));
        string samples = string.Join(", ", timings.Select(timing => timing.ToString("F1")));
        _output.WriteLine($"Representative internal analysis samples (ms): {samples}");
    }

    [Fact]
    public async Task Fresh_session_handshake_and_first_diagnostic_timings_are_reported()
    {
        string source = await File.ReadAllTextAsync(
            Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "hello.flet"));
        const int repetitions = 5;

        _output.WriteLine(
            $"Environment: {RuntimeInformation.OSDescription}; {RuntimeInformation.FrameworkDescription}; " +
            $"{RuntimeInformation.ProcessArchitecture}; processors={Environment.ProcessorCount}; " +
            $"repetitions={repetitions}");

        for (int iteration = 1; iteration <= repetitions; iteration++)
        {
            Stopwatch wallClock = Stopwatch.StartNew();
            await using LspTestClient client = LspTestClient.Start();
            await client.InitializeAsync(_workspace);
            double spawnToInitializedMilliseconds = wallClock.Elapsed.TotalMilliseconds;

            string uri = DocumentUri.FromPath(PathFor($"premier-{iteration}.flet"));
            await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, source));
            await WaitForDiagnosticsAsync(client, uri);
            double spawnToFirstDiagnosticMilliseconds = wallClock.Elapsed.TotalMilliseconds;

            JsonElement analysis = await client.RequestAsync(
                "froglet/introspect/analysis", new JsonObject { ["uri"] = uri });

            Assert.Equal(1, analysis.GetProperty("runs").GetInt32());
            double internalAnalysisMilliseconds = analysis.GetProperty("lastMilliseconds").GetDouble();
            Assert.True(double.IsFinite(internalAnalysisMilliseconds) && internalAnalysisMilliseconds >= 0);

            _output.WriteLine(
                $"session {iteration}: spawn-to-initialize={spawnToInitializedMilliseconds:F1} ms; " +
                $"spawn-to-first-publishDiagnostics={spawnToFirstDiagnosticMilliseconds:F1} ms; " +
                $"internal-analysis={internalAnalysisMilliseconds:F1} ms");
        }
    }

    private static async Task<double> ReadAnalysisTimeAsync(
        LspTestClient client,
        string uri,
        int expectedRuns)
    {
        JsonElement analysis = await client.RequestAsync(
            "froglet/introspect/analysis", new JsonObject { ["uri"] = uri });

        Assert.Equal(expectedRuns, analysis.GetProperty("runs").GetInt32());
        double milliseconds = analysis.GetProperty("lastMilliseconds").GetDouble();
        Assert.True(double.IsFinite(milliseconds) && milliseconds >= 0);
        return milliseconds;
    }
}
