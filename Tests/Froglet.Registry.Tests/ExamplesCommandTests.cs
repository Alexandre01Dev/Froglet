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
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        return folder;
    }

    /// <summary>A file of the repository (the dialogue language's example and what it lowers to).</summary>
    private static string Repository(params string[] parts)
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string path = Path.Combine([folder.FullName, .. parts]);
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        throw new FileNotFoundException(string.Join('/', parts));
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

        // The example gives what its output block says: the package is ready. A frog command on a block (frog=…), whose
        // output is wrong here, is left to frog examples check: publish runs only what a page runs.
        File.WriteAllText(readme, "# greet\n\n```froglet run\nimport greet.{hello};\nprint(hello(\"you\"));\n```\n\n```output\nhi you\n```\n\n" +
                                  "```froglet run frog=check,main.flet\nprint(;\n```\n\n```output\nnot this\n```\n");
        (int exit, string output) = await PackageWalkthroughTests.Frog(["publish", "--dry-run", "--plain"], package, environment);
        Assert.True(exit == 0, output);
        Assert.Matches(@"\d+ runnable examples? checked", output);
        Assert.Contains("The command example at README.md:12 (frog check main.flet) is not checked by publish", output);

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

    /// <summary>The output of frog check on a file with FLET1215, as a terminal shows it (errors and all).</summary>
    private const string CheckOutput = """
        error FLET1215: Cannot assign a value of type 'String' to variable 'x' of type 'Int'.
          --> main.flet:1:14
          |
        1 | var x: Int = "a";
          |              ^^^
        error: 1 error in 1 file
          → frog explain FLET1215 shows why, with an example and its fix.
        """;

    [Fact]
    public async Task CommandExamplesRunCheckExplainTestAndLowerAsAReaderWould()
    {
        Folder("tools/check", ("main.flet", "var x: Int = \"a\";\n"), ("expected.txt", CheckOutput),
            ("example.json", "{\"command\": \"frog check main.flet\", \"expectExit\": 1, \"expectCodes\": [\"FLET1215\"]}"));
        Folder("tools/explain", ("example.json", "{\"command\": [\"explain\", \"FLET1215\"]}"));
        // Durations differ from run to run: any matches any.
        Folder("tools/test", ("sum_test.flet", "fun testAdds() {\n  if (1 + 1 != 2) { throw \"no\"; }\n}\n"),
            ("expected.txt", "ok    sum_test.flet › testAdds (5 ms)\n1 test passed\n  1 file · 1.2 s\n"),
            ("example.json", "{\"command\": \"test sum_test.flet\"}"));
        // Standard input reaches the command's program.
        Folder("tools/input", ("echo_test.flet", "import std.cli.{readLine};\nvar line = readLine();\nif (line != \"in\") { throw \"read \" + line; }\n"),
            ("stdin.txt", "in\n"), ("example.json", "{\"command\": \"test echo_test.flet\"}"));
        // A file in a folder of its own, in a language of the workbench: frog lower prints what the dialogue becomes.
        Folder("tools/lower", ("scenes/tavern.dlg", Repository("Examples", "Froglet", "dialogue", "tavern.dlg")),
            ("example.json", "{\"command\": \"lower scenes/tavern.dlg\"}"),
            ("expected.txt", Repository("Editors", "Languages", "dialogue", "corpus", "expected", "tavern.flet")));
        File.WriteAllText(Path.Combine(_root, "examples", "tools.md"),
            "# Tools\n\n```froglet run frog=check,main.flet exit=1 expect=FLET1215\nvar x: Int = \"a\";\n```\n\n```output\n" + CheckOutput + "\n```\n");

        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 0, output);
        foreach (string line in new[] { "✓ tools/check frog", "✓ tools/explain frog", "✓ tools/test frog", "✓ tools/input frog", "✓ tools/lower frog", "✓ tools.md:3 frog" })
            Assert.Contains(line, output);
        Assert.Contains("6 example checks passed", output);

        // The report keeps what frog printed, its durations, its scratch folder's path read as '.'.
        (exit, output) = await Frog("examples", "check", "examples/tools/test", "examples/tools/check", "--json");
        Assert.True(exit == 0, output);
        using JsonDocument report = JsonDocument.Parse(output);
        JsonElement[] examples = report.RootElement.GetProperty("examples").EnumerateArray().ToArray();
        Assert.Equal(2, examples.Length);
        Assert.All(examples, example => Assert.Equal("frog", example.GetProperty("tier").GetString()));
        JsonElement test = examples.Single(example => example.GetProperty("id").GetString() == "test").GetProperty("result");
        Assert.Matches(@"^ok    sum_test\.flet › testAdds \(\d+ ms\)\n", test.GetProperty("stdout").GetString());
        JsonElement check = examples.Single(example => example.GetProperty("id").GetString() == "check").GetProperty("result");
        Assert.Equal(1, check.GetProperty("exitCode").GetInt32());
        Assert.StartsWith("error FLET1215:", check.GetProperty("stdout").GetString());
    }

    [Fact]
    public async Task AWrongOutputExitOrCodeAnotherCommandAPathOutsideAndCapsFail()
    {
        Folder("wrong", ("main.flet", "var x: Int = 1;\n"), ("expected.txt", "something else\n"),
            ("example.json", "{\"command\": \"check main.flet\"}"));
        Folder("exit", ("main.flet", "var x: Int = \"a\";\n"), ("example.json", "{\"command\": \"check main.flet\"}"));
        Folder("code", ("main.flet", "var x: Int = \"a\";\n"), ("example.json", "{\"command\": \"check main.flet\", \"expectCodes\": [\"FLET1739\"]}"));
        Folder("publish", ("example.json", "{\"command\": \"publish\"}"));
        Folder("outside", ("example.json", "{\"command\": \"check ../../secret.flet\"}"));
        Folder("caps", ("main.flet", "print(1);\n"), ("example.json", "{\"command\": \"check main.flet\", \"caps\": [\"net\"]}"));

        (int exit, string output) = await Frog("examples", "check", "examples", "--plain");
        Assert.True(exit == 1, output);
        Assert.Contains("✗ wrong frog: it prints something else, from line 1.", output);
        Assert.Contains("✗ exit frog: it exits with 1, not 0", output);
        Assert.Contains("✗ code frog: it should report FLET1739", output);
        Assert.Contains("'publish' is not a command an example may run", output);
        Assert.Contains("names a path outside the example's folder", output);
        Assert.Contains("takes no caps", output);
        Assert.Contains("6 example checks failed of 6", output);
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
