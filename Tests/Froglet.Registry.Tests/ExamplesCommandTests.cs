using System.Text.Json;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// <c>frog examples check</c>, the real frog: examples run as a page runs them (Froglet.CodeRun), compared with what they
/// must give, an example that declares a capability compiled and not run, the IL tier, the report a CI reads.
/// </summary>
public sealed class ExamplesCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-examples-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Folder(string relative, params (string Name, string Text)[] files)
    {
        string folder = Path.Combine(_root, "examples", relative);
        Directory.CreateDirectory(folder);
        foreach ((string name, string text) in files)
            File.WriteAllText(Path.Combine(folder, name), text);
        return folder;
    }

    private Task<(int Exit, string Output)> Frog(params string[] arguments) =>
        PackageWalkthroughTests.Frog(arguments, _root, new Dictionary<string, string>
        {
            ["FROG_HOME"] = Path.Combine(_root, "home"),
            ["NO_COLOR"] = "1",
        });

    [Fact]
    public async Task PassingExamplesOnEveryTierTheyNameExitZero()
    {
        Folder("hello", ("main.flet", "print(\"hello\");\n"), ("expected.txt", "hello\n"));
        Folder("sum",
            ("main.flet", "var total = 0;\nvar i = 0;\nwhile (i < 10) { total = total + i; i = i + 1; }\nprint(total);\nvar line = readLine();\nprint(line);\n"),
            ("stdin.txt", "in\n"), ("expected.txt", "45\nin\n"), ("example.json", "{\"tiers\": [\"vm\", \"il\"]}"));
        Folder("loop", ("main.flet", "while (true) { }\n"),
            ("example.json", "{\"tiers\": [\"vm\", \"il\"], \"budget\": 1000, \"expectExit\": 2, \"expectCodes\": [\"FLET5001\"]}"));
        Folder("typo", ("main.flet", "var x: Int = \"a\";\n"), ("example.json", "{\"expectExit\": 1, \"expectCodes\": [\"FLET1215\"]}"));
        Folder("server", ("main.flet", "include http;\nprint(1);\n"), ("example.json", "{\"caps\": [\"net\"], \"expected\": \"1\"}"));
        File.WriteAllText(Path.Combine(_root, "examples", "page.md"), "# Page\n\n```froglet run\nprint(2 * 21);\n```\n\n```output\n42\n```\n");

        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 0, output);
        foreach (string line in new[] { "✓ hello vm", "✓ sum vm", "✓ sum il", "✓ loop vm", "✓ loop il", "✓ typo vm", "✓ page.md:3 vm" })
            Assert.Contains(line, output);
        Assert.Contains("✓ server vm compiled, not run: This example needs net", output);
        Assert.Contains("8 example checks passed", output);
    }

    [Fact]
    public async Task AWrongOutputAnUnknownWordAndAnUncompilableDeclaredExampleFail()
    {
        Folder("wrong", ("main.flet", "print(1 + 1);\n"), ("expected.txt", "3\n"));
        Folder("broken_net", ("main.flet", "include http;\nprint(;\n"), ("example.json", "{\"caps\": [\"net\"]}"));
        Folder("bad", ("main.flet", "print(1);\n"), ("example.json", "{\"colour\": 1}"));
        Folder("fine", ("main.flet", "print(1);\n"));

        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 1, output);
        Assert.Contains("✗ wrong vm: it prints something else.", output);
        Assert.Contains("expected: 3⏎", output);
        Assert.Contains("printed:  2⏎", output);
        Assert.Contains("✗ broken_net vm: it does not compile: main.flet:2:", output);
        Assert.Contains("Unknown field \"colour\"", output);
        Assert.Contains("✓ fine vm", output);
        Assert.Contains("3 example checks failed of 4", output);
    }

    [Fact]
    public async Task TheReportSaysWhatEachExampleGave()
    {
        Folder("hello", ("main.flet", "print(\"hello\");\n"), ("expected.txt", "hello\n"));
        Folder("wrong", ("main.flet", "print(2);\n"), ("expected.txt", "3\n"));
        Folder("native", ("main.flet", "print(1);\n"), ("expected.txt", "1\n"), ("example.json", "{\"tiers\": [\"native\"]}"));
        string report = Path.Combine(_root, "report.json");

        (int exit, string output) = await Frog("examples", "check", "examples", "--output", report, "--plain");
        Assert.True(exit == 1, output);
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(report));
        JsonElement root = json.RootElement;
        Assert.Equal("coderun-check/1", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("passed").GetInt32());
        Assert.Equal(1, root.GetProperty("failed").GetInt32());
        Assert.Equal(1, root.GetProperty("skipped").GetInt32());
        JsonElement[] examples = [.. root.GetProperty("examples").EnumerateArray()];
        JsonElement hello = examples.Single(example => example.GetProperty("id").GetString() == "hello");
        Assert.Equal("passed", hello.GetProperty("status").GetString());
        Assert.Equal("hello\n", hello.GetProperty("result").GetProperty("stdout").GetString());
        Assert.Equal(0, hello.GetProperty("result").GetProperty("exitCode").GetInt32());
        JsonElement wrong = examples.Single(example => example.GetProperty("id").GetString() == "wrong");
        Assert.Equal("failed", wrong.GetProperty("status").GetString());
        Assert.Contains("prints something else", wrong.GetProperty("detail").GetString());
        Assert.Equal("skipped", examples.Single(example => example.GetProperty("id").GetString() == "native").GetProperty("status").GetString());

        // --json alone prints the same report, and nothing else, on standard output.
        (int jsonExit, string printed) = await Frog("examples", "check", "examples/hello", "--json");
        Assert.Equal(0, jsonExit);
        using JsonDocument alone = JsonDocument.Parse(printed);
        Assert.Equal(1, alone.RootElement.GetProperty("passed").GetInt32());
    }

    [Fact]
    public async Task OnlyTheTiersAskedForAreChecked()
    {
        Folder("both", ("main.flet", "print(1);\n"), ("expected.txt", "1\n"), ("example.json", "{\"tiers\": [\"vm\", \"il\"]}"));
        (int exit, string output) = await Frog("examples", "check", "examples", "--tiers", "il", "--plain");
        Assert.True(exit == 0, output);
        Assert.Contains("✓ both il", output);
        Assert.DoesNotContain("both vm", output);
    }

    [Fact]
    public async Task AnExampleWhosePackagesNoLockPinsIsInvalid()
    {
        Folder("needs", ("main.flet", "import json.{quote};\nprint(quote(\"x\"));\n"), ("example.json", "{\"packages\": [\"json@1.0.0\"]}"));
        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 1, output);
        Assert.Contains("needs json@1.0.0, and no frog.lock is around it", output);
    }

    [Theory]
    [InlineData("examples")]
    [InlineData("examples", "run")]
    [InlineData("examples", "check", "--tiers", "jit")]
    [InlineData("examples", "check", "--tiers", ",")]
    public async Task AWrongCommandLineIsAUsageError(params string[] arguments)
    {
        Directory.CreateDirectory(_root);
        (int exit, string output) = await Frog([.. arguments, "--plain"]);
        Assert.True(exit == 64, output);
    }

    [Fact]
    public async Task NoExampleIsAWarningNotAFailure()
    {
        Directory.CreateDirectory(Path.Combine(_root, "examples"));
        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 0, output);
        Assert.Contains("No example found", output);
    }
}
