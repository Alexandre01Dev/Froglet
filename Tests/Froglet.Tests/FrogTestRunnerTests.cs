using System.Text;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>What <c>frog test</c> counts as a test, and how it reports one.</summary>
public sealed class FrogTestRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-test-runner-" + Guid.NewGuid().ToString("N"));

    public FrogTestRunnerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("test", true)]
    [InlineData("testGreet", true)]
    [InlineData("test_greet", true)]
    [InlineData("test2", true)]
    [InlineData("testament", false)]
    [InlineData("myTest", false)]
    [InlineData("Test", false)]
    public void TestNamesStartWithTestFollowedByAWordBoundary(string name, bool expected) =>
        Assert.Equal(expected, FrogTestRunner.IsTestFunctionName(name));

    [Fact]
    public void DiscoverFindsTestFilesEverywhereButHiddenAndBuildFolders()
    {
        Write("a_test.flet", "print(1);");
        Write("main.flet", "print(1);");
        Write("tools/b_test.flet", "print(1);");
        Write(".frog/packages/json/json_test.flet", "print(1);");
        Write(".git/x_test.flet", "print(1);");
        Write("bin/c_test.flet", "print(1);");
        Write("_test.flet", "print(1);");

        IReadOnlyList<string> found = FrogTestRunner.Discover(_root);

        Assert.Equal(["a_test.flet", Path.Combine("tools", "b_test.flet")],
            found.Select(path => Path.GetRelativePath(_root, path)));
    }

    [Fact]
    public void EachTestRunsOnAFreshMachineAndAFailureDoesNotStopTheOthers()
    {
        string file = Write("counter_test.flet", """
            var counter = 0;

            fun testFirst() {
                counter += 1;
                print("first", counter);
                expect(counter, 1);
            }

            fun testFails() {
                expect(2 + 2, 5);
            }

            fun testSecond() {
                counter += 1;
                expect(counter, 1);
            }

            fun expect(actual: Any, expected: Any) {
                if (actual != expected) {
                    throw "expected ${expected}, got ${actual}";
                }
            }
            """);
        List<string> streamed = [];

        FrogTestFileResult result = Run(file, new FrogTestOptions { Finished = test => streamed.Add(test.Name!) });

        Assert.True(result.Compiled);
        Assert.False(result.Passed);
        Assert.Equal(["testFirst", "testFails", "testSecond"], result.Cases.Select(test => test.Name));
        Assert.Equal(["testFirst", "testFails", "testSecond"], streamed);
        Assert.Equal([true, false, true], result.Cases.Select(test => test.Passed));
        FrogTestCase failed = result.Cases[1];
        Assert.Equal("FLET4000", failed.Error!.Code);
        Assert.Equal("expected 5, got 4", failed.Error.Message);
        Assert.Equal("first 1\n", result.Cases[0].Output.Replace("\r\n", "\n"));
        Assert.Equal("", result.Cases[2].Output);
    }

    [Fact]
    public void ImportedFunctionsAndFunctionsWithParametersAreNotTests()
    {
        Write("helper.flet", """
            export fun testHelper(): Int {
                return 1;
            }
            """);
        string file = Write("helper_test.flet", """
            import helper.{testHelper};

            fun testWithParameter(x: Int) {
                print(x);
            }

            fun testUsesHelper() {
                if (testHelper() != 1) {
                    throw "helper";
                }
            }
            """);

        FrogTestFileResult result = Run(file);

        Assert.True(result.Passed);
        Assert.Equal(["testUsesHelper"], result.Cases.Select(test => test.Name));
        Assert.Equal(["testWithParameter"], result.Skipped);
    }

    [Fact]
    public void AFileWithoutTestFunctionsIsOneTestItsTopLevelCode()
    {
        string passing = Write("passes_test.flet", "print(\"ok\");");
        string failing = Write("fails_test.flet", "throw \"broken\";");

        FrogTestCase passed = Assert.Single(Run(passing).Cases);
        FrogTestCase failed = Assert.Single(Run(failing).Cases);

        Assert.Null(passed.Name);
        Assert.True(passed.Passed);
        Assert.Equal("ok\n", passed.Output.Replace("\r\n", "\n"));
        Assert.False(failed.Passed);
        Assert.Equal("broken", failed.Error!.Message);
    }

    [Fact]
    public void ATopLevelFailureFailsEveryTestOfTheFile()
    {
        string file = Write("setup_test.flet", """
            throw "setup";

            fun testA() {
            }

            fun testB() {
            }
            """);

        FrogTestFileResult result = Run(file);

        Assert.Equal(2, result.Cases.Count);
        Assert.All(result.Cases, test => Assert.Equal("setup", test.Error?.Message));
    }

    [Fact]
    public void ACompileErrorRunsNothing()
    {
        string file = Write("broken_test.flet", "var x = ;\nfun testA() {\n}\n");

        FrogTestFileResult result = Run(file);

        Assert.False(result.Compiled);
        Assert.False(result.Passed);
        Assert.Empty(result.Cases);
        Assert.Equal("FLET1102", result.Diagnostics[0].Code);
    }

    [Fact]
    public void ARunawayLoopFailsOnTheInstructionBudgetInsteadOfHanging()
    {
        string file = Write("loop_test.flet", """
            fun testLoop() {
                var i = 0;
                while (true) {
                    i += 1;
                }
            }
            """);

        FrogTestCase test = Assert.Single(Run(file, new FrogTestOptions { InstructionBudget = 10_000 }).Cases);

        Assert.False(test.Passed);
        Assert.NotNull(test.Error);
    }

    private static FrogTestFileResult Run(string file, FrogTestOptions? options = null)
    {
        FrogCapturedOutput output = new();
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        return FrogTestRunner.RunFile(file, host, output, options);
    }

    private string Write(string relative, string content)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }
}
