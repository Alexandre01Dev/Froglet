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

    [Fact]
    public async Task AnExampleAskingForAnotherVersionThanTheLockPinsIsInvalid()
    {
        // The project around the examples pins json 1.0.0: an example written for json 2.0.0 is not run against 1.0.0.
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "project.pad"),
            "project site {\n    version = \"0.1.0\"\n    include std\n    dependencies { json = \"^1.0.0\" }\n}\n");
        File.WriteAllText(Path.Combine(_root, "frog.lock"),
            "{ \"formatVersion\": 1, \"requires\": { \"json\": \"^1.0.0\" }, \"packages\": { \"json\": { \"version\": \"1.0.0\", " +
            $"\"integrity\": \"sha256:{new string('a', 64)}\", \"dependencies\": {{}} }} }} }}\n");
        Folder("needs", ("main.flet", "import json.{quote};\nprint(quote(\"x\"));\n"), ("example.json", "{\"packages\": [\"json@2.0.0\"]}"));
        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 1, output);
        Assert.Contains("needs json@2.0.0, which frog.lock does not pin (it pins 1.0.0).", output);
    }

    [Fact]
    public async Task FrogPublishRefusesAPackageWhoseRunnableExampleFails()
    {
        string package = Path.Combine(_root, "greet");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "project.pad"),
            "project greet {\n    version = \"0.1.0\"\n    froglet = \"0.1\"\n    description = \"Greetings\"\n    license = \"MIT\"\n    include std\n}\n");
        File.WriteAllText(Path.Combine(package, "greet.flet"), "export fun hello(name: String): String {\n    return \"hi \" + name;\n}\n");
        string readme = Path.Combine(package, "README.md");
        Dictionary<string, string> environment = new() { ["FROG_HOME"] = Path.Combine(_root, "home"), ["NO_COLOR"] = "1" };

        // The example gives what its output block says: the package is ready.
        File.WriteAllText(readme, "# greet\n\n```froglet run\nimport greet.{hello};\nprint(hello(\"you\"));\n```\n\n```output\nhi you\n```\n");
        (int exit, string output) = await PackageWalkthroughTests.Frog(["publish", "--dry-run", "--plain"], package, environment);
        Assert.True(exit == 0, output);
        Assert.Matches(@"\d+ runnable examples? checked", output);

        // It gives something else: nothing is published, and the message says which example and why.
        File.WriteAllText(readme, "# greet\n\n```froglet run\nimport greet.{hello};\nprint(hello(\"you\"));\n```\n\n```output\nhello you\n```\n");
        (exit, output) = await PackageWalkthroughTests.Frog(["publish", "--dry-run", "--plain"], package, environment);
        Assert.True(exit == 1, output);
        Assert.Contains("The runnable example at README.md:3 fails: it prints something else.", output);
        Assert.Contains("Nothing was published.", output);
        Assert.DoesNotContain("Ready to publish", output);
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
